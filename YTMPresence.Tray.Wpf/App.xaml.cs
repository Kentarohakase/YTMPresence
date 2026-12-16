using Microsoft.Win32;

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

using YTMPresence.Core;
using YTMPresence.Core.Updates;

using ContextMenuStrip = System.Windows.Forms.ContextMenuStrip;
using NotifyIcon = System.Windows.Forms.NotifyIcon;
using ToolStripDropDownCloseReason = System.Windows.Forms.ToolStripDropDownCloseReason;
using ToolStripItem = System.Windows.Forms.ToolStripItem;
using ToolStripMenuItem = System.Windows.Forms.ToolStripMenuItem;
using ToolStripSeparator = System.Windows.Forms.ToolStripSeparator;
using ToolTipIcon = System.Windows.Forms.ToolTipIcon;

namespace YTMPresence.TrayWpf;

public partial class App : System.Windows.Application
{
  private const string RunRegistryValueName = "YTM Presence";

  private NotifyIcon? _trayIcon;

  // Was ein Klick auf die zuletzt gezeigte Benachrichtigung auslöst. Windows
  // meldet nur den Klick, nicht welche Benachrichtigung gemeint war; jede neue
  // Benachrichtigung ersetzt deshalb die Aktion der vorherigen.
  private Action? _notificationClickAction;

  private ToolStripMenuItem? _serverStatusItem;
  private ToolStripMenuItem? _extensionStatusItem;
  private ToolStripMenuItem? _discordStatusItem;
  private ToolStripMenuItem? _lastTrackItem;
  private ToolStripMenuItem? _securityItem;

  private ToolStripMenuItem? _autostartItem;
  private ToolStripMenuItem? _onlyShowWhenPlayingItem;
  private readonly Dictionary<AdBehavior, ToolStripMenuItem> _adItems = new();
  private ToolStripMenuItem? _showInDiscordItem;
  private ToolStripMenuItem? _copySongItem;
  private CompanionStatus? _displayedTrack;
  private ToolStripMenuItem? _checkUpdatesItem;
  private ToolStripMenuItem? _openLatestReleaseItem;
  private SettingsWindow? _settingsWindow;
  private OnboardingWindow? _onboardingWindow;
  private UpdateDownloadWindow? _updateDownloadWindow;
  private Task _updateCleanupTask = Task.CompletedTask;
  private DiagnosticsWindow? _diagnosticsWindow;

  private string _settingsPath = "";
  private AppSettings _settings = new();
  private CompanionServer? _server;

  // Der letzte Start scheiterte am belegten Port. Sonst stünde im Menü nur
  // "Server gestoppt", und der Grund wäre allein im Log zu finden.
  private bool _serverPortInUse;
  private readonly SemaphoreSlim _serverLifecycleGate = new(1, 1);
  private bool _isExiting;

  private DispatcherTimer? _statusTimer;

  private Mutex? _singleInstanceMutex;
  private bool _ownsSingleInstanceMutex;

  // Installer-Koordination: pfadgebundener Running-Mutex + Shutdown-Event,
  // damit der Installer genau diese Instanz höflich beenden kann.
  private Mutex? _installerRunningMutex;
  private EventWaitHandle? _installerShutdownEvent;
  private RegisteredWaitHandle? _installerShutdownWait;

  protected override async void OnStartup(StartupEventArgs e)
  {
    base.OnStartup(e);

    Logger.Initialize();
    Logger.Info("App OnStartup called.");

    DispatcherUnhandledException += App_DispatcherUnhandledException;

    if (!TryAcquireSingleInstanceMutex())
    {
      Logger.Warn("Second instance was prevented.");

      System.Windows.MessageBox.Show(
          UiText.AlreadyRunningMessage,
          UiText.AlreadyRunningTitle,
          MessageBoxButton.OK,
          MessageBoxImage.Information);

      Shutdown();
      return;
    }

    StartInstallerCoordination();

    try
    {
      LoadSettings(SettingsStore.GetDefaultSettingsPath());

      // Verwaiste Update-Verzeichnisse früherer Läufe altersbasiert entfernen.
      _ = Task.Run(() => TemporaryUpdateWorkspace.TryCleanupStale());

      CreateTray();

      _server = new CompanionServer(_settings);
      await StartServerSafeAsync(_server);

      _statusTimer = new DispatcherTimer(
          TimeSpan.FromSeconds(1),
          DispatcherPriority.Background,
          (_, __) => UpdateTrayStatus(),
          Dispatcher);

      _statusTimer.Start();

      if (_settings.CheckForUpdatesOnStartup)
        _ = CheckForUpdatesAsync(showUpToDate: false);

      ShowOnboardingIfNeeded();

      Logger.Info("App started successfully.");
    }
    catch (Exception ex)
    {
      Logger.Error(ex, "Error while starting app.");

      System.Windows.MessageBox.Show(
          UiText.StartupErrorMessage,
          UiText.StartupErrorTitle,
          MessageBoxButton.OK,
          MessageBoxImage.Error);

      Shutdown();
    }
  }

