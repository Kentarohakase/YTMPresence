using System.Diagnostics;
using System.IO;
using System.Windows;

using YTMPresence.Core;
using YTMPresence.Core.Updates;

namespace YTMPresence.TrayWpf;

/// <summary>
/// Zeigt Fortschritt und Status des Update-Downloads an. Download, Verifikation
/// und Prüfungen laufen vollständig in <see cref="UpdateDownloadService"/>;
/// dieses Fenster startet nur noch das bereits verifizierte Setup und beendet
/// die App erst, wenn der Start tatsächlich gelungen ist.
/// </summary>
public partial class UpdateDownloadWindow : Window
{
  private readonly UpdateCheckResult _update;
  private readonly AppSettings _settings;
  private CancellationTokenSource? _downloadCts;
  private VerifiedSetupPackage? _package;
  private Task? _activeOperation;
  private bool _isBusy;
  private bool _setupStarted;

  public UpdateDownloadWindow(UpdateCheckResult update, AppSettings settings)
  {
    InitializeComponent();

    _update = update;
    _settings = settings;

    SummaryText.Text = CanDownloadUpdate(_update)
      ? UiText.UpdateSummary(_update.LatestVersion)
      : UiText.UpdateAvailable(_update.LatestVersion);
    SetupFileText.Text = _update.SetupAssetName ?? "";
    TargetPathText.Text = TemporaryUpdateWorkspace.GetDefaultRoot();

    ResetButtons();
    if (!UpdateDownloadService.IsSigningConfigured)
      SetStatus(UiText.UpdateNoSigningKey, isError: true);
    else if (!CanDownloadUpdate(_update))
      SetStatus(string.IsNullOrWhiteSpace(_update.SetupDownloadUrl)
        ? UiText.UpdateNoSetupAsset
        : UiText.UpdateNoChecksumsAsset, isError: true);
  }

  private async void InstallButton_Click(object sender, RoutedEventArgs e)
  {
    await StartUpdateOperationAsync(startInstaller: true);
    // A window closed during launch may still be waiting on the operation.
    // Finish it before requesting shutdown to avoid waiting on ourselves.
    if (_setupStarted && System.Windows.Application.Current is App app)
      await app.RequestExitAsync();
  }

  private async void DownloadOnlyButton_Click(object sender, RoutedEventArgs e)
  {
    await StartUpdateOperationAsync(startInstaller: false);
  }

  private async Task StartUpdateOperationAsync(bool startInstaller)
  {
    if (_activeOperation is not null)
      return;

    var operation = RunUpdateAsync(startInstaller);
    _activeOperation = operation;
    try
    {
      await operation;
    }
    finally
    {
      if (ReferenceEquals(_activeOperation, operation))
        _activeOperation = null;
    }
  }

  /// <summary>Behandelt alle Fehler selbst; die aufrufenden Eventhandler bleiben dadurch sicher.</summary>
  private async Task RunUpdateAsync(bool startInstaller)
  {
    if (_isBusy || _setupStarted || !CanDownloadUpdate(_update))
      return;

    _isBusy = true;
    InstallButton.IsEnabled = false;
    DownloadOnlyButton.IsEnabled = false;
    OpenReleaseButton.IsEnabled = false;
    CancelButton.Content = UiText.ButtonCancel;
    _downloadCts = new CancellationTokenSource();

    try
    {
      if (!startInstaller)
      {
        DisposePackage();
        SetStatus(UiText.UpdateStatusPreparing, isError: false);
        DownloadProgress.IsIndeterminate = true;
        DownloadProgress.Value = 0;

        var options = new UpdateDownloadOptions
        {
          UrlValidator = UpdateUrlValidator.ForSettings(_settings)
        };
        using var service = new UpdateDownloadService(options);
        var progress = new Progress<UpdateDownloadProgress>(UpdateProgressDisplay);
        _package = await service.DownloadAndVerifyAsync(_update, progress, _downloadCts.Token);
        _downloadCts.Token.ThrowIfCancellationRequested();

        DownloadProgress.IsIndeterminate = false;
        DownloadProgress.Value = 100;
        ProgressText.Text = UiText.UpdateProgressComplete(FormatBytes(_package.Length));
        TargetPathText.Text = _package.FilePath;
        SetupFileText.Text = _package.FileName;
        SetStatus(UiText.UpdateStatusVerified, isError: false);
        return;
      }

      // Nur das in diesem Fenster geprüfte Paket darf installiert werden.
      if (_package is not { } package)
        return;

      SetStatus(UiText.UpdateStatusStartingSetup, isError: false);

      // Erneute Prüfung von Signatur und Datei direkt vor dem Start;
      // die Datei bleibt während des Starts gegen Veränderung gesperrt.
      await UpdateInstaller.LaunchVerifiedSetupAsync(package, StartSetupProcess, _downloadCts.Token);

      _setupStarted = true;
      SetStatus(UiText.UpdateStatusSetupStarted, isError: false);
      CancelButton.Content = UiText.ButtonClose;

      // Kurz anzeigen lassen, dann die App regulär beenden: Der Installer
      // muss die laufende Instanz dann nicht mehr beenden.
      await Task.Delay(TimeSpan.FromSeconds(1.5));
    }
    catch (OperationCanceledException)
    {
      DiscardDownload();
      SetStatus(UiText.UpdateStatusCancelled, isError: true);
    }
    catch (Exception ex)
    {
      Logger.Error($"Update {(startInstaller ? "launch" : "download")} failed ({ex.GetType().Name}).");
      DiscardDownload();
      SetStatus(ex is UpdateSecurityException ? UiText.UpdateVerificationFailed
          : startInstaller ? UiText.UpdateLaunchFailed : UiText.UpdateDownloadFailed, isError: true);
    }
    finally
    {
      _isBusy = false;
      _downloadCts?.Dispose();
      _downloadCts = null;
      if (!_setupStarted)
        ResetButtons();
    }
  }

