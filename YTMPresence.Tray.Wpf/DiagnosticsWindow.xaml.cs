using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

using YTMPresence.Core;

namespace YTMPresence.TrayWpf;

public partial class DiagnosticsWindow : Window
{
  private readonly Func<CompanionStatus?> _getStatus;
  private readonly AppSettings _settings;
  private readonly string _settingsPath;
  private readonly DispatcherTimer _timer;

  public DiagnosticsWindow(Func<CompanionStatus?> getStatus, AppSettings settings, string settingsPath)
  {
    InitializeComponent();

    _getStatus = getStatus;
    _settings = settings;
    _settingsPath = settingsPath;
    _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, __) => UpdateStatus(), Dispatcher);

    Loaded += (_, __) =>
    {
      UpdateStatus();
      _timer.Start();
    };

    Closed += (_, __) => _timer.Stop();
  }

  private void UpdateStatus()
  {
    var status = _getStatus();
    var version = GetAppVersion();
    var endpoint = _settings.GetWebSocketEndpoint();
    var logPath = Logger.GetCurrentLogFilePath();

    VersionText.Text = version;
    EndpointText.Text = WithoutToken(endpoint);
    SettingsText.Text = WithoutToken(_settingsPath);
    LogText.Text = WithoutToken(logPath);
    UpdatedText.Text = DateTime.Now.ToString("HH:mm:ss");
    UpdateCheckText.Text = DescribeUpdateCheck(
        _settings.LastSuccessfulUpdateCheckUtc, _settings.CheckForUpdatesOnStartup);

    if (status is null)
    {
      ServerText.Text = UiText.DiagNoServerData;
      ExtensionText.Text = UiText.DiagUnknown;
      DiscordText.Text = _settings.ShowInDiscord ? UiText.DiagUnknown : UiText.Hidden;
      TrackText.Text = UiText.DiagNoTrack;
      ProgressText.Text = "--";
      SecurityText.Text = UiText.DiagUnknown;
      return;
    }

    ServerText.Text = status.IsRunning ? UiText.DiagServerRunning : UiText.DiagServerStopped;
    ExtensionText.Text = WithoutToken(status switch
    {
      { ConnectedClients: 0 } => UiText.DiagExtensionDisconnected(AgeText(status.LastMessageUtc)),
      { HasCurrentTrack: false, ConnectedClients: > 1 } => $"{UiText.ConnectedWaiting} ({status.ConnectedClients})",
      { HasCurrentTrack: false } => UiText.ConnectedWaiting,
      _ => UiText.DiagExtensionConnected(status.ConnectedClients, AgeText(status.LastMessageUtc)) +
           (status.SelectedSource is { } source ? UiText.DiagSelectedSource(source, status.SelectedExtensionVersion) : "")
    });

    var reply = status switch
    {
      { DiscordNotRunning: true } => UiText.DiagDiscordNotRunning,
      { LastDiscordOutcome: DiscordCommandOutcome.Rejected } => UiText.DiagDiscordRejected(WithoutToken(status.LastDiscordError ?? UiText.DiagUnknown)),
      { LastDiscordOutcome: DiscordCommandOutcome.NoReply } => UiText.DiagDiscordNoReply,
      { DiscordOk: true, LastDiscordWasClear: true } => UiText.ClearConfirmed,
      { DiscordOk: true } => UiText.DiagDiscordOk(AgeText(status.LastDiscordOkUtc)),
      { LastDiscordError: { } error } => UiText.DiagDiscordError(WithoutToken(error)),
      _ => UiText.NoDiscordResponse
    };
    if (status.DiscordClearPending)
      reply = $"{UiText.ClearPending} · {reply}";
    DiscordText.Text = _settings.ShowInDiscord ? reply : $"{UiText.Hidden} · {reply}";

    TrackText.Text = status switch
    {
      { HasCurrentTrack: false } => UiText.DiagNoTrack,
      { IsAd: true } => UiText.Advertisement,
      _ when string.IsNullOrWhiteSpace(status.LastTitle) => UiText.DiagNoTrack,
      _ => WithoutToken($"{status.LastTitle} - {status.LastArtist ?? "YouTube Music"}")
    };
    ProgressText.Text = status.HasCurrentTrack && !status.IsAd
        ? FormatProgress(status.LastPositionSeconds, status.LastDurationSeconds, status.LastIsPlaying)
        : "--";
    SecurityText.Text = status.UnauthorizedMessages > 0
        ? UiText.DiagInvalidTokens(status.UnauthorizedMessages, AgeText(status.LastUnauthorizedUtc))
        : UiText.DiagSecurityOk;
  }

  private string WithoutToken(string value) => string.IsNullOrEmpty(_settings.SecurityToken)
      ? value
      : value.Replace(_settings.SecurityToken, "<redacted>", StringComparison.Ordinal);

  private DiagnosticReport CaptureReport() => DiagnosticReport.Capture(_getStatus(), _settings, DateTimeOffset.UtcNow);

  private static string FormatProgress(double? position, double? duration, bool? isPlaying)
  {
    var state = isPlaying == true ? UiText.DiagPlaying : UiText.DiagPaused;
    if (duration is not double d || d <= 0)
      return $"{FormatTime(position ?? 0)} / --:-- ({state})";

    return $"{FormatTime(position ?? 0)} / {FormatTime(d)} ({state})";
  }

  private static string FormatTime(double seconds)
  {
    if (!double.IsFinite(seconds) || seconds < 0 || seconds >= TimeSpan.MaxValue.TotalSeconds)
      seconds = 0;

    var ts = TimeSpan.FromSeconds(seconds);
    return ts.Hours > 0
        ? $"{ts.Hours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
        : $"{ts.Minutes}:{ts.Seconds:D2}";
  }

  private static string AgeText(DateTimeOffset? value)
  {
    if (value is null)
      return UiText.DiagNever;

    var age = DateTimeOffset.UtcNow - value.Value;
    if (age < TimeSpan.FromSeconds(5)) return UiText.DiagJustNow;
    if (age < TimeSpan.FromMinutes(1)) return $"{(int)age.TotalSeconds}s";
    if (age < TimeSpan.FromHours(1)) return $"{(int)age.TotalMinutes}m";
    if (age < TimeSpan.FromDays(1)) return $"{(int)age.TotalHours}h";
    return $"{(int)age.TotalDays}d";
  }

  /// <summary>
  /// Beschreibt den letzten erfolgreichen Update-Check und weist auf einen
  /// laenger anhaltenden Ausfall hin. Fehler beim Start landen bewusst nur im
  /// Log; ohne diese Zeile bliebe unbemerkt, dass seit Wochen kein Check mehr
  /// durchgelaufen ist.
  /// </summary>
  private static string DescribeUpdateCheck(DateTimeOffset? lastSuccessUtc, bool checkOnStartup)
  {
    var suffix = checkOnStartup ? "" : UiText.DiagUpdateCheckDisabled;

    if (lastSuccessUtc is null)
      return UiText.DiagUpdateCheckNever + suffix;

    var age = DateTimeOffset.UtcNow - lastSuccessUtc.Value;
    var text = UiText.DiagUpdateCheckLastSuccess(AgeText(lastSuccessUtc));

    if (age >= TimeSpan.FromDays(14))
      text += UiText.DiagUpdateCheckStale;

    return text + suffix;
  }

  private static string GetAppVersion()
  {
    var assembly = Assembly.GetExecutingAssembly();
    var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
    return string.IsNullOrWhiteSpace(version) ? "dev" : version;
  }

  private void CopyButton_Click(object sender, RoutedEventArgs e)
  {
    try
    {
      System.Windows.Clipboard.SetText(CaptureReport().Text);
      SetStatus(UiText.DiagCopied);
    }
    catch (ExternalException)
    {
      SetStatus(UiText.DiagCopyFailed, isError: true);
    }
  }

  private void CreateReportButton_Click(object sender, RoutedEventArgs e)
  {
    try
    {
      var logDirectory = Logger.GetLogDirectoryPath();
      var appDataDirectory = Directory.GetParent(logDirectory)?.FullName ?? logDirectory;
      var directory = Path.Combine(appDataDirectory, "diagnostics");
      var path = CaptureReport().SaveZip(directory);
      SetStatus(UiText.DiagReportCreated(path));
      OpenPath(directory);
    }
    catch (Exception ex)
    {
      Logger.Error($"Error creating diagnostic package ({ex.GetType().Name}).");
      SetStatus(UiText.DiagReportFailed(ex.Message), isError: true);
    }
  }

  private void SetStatus(string text, bool isError = false)
  {
    StatusText.Text = WithoutToken(text);
    StatusText.Foreground = isError
        ? System.Windows.Media.Brushes.Firebrick
        : System.Windows.Media.Brushes.DarkGreen;
    StatusText.BringIntoView();
  }

  private static void OpenPath(string path)
  {
    try
    {
      if (string.IsNullOrWhiteSpace(path))
        return;

      if (Directory.Exists(path) || File.Exists(path))
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
    catch (Exception ex)
    {
      Logger.Error($"Error opening the diagnostics folder ({ex.GetType().Name}).");
    }
  }

  private void CloseButton_Click(object sender, RoutedEventArgs e)
  {
    Close();
  }
}