  protected override async void OnExit(ExitEventArgs e)
  {
    Logger.Info("App is shutting down.");
    _isExiting = true;

    try { _statusTimer?.Stop(); } catch { }
    _trayIcon?.ContextMenuStrip?.Dispose();
    _trayIcon?.Dispose();

    if (_updateDownloadWindow is not null)
      await _updateDownloadWindow.CancelAndCleanupAsync();
    await _updateCleanupTask;

    await _serverLifecycleGate.WaitAsync();
    try
    {
      var server = _server;
      _server = null;

      if (server is not null)
      {
        try { await server.DisposeAsync(); }
        catch (Exception ex) { Logger.Error(ex, "Error while disposing server."); }
      }
    }
    finally
    {
      _serverLifecycleGate.Release();
    }

    StopInstallerCoordination();
    ReleaseSingleInstanceMutex();

    base.OnExit(e);
  }

  private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
  {
    Logger.Error(e.Exception, "Unhandled UI exception.");
    e.Handled = true;

    try
    {
      ShowNotification(
          4000,
          UiText.UnexpectedErrorTitle,
          UiText.UnexpectedErrorMessage,
          ToolTipIcon.Error);
    }
    catch
    {
    }
  }

  private bool TryAcquireSingleInstanceMutex()
  {
    try
    {
      var sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
      var safeSid = string.Concat(sid.Select(c => char.IsLetterOrDigit(c) ? c : '_'));

      var mutexName = $@"Local\YTMPresence_{safeSid}";
      _singleInstanceMutex = new Mutex(initiallyOwned: true, name: mutexName, createdNew: out var createdNew);
      _ownsSingleInstanceMutex = createdNew;

      return createdNew;
    }
    catch (Exception ex)
    {
      Logger.Error(ex, "Error creating single instance mutex.");
      return true;
    }
  }

  private void ReleaseSingleInstanceMutex()
  {
    try
    {
      if (_singleInstanceMutex is not null)
      {
        if (_ownsSingleInstanceMutex)
          _singleInstanceMutex.ReleaseMutex();

        _singleInstanceMutex.Dispose();
        _singleInstanceMutex = null;
        _ownsSingleInstanceMutex = false;
      }
    }
    catch (Exception ex)
    {
      Logger.Error(ex, "Error releasing single instance mutex.");
    }
  }

  /// <summary>
  /// Macht diese Instanz für den Installer auffindbar (pfadgebundener Mutex)
  /// und wartet auf dessen Shutdown-Signal. Der Installer signalisiert nur
  /// die Instanz, die aus dem Zielverzeichnis der Installation läuft.
  /// </summary>
  private void StartInstallerCoordination()
  {
    try
    {
      var appDirectory = AppContext.BaseDirectory;

      _installerRunningMutex = new Mutex(
          initiallyOwned: false,
          InstallerCoordination.GetRunningMutexName(appDirectory));

      _installerShutdownEvent = new EventWaitHandle(
          initialState: false,
          EventResetMode.ManualReset,
          InstallerCoordination.GetShutdownEventName(appDirectory));

      _installerShutdownWait = ThreadPool.RegisterWaitForSingleObject(
          _installerShutdownEvent,
          (_, _) => Dispatcher.BeginInvoke(() =>
          {
            if (_isExiting)
              return;

            Logger.Info("Shutdown was requested by the installer.");
            Shutdown();
          }),
          state: null,
          Timeout.Infinite,
          executeOnlyOnce: true);
    }
    catch (Exception ex)
    {
      // Ohne Koordination läuft die App normal weiter; der Installer nutzt
      // dann den Restart Manager als Rückfallebene.
      Logger.Error(ex, "Error starting installer coordination.");
    }
  }

