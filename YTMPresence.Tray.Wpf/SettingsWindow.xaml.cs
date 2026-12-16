using System.Windows;
using YTMPresence.Core;

namespace YTMPresence.TrayWpf;

public partial class SettingsWindow : Window
{
  private readonly AppSettings _settings;
  internal Action<string> WriteClipboard { get; set; } = System.Windows.Clipboard.SetText;
  private readonly string _settingsPath;

  private readonly SettingsChanges _original;
  private string? _pendingToken;

  public event EventHandler<SettingsSavedEventArgs>? SettingsSaved;

  public SettingsWindow(AppSettings settings, string settingsPath)
  {
    InitializeComponent();

    _settings = settings;
    _settingsPath = settingsPath;

    _original = SettingsChanges.Capture(settings);

    LoadSettings();
  }

  private void LoadSettings()
  {
    ListenHostBox.Text = _settings.ListenHost;
    ListenPortBox.Text = _settings.ListenPort.ToString();
    WebSocketPathBox.Text = _settings.WebSocketPath;

    MinUpdateSecondsBox.Text = _settings.MinDiscordUpdateSeconds.ToString();
    IdleClearSecondsBox.Text = _settings.IdleClearSeconds.ToString();
    PausedClearSecondsBox.Text = _settings.PausedClearSeconds.ToString();
    OnlyShowWhenPlayingBox.IsChecked = _settings.OnlyShowWhenPlaying;
    ShowAlbumArtInDiscordBox.IsChecked = _settings.ShowAlbumArtInDiscord;
    ShowTrackTitleInStatusBox.IsChecked = _settings.ShowTrackTitleInStatus;
    AdBehaviorBox.SelectedValue = _settings.AdBehavior.ToString();

    DiscordClientIdBox.Text = _settings.DiscordClientId;
  }

  private void CopyTokenButton_Click(object sender, RoutedEventArgs e)
  {
    try
    {
      WriteClipboard(_settings.SecurityToken);
      SetStatus(UiText.SettingsTokenCopied, isError: false);
    }
    catch (System.Runtime.InteropServices.ExternalException)
    {
      SetStatus(UiText.SettingsTokenCopyFailed, isError: true);
    }
  }

  private void GenerateTokenButton_Click(object sender, RoutedEventArgs e)
  {
    _pendingToken = SecurityTokenHelper.GenerateSecureToken();
    CopyTokenButton.IsEnabled = false;
    SetStatus(UiText.SettingsTokenGenerated, isError: false);
  }

  internal void TokenRotated()
  {
    _pendingToken = null;
    CopyTokenButton.IsEnabled = true;
    StatusText.Text = "";
  }

  private void CancelButton_Click(object sender, RoutedEventArgs e) => Close();

  private void SaveButton_Click(object sender, RoutedEventArgs e)
  {
    if (!TryReadInt(ListenPortBox, UiText.LabelPort, 1, 65535, out var listenPort)) return;
    if (!TryReadInt(MinUpdateSecondsBox, UiText.LabelDiscordUpdateInterval, 5, 300, out var minUpdateSeconds)) return;
    if (!TryReadInt(IdleClearSecondsBox, UiText.LabelIdleClearSeconds, 10, 3600, out var idleClearSeconds)) return;
    if (!TryReadInt(PausedClearSecondsBox, UiText.LabelPausedClearSeconds, 10, 3600, out var pausedClearSeconds)) return;

    var listenHost = ListenHostBox.Text.Trim();
    if (string.IsNullOrWhiteSpace(listenHost))
    {
      SetStatus(UiText.SettingsHostEmpty, isError: true);
      ListenHostBox.Focus();
      return;
    }

    if (listenHost.Contains("://", StringComparison.Ordinal) ||
        listenHost.Contains('/') ||
        listenHost.Contains('\\'))
    {
      SetStatus(UiText.SettingsHostNotUrl, isError: true);
      ListenHostBox.Focus();
      return;
    }

    var webSocketPath = WebSocketPathBox.Text.Trim();
    if (string.IsNullOrWhiteSpace(webSocketPath))
    {
      SetStatus(UiText.SettingsWebSocketPathEmpty, isError: true);
      WebSocketPathBox.Focus();
      return;
    }

    if (!webSocketPath.StartsWith('/'))
      webSocketPath = "/" + webSocketPath;

    if (webSocketPath.Any(char.IsWhiteSpace) ||
        webSocketPath.Contains('?') ||
        webSocketPath.Contains('#'))
    {
      SetStatus(UiText.SettingsWebSocketPathInvalid, isError: true);
      WebSocketPathBox.Focus();
      return;
    }

    var discordClientId = DiscordClientIdBox.Text.Trim();
    if (string.IsNullOrWhiteSpace(discordClientId))
    {
      SetStatus(UiText.SettingsClientIdEmpty, isError: true);
      DiscordClientIdBox.Focus();
      return;
    }

    var changes = new SettingsChanges
    {
      DiscordClientId = discordClientId,
      ListenHost = listenHost,
      ListenPort = listenPort,
      WebSocketPath = webSocketPath,
      MinDiscordUpdateSeconds = minUpdateSeconds,
      IdleClearSeconds = idleClearSeconds,
      PausedClearSeconds = pausedClearSeconds,
      OnlyShowWhenPlaying = OnlyShowWhenPlayingBox.IsChecked,
      ShowAlbumArtInDiscord = ShowAlbumArtInDiscordBox.IsChecked,
      ShowTrackTitleInStatus = ShowTrackTitleInStatusBox.IsChecked,
      AdBehavior = ReadAdBehavior(),
      SecurityToken = _pendingToken
    };

    bool requiresRestart;
    try
    {
      requiresRestart = SettingsStore.Update(_settingsPath, _settings, changes, _original);
    }
    catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
    {
      Logger.Error($"Could not save settings ({ex.GetType().Name}).");
      SetStatus(UiText.SettingsSaveFailed, isError: true);
      return;
    }

    SettingsSaved?.Invoke(this, new SettingsSavedEventArgs(requiresRestart));
    Close();
  }

  private AdBehavior? ReadAdBehavior()
  {
    var selectedValue = AdBehaviorBox.SelectedValue?.ToString();
    return Enum.TryParse<AdBehavior>(selectedValue, out var result)
        ? result
        : null;
  }

  private bool TryReadInt(System.Windows.Controls.TextBox box, string label, int min, int max, out int value)
  {
    if (!int.TryParse(box.Text.Trim(), out value))
    {
      SetStatus(UiText.SettingsNotANumber(label), isError: true);
      box.Focus();
      return false;
    }

    if (value < min || value > max)
    {
      SetStatus(UiText.SettingsOutOfRange(label, min, max), isError: true);
      box.Focus();
      return false;
    }

    return true;
  }

  private void SetStatus(string text, bool isError)
  {
    StatusText.Text = text;
    StatusText.Foreground = isError
        ? System.Windows.Media.Brushes.Firebrick
        : System.Windows.Media.Brushes.DarkGreen;
    StatusText.BringIntoView();
  }
}

public sealed class SettingsSavedEventArgs : EventArgs
{
  public SettingsSavedEventArgs(bool requiresServerRestart)
  {
    RequiresServerRestart = requiresServerRestart;
  }

  public bool RequiresServerRestart { get; }
}