  /// <summary>
  /// Startet ausschließlich den übergebenen, bereits verifizierten absoluten Pfad.
  /// Keine Argumente, keine Shell-Interpolation, kein cmd/PowerShell.
  /// </summary>
  private static bool StartSetupProcess(string setupPath)
  {
    var startInfo = new ProcessStartInfo
    {
      FileName = setupPath,
      WorkingDirectory = Path.GetDirectoryName(setupPath) ?? Path.GetTempPath(),
      // ShellExecute ist für den Installer-Start nötig (u. a. für eine mögliche
      // UAC-Abfrage); gestartet wird nur der verifizierte absolute Pfad.
      UseShellExecute = true
    };

    using var process = Process.Start(startInfo);
    if (process is null)
    {
      Logger.Warn("Setup launch returned no process handle.");
      return false;
    }

    Logger.Info($"Started update setup process {process.Id}.");
    return true;
  }

  private void OpenReleaseButton_Click(object sender, RoutedEventArgs e)
  {
    try
    {
      Process.Start(new ProcessStartInfo(_update.ReleaseUrl) { UseShellExecute = true });
    }
    catch (Exception ex)
    {
      Logger.Error($"Could not open the release page ({ex.GetType().Name}).");
      SetStatus(UiText.UpdateOpenReleaseFailed, isError: true);
    }
  }

  private void CancelButton_Click(object sender, RoutedEventArgs e)
  {
    if (_isBusy && !_setupStarted && _downloadCts is { IsCancellationRequested: false })
    {
      _downloadCts.Cancel();
      return;
    }

    Close();
  }

  protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
  {
    if (_isBusy && _downloadCts is { IsCancellationRequested: false } && !_setupStarted)
      _downloadCts.Cancel();

    base.OnClosing(e);
  }

  protected override void OnClosed(EventArgs e)
  {
    // Bei laufender I/O übernimmt CancelAndCleanupAsync nach dem Abbruch das
    // Aufräumen; ein synchrones Löschen könnte sonst mit dem offenen Stream
    // kollidieren und ein verwaistes Verzeichnis hinterlassen.
    if (!_isBusy)
      DisposePackage();
    base.OnClosed(e);
  }

  public async Task CancelAndCleanupAsync()
  {
    // Nach dem Start ist die Dateisperre bereits freigegeben. Der Installer
    // muss nicht auf die verbleibende Anzeigezeit des Status warten.
    if (_setupStarted)
    {
      DisposePackage();
      return;
    }

    if (_downloadCts is { IsCancellationRequested: false })
      _downloadCts.Cancel();

    var operation = _activeOperation;
    if (operation is not null)
    {
      try
      {
        await operation;
      }
      catch (Exception ex)
      {
        Logger.Warn($"Update operation did not finish cleanly during shutdown ({ex.GetType().Name}).");
      }
    }

    DisposePackage();
  }

  private void DisposePackage()
  {
    try
    {
      _package?.Dispose();
    }
    catch (Exception ex)
    {
      Logger.Warn($"Update package cleanup failed ({ex.GetType().Name}).");
    }

    _package = null;
  }

  private void UpdateProgressDisplay(UpdateDownloadProgress progress)
  {
    DownloadProgress.IsIndeterminate = progress.TotalBytes is null;

    if (progress.TotalBytes is > 0)
    {
      var percent = Math.Clamp(progress.BytesDownloaded * 100.0 / progress.TotalBytes.Value, 0, 100);
      DownloadProgress.Value = percent;
      ProgressText.Text = UiText.UpdateProgressWithTotal(
        percent, FormatBytes(progress.BytesDownloaded), FormatBytes(progress.TotalBytes.Value));
      return;
    }

    ProgressText.Text = UiText.UpdateProgressPlain(FormatBytes(progress.BytesDownloaded));
  }

  private static string FormatBytes(long bytes)
  {
    string[] units = ["B", "KB", "MB", "GB"];
    var value = (double)bytes;
    var unit = 0;

    while (value >= 1024 && unit < units.Length - 1)
    {
      value /= 1024;
      unit++;
    }

    return $"{value:0.##} {units[unit]}";
  }

  private void DiscardDownload()
  {
    DisposePackage();
    DownloadProgress.IsIndeterminate = false;
    DownloadProgress.Value = 0;
    ProgressText.Text = "";
    TargetPathText.Text = TemporaryUpdateWorkspace.GetDefaultRoot();
  }

  private void ResetButtons()
  {
    var canDownload = CanDownloadUpdate(_update);
    InstallButton.IsEnabled = canDownload && _package is not null;
    DownloadOnlyButton.IsEnabled = canDownload && _package is null;
    OpenReleaseButton.IsEnabled = true;
    CancelButton.Content = UiText.ButtonClose;
  }

  internal static bool CanDownloadUpdate(UpdateCheckResult update)
    => update.IsUpdateAvailable && UpdateDownloadService.IsSigningConfigured &&
       !string.IsNullOrWhiteSpace(update.SetupDownloadUrl) &&
       !string.IsNullOrWhiteSpace(update.ChecksumsDownloadUrl);

  private void SetStatus(string text, bool isError)
  {
    StatusText.Text = text;
    StatusText.Foreground = isError
        ? System.Windows.Media.Brushes.Firebrick
        : System.Windows.Media.Brushes.DarkGreen;
    StatusText.BringIntoView();
  }
}