  private void StopInstallerCoordination()
  {
    try
    {
      _installerShutdownWait?.Unregister(null);
      _installerShutdownWait = null;

      _installerShutdownEvent?.Dispose();
      _installerShutdownEvent = null;

      _installerRunningMutex?.Dispose();
      _installerRunningMutex = null;
    }
    catch (Exception ex)
    {
      Logger.Error(ex, "Error stopping installer coordination.");
    }
  }

  internal void LoadSettings(string path)
  {
    _settings = SettingsStore.LoadOrCreateDefault(path);
    _settingsPath = path;
  }

  private void CreateTray()
  {
    _trayIcon = new NotifyIcon
    {
      Visible = true,
      Text = $"{UiText.AppName} {DisplayVersion()}",
      Icon = LoadTrayIcon() ?? System.Drawing.SystemIcons.Application
    };
    _trayIcon.BalloonTipClicked += (_, __) =>
    {
      var action = _notificationClickAction;
      _notificationClickAction = null;
      action?.Invoke();
    };

    _trayIcon.ContextMenuStrip = CreateTrayMenu(IsAutoStartEnabled());
  }

  internal ContextMenuStrip CreateTrayMenu(bool autostartEnabled)
  {
    _serverStatusItem = new ToolStripMenuItem(UiText.ServerStarting) { Enabled = false };
    _extensionStatusItem = new ToolStripMenuItem(UiText.Disconnected) { Enabled = false };
    _discordStatusItem = new ToolStripMenuItem(UiText.NoDiscordResponse) { Enabled = false };
    _lastTrackItem = new ToolStripMenuItem(UiText.DiagNoTrack) { Enabled = false };
    _securityItem = new ToolStripMenuItem(UiText.SecurityNone) { Enabled = false };

    _adItems.Clear();
    _showInDiscordItem = new ToolStripMenuItem(UiText.ShowInDiscord);
    _showInDiscordItem.Click += async (_, _) =>
        await ChangePresenceAsync(new SettingsChanges { ShowInDiscord = !_settings.ShowInDiscord });
    _copySongItem = new ToolStripMenuItem(UiText.CopySongLink) { Enabled = false };
    _copySongItem.Click += (_, _) => CopySongLink();

    var display = new ToolStripMenuItem(UiText.DisplayMenu);
    _onlyShowWhenPlayingItem = new ToolStripMenuItem(UiText.OnlyShowWhenPlaying);
    _onlyShowWhenPlayingItem.Click += async (_, _) =>
        await ChangePresenceAsync(new SettingsChanges { OnlyShowWhenPlaying = !_settings.OnlyShowWhenPlaying });
    display.DropDownItems.Add(_onlyShowWhenPlayingItem);
    display.DropDownItems.Add(new ToolStripSeparator());
    display.DropDownItems.Add(new ToolStripMenuItem(UiText.LabelAds) { Enabled = false });
    AddAdOption(AdBehavior.ShowAdvertisement, UiText.AdShowAdvertisement);
    AddAdOption(AdBehavior.Ignore, UiText.AdIgnore);
    AddAdOption(AdBehavior.Clear, UiText.AdClear);
    SyncPresenceMenuItems();

    void AddAdOption(AdBehavior behavior, string label)
    {
      var item = new ToolStripMenuItem(label);
      item.Click += async (_, _) =>
      {
        if (_settings.AdBehavior != behavior)
          await ChangePresenceAsync(new SettingsChanges { AdBehavior = behavior });
      };
      _adItems[behavior] = item;
      display.DropDownItems.Add(item);
    }

    _autostartItem = new ToolStripMenuItem(UiText.AutostartEnable)
    {
      CheckOnClick = true,
      Checked = autostartEnabled
    };
    _autostartItem.Click += (_, __) =>
    {
      try
      {
        SetAutoStart(_autostartItem.Checked);
        Logger.Info($"Autostart set to {_autostartItem.Checked}.");
      }
      catch (Exception ex)
      {
        Logger.Error(ex, "Error toggling autostart.");
        _autostartItem.Checked = IsAutoStartEnabled();
      }
    };

    var copyTokenItem = new ToolStripMenuItem(UiText.CopyToken);
    copyTokenItem.Click += (_, __) => CopyTokenToClipboard(renewed: false);

    var rotateTokenItem = new ToolStripMenuItem(UiText.GenerateNewToken);
    rotateTokenItem.Click += (_, __) => RotateToken();

    var settingsItem = new ToolStripMenuItem(UiText.Settings);
    settingsItem.Click += (_, __) => ShowSettingsWindow();

    var onboardingItem = new ToolStripMenuItem(UiText.OpenOnboarding);
    onboardingItem.Click += (_, __) => ShowOnboardingWindow();

    var diagnosticsItem = new ToolStripMenuItem(UiText.Diagnostics);
    diagnosticsItem.Click += (_, __) => ShowDiagnosticsWindow();

    _checkUpdatesItem = new ToolStripMenuItem(UiText.CheckForUpdates);
    _checkUpdatesItem.Click += async (_, __) => await CheckForUpdatesAsync(showUpToDate: true);

    _openLatestReleaseItem = new ToolStripMenuItem(UiText.OpenLatestRelease) { Visible = false };
    _openLatestReleaseItem.Click += (_, __) => OpenUpdateTarget(_openLatestReleaseItem.Tag);

    var openYtmItem = new ToolStripMenuItem(UiText.OpenYtm);
    openYtmItem.Click += (_, __) => OpenUrl("https://music.youtube.com/");

    var openLogItem = new ToolStripMenuItem(UiText.OpenLog);
    openLogItem.Click += (_, __) => OpenPath(Logger.GetCurrentLogFilePath());

    var openLogFolderItem = new ToolStripMenuItem(UiText.OpenLogFolder);
    openLogFolderItem.Click += (_, __) => OpenPath(Logger.GetLogDirectoryPath());

    var exitItem = new ToolStripMenuItem(UiText.Exit);
    exitItem.Click += (_, __) => Shutdown();

    var setup = new ToolStripMenuItem(UiText.SetupMenu);
    setup.DropDownItems.AddRange(new ToolStripItem[] { onboardingItem, _autostartItem, copyTokenItem });
    var maintenance = new ToolStripMenuItem(UiText.MaintenanceMenu);
    maintenance.DropDownItems.AddRange(new ToolStripItem[]
    {
      _serverStatusItem, _securityItem, new ToolStripSeparator(),
      openLogItem, openLogFolderItem, new ToolStripSeparator(), rotateTokenItem
    });

    var versionItem = new ToolStripMenuItem(UiText.AppVersion(DisplayVersion())) { Enabled = false };
    var menu = new ContextMenuStrip();
    menu.Items.AddRange(new ToolStripItem[]
    {
      _extensionStatusItem, _lastTrackItem, _discordStatusItem, new ToolStripSeparator(),
      _showInDiscordItem, _copySongItem, openYtmItem, display, new ToolStripSeparator(),
      settingsItem, diagnosticsItem, setup, maintenance, new ToolStripSeparator(),
      versionItem, _checkUpdatesItem, _openLatestReleaseItem, new ToolStripSeparator(), exitItem
    });
    menu.Opening += (_, _) => UpdateTrayStatus();

    // Ein Klick auf einen Eintrag schließt das Menü sonst sofort. Bei der
    // Update-Suche bleibt es offen: Der Eintrag zeigt den Fortschritt, und ein
    // gefundenes Update erscheint gleich darunter als eigener Eintrag.
    // ItemClicked kommt vor Closing, das selbst nicht sagt, welcher Eintrag
    // geklickt wurde.
    ToolStripItem? clickedItem = null;
    menu.ItemClicked += (_, e) => clickedItem = e.ClickedItem;
    menu.Closing += (_, e) =>
    {
      if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked &&
          ReferenceEquals(clickedItem, _checkUpdatesItem))
      {
        e.Cancel = true;
      }

      clickedItem = null;
    };

    return menu;
  }

  /// <summary>
  /// Zeigt eine Benachrichtigung am Tray-Symbol. <paramref name="onClick"/>
  /// läuft, wenn die Benachrichtigung angeklickt wird, solange keine neuere
  /// sie ersetzt hat.
  /// </summary>
  private void ShowNotification(int timeoutMs, string title, string text, ToolTipIcon icon, Action? onClick = null)
  {
    if (_trayIcon is null)
      return;

    _notificationClickAction = onClick;
    _trayIcon.ShowBalloonTip(timeoutMs, title, text, icon);
  }

  private static System.Drawing.Icon? LoadTrayIcon()
  {
    try
    {
      var assembly = Assembly.GetExecutingAssembly();
      const string resourceName = "YTMPresence.TrayWpf.Assets.app.ico";

      using var stream = assembly.GetManifestResourceStream(resourceName);
      if (stream is null)
        return null;

      // app.ico enthält mehrere Größen. Ohne Angabe nähme Icon die 32-px-
      // Fassung und der Infobereich skalierte sie herunter; SmallIconSize
      // folgt der DPI-Skalierung (16 px bei 100 %, 24 px bei 150 %).
      return new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
    }
    catch
    {
      return null;
    }
  }

  private async Task StartServerSafeAsync(CompanionServer server)
  {
    try
    {
      await server.StartAsync();
      _serverPortInUse = false;
      Logger.Info("Server started successfully.");
    }
    catch (Exception ex)
    {
      Logger.Error(ex, "Error while starting server.");

      _serverPortInUse = CompanionServer.IsAddressInUse(ex);
      if (_serverPortInUse)
      {
        ShowNotification(
            10000,
            UiText.ErrorTitle,
            UiText.PortInUseMessage(_settings.ListenPort),
            ToolTipIcon.Warning);
      }
    }
  }

  private void UpdateTrayStatus()
  {
    if (_isExiting) return;
    UpdateTrayStatus(_server?.GetStatusSnapshot());
  }

  internal void UpdateTrayStatus(CompanionStatus? status)
  {
    _displayedTrack = status;
    _copySongItem!.Enabled = status?.SongLink is not null;
    if (status is null)
    {
      _serverStatusItem!.Text = _extensionStatusItem!.Text = UiText.ServerStarting;
      _lastTrackItem!.Text = UiText.DiagNoTrack;
      _discordStatusItem!.Text = _settings.ShowInDiscord ? UiText.NoDiscordResponse : UiText.Hidden;
      _securityItem!.Text = UiText.SecurityNone;
      return;
    }

    _serverStatusItem!.Text = status.IsRunning
        ? UiText.ServerRunning(_settings.ListenHost, _settings.ListenPort, _settings.WebSocketPath)
        : _serverPortInUse
            ? UiText.ServerPortInUse(_settings.ListenPort)
            : UiText.ServerStopped;

    _extensionStatusItem!.Text = !status.IsRunning ? _serverStatusItem.Text
        : status.ConnectedClients == 0 ? UiText.Disconnected
        : status.SelectedSource is { } source && status.HasCurrentTrack
            ? UiText.ActiveSource(source, status.ConnectedClients)
            : UiText.ConnectedWaiting;

    _lastTrackItem!.Text = !status.HasCurrentTrack ? UiText.DiagNoTrack
        : status.IsAd ? UiText.Advertisement
        : TrackLabel(status);
    _discordStatusItem!.Text = DiscordLabel(status);

    var age = status.LastUnauthorizedUtc is { } time
        ? " · " + AgeText(DateTimeOffset.UtcNow - time)
        : "";
    _securityItem!.Text = status.UnauthorizedMessages > 0
        ? UiText.SecurityInvalid(status.UnauthorizedMessages, age)
        : UiText.SecurityOk;

    if (_trayIcon is not null)
    {
      var mode = !_settings.ShowInDiscord ? UiText.Hidden
          : status.HasCurrentTrack ? UiText.TooltipActive : UiText.TooltipWaiting;
      _trayIcon.Text = Truncate($"{UiText.AppName} {DisplayVersion()} - {mode}", 63);
    }
  }

  private string DiscordLabel(CompanionStatus status)
  {
    var prefix = UiText.GroupDiscord + ": ";
    if (status.DiscordClearPending) return prefix + UiText.ClearPending;
    if (!status.IsRunning && !_settings.ShowInDiscord) return prefix + UiText.Hidden;
    if (status.DiscordNotRunning) return UiText.DiscordNotRunning;
    if (status.LastDiscordOutcome == DiscordCommandOutcome.NoReply) return UiText.DiscordNoReply;
    if (status.LastDiscordOutcome == DiscordCommandOutcome.Rejected) return prefix + UiText.DiscordDeclined;
    if (!status.DiscordOk)
      return prefix + (status.LastDiscordError is null ? UiText.NoDiscordResponse : UiText.DiscordFailed);

    return prefix + (status.LastDiscordWasClear ? UiText.ClearConfirmed : UiText.DiscordAccepted);
  }

  private string TrackLabel(CompanionStatus status)
  {
    var text = string.IsNullOrEmpty(status.LastArtist)
        ? status.LastTitle ?? "" : $"{status.LastTitle} - {status.LastArtist}";
    if (!string.IsNullOrEmpty(_settings.SecurityToken))
      text = text.Replace(_settings.SecurityToken, "<redacted>", StringComparison.Ordinal);
    text = text.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
    var font = _lastTrackItem!.Font;
    var limit = 320 * (_lastTrackItem.Owner?.DeviceDpi ?? 96) / 96;
    int Width(string value) => System.Windows.Forms.TextRenderer.MeasureText(value, font,
        System.Drawing.Size.Empty, System.Windows.Forms.TextFormatFlags.NoPrefix).Width;
    if (text.Length > 0 && Width(text) > limit)
    {
      var ends = System.Globalization.StringInfo.ParseCombiningCharacters(text);
      var lo = 0;
      var hi = ends.Length;
      while (lo + 1 < hi)
      {
        var mid = (lo + hi) / 2;
        if (Width(text[..ends[mid]] + "…") <= limit) lo = mid;
        else hi = mid;
      }
      text = text[..ends[lo]] + "…";
    }
    return UiText.TrackInfo(status.LastIsPlaying == true, text.Replace("&", "&&"));
  }

  private void CopySongLink()
  {
    var link = _displayedTrack is null ? null : _server?.GetCurrentSongLink(_displayedTrack);
    if (link is null)
    {
      ShowNotification(3500, UiText.CopySongLink, UiText.SongChanged, ToolTipIcon.Warning);
      UpdateTrayStatus();
      return;
    }

    try
    {
      System.Windows.Clipboard.SetText(link);
    }
    catch (ExternalException)
    {
      ShowNotification(3500, UiText.CopySongLink, UiText.OnboardingCopyFailed, ToolTipIcon.Warning);
    }
  }

  private async Task ChangePresenceAsync(SettingsChanges changes)
  {
    // Stop sending before the disk write. Enabling waits for a successful save.
    var hide = changes.ShowInDiscord == false;
    var clear = hide ? ApplyPresenceAsync(false) : null;
    var saved = TrySave(changes);
    SyncPresenceMenuItems();
    if (clear is not null)
      await clear;
    else if (saved && _settings.ShowInDiscord)
      await ApplyPresenceAsync(true);
    UpdateTrayStatus();
  }

  private bool TrySave(SettingsChanges changes)
  {
    try
    {
      SettingsStore.Update(_settingsPath, _settings, changes);
      return true;
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
    {
      Logger.Warn($"Could not save settings ({ex.GetType().Name}).");
      ShowNotification(8000, UiText.ErrorTitle,
          changes.ShowInDiscord == false ? UiText.HiddenForSession : UiText.SettingsSaveFailed,
          ToolTipIcon.Warning);
      return false;
    }
  }

  private async Task ApplyPresenceAsync(bool enabled)
  {
    var server = _server;
    if (server is null) return;
    try
    {
      await server.SetShowInDiscordAsync(enabled);
    }
    catch (Exception ex) when ((ex is ObjectDisposedException or OperationCanceledException) && server != _server)
    {
      // The replacement reads the saved visibility when it starts.
      Logger.Info("Presence change interrupted by server shutdown.");
    }
  }

  private void ShowSettingsWindow()
  {
    if (_settingsWindow is not null)
    {
      _settingsWindow.Activate();
      return;
    }

    _settingsWindow = new SettingsWindow(_settings, _settingsPath);
    _settingsWindow.Closed += (_, __) => _settingsWindow = null;
    _settingsWindow.SettingsSaved += async (_, args) =>
    {
      SyncPresenceMenuItems();

      if (args.RequiresServerRestart)
      {
        _onboardingWindow?.RefreshConnection();
        await RestartServerAsync();
      }
      else if (_settings.ShowInDiscord)
        await ApplyPresenceAsync(true);

      Logger.Info($"Settings window saved. Restart required: {args.RequiresServerRestart}.");
    };

    _settingsWindow.Show();
    _settingsWindow.Activate();
  }

  private void ShowOnboardingIfNeeded()
  {
    if (_settings.HasSeenOnboarding)
      return;

    Dispatcher.BeginInvoke((Action)ShowOnboardingWindow, DispatcherPriority.ApplicationIdle);
  }

  private void ShowOnboardingWindow()
  {
    if (_onboardingWindow is not null)
    {
      _onboardingWindow.Activate();
      return;
    }

    _onboardingWindow = new OnboardingWindow(_settings, _settingsPath, DisplayVersion());
    _onboardingWindow.OpenSettingsRequested += (_, __) => ShowSettingsWindow();
    _onboardingWindow.Closed += (_, __) => _onboardingWindow = null;
    _onboardingWindow.Show();
    _onboardingWindow.Activate();
  }

  private void ShowUpdateDownloadWindow(UpdateCheckResult update)
  {
    if (_updateDownloadWindow is not null)
    {
      _updateDownloadWindow.Activate();
      return;
    }

    var window = new UpdateDownloadWindow(update, _settings);
    _updateDownloadWindow = window;
    window.Closed += (_, __) =>
    {
      _updateCleanupTask = window.CancelAndCleanupAsync();
      if (ReferenceEquals(_updateDownloadWindow, window))
        _updateDownloadWindow = null;
    };
    window.Show();
    window.Activate();
  }

  private void ShowDiagnosticsWindow()
  {
    if (_diagnosticsWindow is not null)
    {
      _diagnosticsWindow.Activate();
      return;
    }

    _diagnosticsWindow = new DiagnosticsWindow(() => _server?.GetStatusSnapshot(), _settings, _settingsPath);
    _diagnosticsWindow.Closed += (_, __) => _diagnosticsWindow = null;
    _diagnosticsWindow.Show();
    _diagnosticsWindow.Activate();
  }

  private void SyncPresenceMenuItems()
  {
    if (_onlyShowWhenPlayingItem is not null)
      _onlyShowWhenPlayingItem.Checked = _settings.OnlyShowWhenPlaying;

    if (_showInDiscordItem is not null)
      _showInDiscordItem.Checked = _settings.ShowInDiscord;

    foreach (var (behavior, item) in _adItems)
      item.Checked = behavior == _settings.AdBehavior;
  }

  private void RotateToken()
  {
    if (!TrySave(new SettingsChanges { SecurityToken = SecurityTokenHelper.GenerateSecureToken() }))
      return;

    _settingsWindow?.TokenRotated();
    _onboardingWindow?.RefreshConnection();
    _ = RestartServerAsync();
    CopyTokenToClipboard(renewed: true);
  }

  private void CopyTokenToClipboard(bool renewed)
  {
    try
    {
      System.Windows.Clipboard.SetText(_settings.SecurityToken);
      ShowNotification(3500, renewed ? UiText.TokenRenewedTitle : UiText.TokenCopyTitle,
          renewed ? UiText.TokenRenewedMessage : UiText.TokenCopyMessage, ToolTipIcon.Info);
    }
    catch (ExternalException)
    {
      ShowNotification(5000, UiText.ErrorTitle,
          renewed ? UiText.TokenRenewedCopyFailed : UiText.SettingsTokenCopyFailed, ToolTipIcon.Warning);
    }
  }

  private async Task RestartServerAsync()
  {
    await _serverLifecycleGate.WaitAsync();
    try
    {
      if (_isExiting)
        return;

      Logger.Info("Server restarting.");

      var previousServer = _server;
      _server = null;
      UpdateTrayStatus();

      if (previousServer is not null)
        await previousServer.DisposeAsync();

      if (_isExiting)
        return;

      var replacementServer = new CompanionServer(_settings);
      _server = replacementServer;
      await StartServerSafeAsync(replacementServer);
    }
    catch (Exception ex)
    {
      Logger.Error(ex, "Error while restarting server.");
    }
    finally
    {
      _serverLifecycleGate.Release();
    }
  }

  private async Task CheckForUpdatesAsync(bool showUpToDate)
  {
    if (_checkUpdatesItem is not null)
    {
      _checkUpdatesItem.Enabled = false;
      _checkUpdatesItem.Text = UiText.UpdateChecking;
    }

    try
    {
      var result = await UpdateChecker.CheckLatestAsync(GetAppVersion(), _settings, CancellationToken.None);

      if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
      {
        Logger.Warn($"Update check failed: {result.ErrorMessage}");

        if (showUpToDate)
        {
          ShowNotification(
              4500,
              UiText.ErrorTitle,
              UiText.UpdateCheckFailed(result.ErrorMessage),
              ToolTipIcon.Warning);
        }

        return;
      }

      // Erst hier gilt der Check als durchgelaufen: Die Metadaten wurden
      // geladen und ausgewertet, unabhaengig davon ob ein Update vorliegt.
      try
      {
        SettingsStore.Update(_settingsPath, _settings, new SettingsChanges { LastSuccessfulUpdateCheckUtc = DateTimeOffset.UtcNow });
      }
      catch (Exception ex)
      {
        Logger.Warn($"Could not persist the update check timestamp: {ex.Message}");
      }

      if (result.IsUpdateAvailable)
      {
        var updateUrl = string.IsNullOrWhiteSpace(result.SetupDownloadUrl)
            ? result.ReleaseUrl
            : result.SetupDownloadUrl;

        Logger.Info($"Update available: {result.LatestVersion} ({updateUrl}).");

        // Mit Setup führen Menüeintrag und Benachrichtigung zum Update-Fenster,
        // sonst zur Release-Seite.
        var hasSetup = !string.IsNullOrWhiteSpace(result.SetupDownloadUrl);
        object? updateTarget = hasSetup ? result : updateUrl;

        if (_openLatestReleaseItem is not null)
        {
          _openLatestReleaseItem.Text = hasSetup
              ? UiText.DownloadUpdate(result.LatestVersion)
              : UiText.UpdateAvailable(result.LatestVersion);
          _openLatestReleaseItem.Tag = updateTarget;
          _openLatestReleaseItem.Visible = true;
        }

        ShowNotification(
            6500,
            UiText.UpdateAvailable(result.LatestVersion),
            hasSetup
                ? UiText.UpdateAvailableMessage(result.LatestVersion)
                : UiText.UpdateAvailableReleaseMessage(result.LatestVersion),
            ToolTipIcon.Info,
            onClick: () => OpenUpdateTarget(updateTarget));

        return;
      }

      if (_openLatestReleaseItem is not null)
        _openLatestReleaseItem.Visible = false;

      Logger.Info($"No update available. Current version: {result.CurrentVersion}.");

      if (showUpToDate)
      {
        ShowNotification(
            3500,
            UiText.AppName,
            UiText.NoUpdateAvailable(result.CurrentVersion),
            ToolTipIcon.Info);
      }
    }
    catch (Exception ex)
    {
      Logger.Error(ex, "Update check failed.");

      if (showUpToDate)
      {
        ShowNotification(
            4500,
            UiText.ErrorTitle,
            UiText.UpdateCheckFailed(ex.Message),
            ToolTipIcon.Warning);
      }
    }
    finally
    {
      if (_checkUpdatesItem is not null)
      {
        _checkUpdatesItem.Enabled = true;
        _checkUpdatesItem.Text = UiText.CheckForUpdates;
      }
    }
  }

  private static string AgeText(TimeSpan age)
  {
    if (age < TimeSpan.FromSeconds(5)) return UiText.JustNow;
    if (age < TimeSpan.FromMinutes(1)) return UiText.SecondsAgo((int)age.TotalSeconds);
    if (age < TimeSpan.FromHours(1)) return UiText.MinutesAgo((int)age.TotalMinutes);
    return UiText.HoursAgo((int)age.TotalHours);
  }

  private static string Truncate(string text, int max)
      => text.Length <= max ? text : text[..max];

  private static string DisplayVersion() => GetAppVersion().Split('+')[0];

  private static string GetAppVersion()
  {
    var assembly = Assembly.GetExecutingAssembly();
    var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
    return string.IsNullOrWhiteSpace(version) ? "dev" : version;
  }

  private static void OpenUrl(string url)
  {
    try
    {
      Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
    catch (Exception ex)
    {
      Logger.Error(ex, $"Error opening URL: {url}");
    }
  }

  private void OpenUpdateTarget(object? target)
  {
    if (target is UpdateCheckResult update &&
        !string.IsNullOrWhiteSpace(update.SetupDownloadUrl))
    {
      ShowUpdateDownloadWindow(update);
      return;
    }

    var url = target?.ToString();
    OpenUrl(string.IsNullOrWhiteSpace(url) ? "https://github.com/Kentarohakase/YTMPresence/releases" : url);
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
      Logger.Error(ex, $"Error opening path: {path}");
    }
  }

  private static bool IsAutoStartEnabled()
  {
    const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    using var key = Registry.CurrentUser.OpenSubKey(runKey, writable: false);
    return key?.GetValue(RunRegistryValueName) is string s && !string.IsNullOrWhiteSpace(s);
  }

  private static void SetAutoStart(bool enable)
  {
    const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    using var key = Registry.CurrentUser.CreateSubKey(runKey);

    if (!enable)
    {
      key.DeleteValue(RunRegistryValueName, throwOnMissingValue: false);
      return;
    }

    var exePath = Environment.ProcessPath ?? throw new InvalidOperationException("ProcessPath not available.");
    key.SetValue(RunRegistryValueName, $"\"{exePath}\"");
  }
}
