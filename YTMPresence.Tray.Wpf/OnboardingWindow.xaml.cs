using System.Diagnostics;
using System.Windows;

using YTMPresence.Core;

namespace YTMPresence.TrayWpf;

public partial class OnboardingWindow : Window
{
  private readonly AppSettings _settings;
  internal Action<string> WriteClipboard { get; set; } = System.Windows.Clipboard.SetText;
  private readonly string _settingsPath;

  public event EventHandler? OpenSettingsRequested;

  public OnboardingWindow(AppSettings settings, string settingsPath, string version)
  {
    InitializeComponent();

    _settings = settings;
    _settingsPath = settingsPath;

    RefreshConnection();
    VersionText.Text = UiText.AppVersion(version);
  }

  internal void RefreshConnection()
  {
    CompanionUrlBox.Text = _settings.GetWebSocketEndpoint();
    StatusText.Text = "";
  }

  private void CopyTokenButton_Click(object sender, RoutedEventArgs e)
  {
    CopyToClipboard(_settings.SecurityToken, UiText.OnboardingTokenCopied);
  }

  private void CopyUrlButton_Click(object sender, RoutedEventArgs e)
  {
    CopyToClipboard(CompanionUrlBox.Text, UiText.OnboardingUrlCopied);
  }

  private void OpenYtmButton_Click(object sender, RoutedEventArgs e)
    => OpenLink("https://music.youtube.com/");

  private void OpenStoreButton_Click(object sender, RoutedEventArgs e)
    => OpenLink("https://chromewebstore.google.com/detail/ytm-discord-presence-brid/obdinnbalnbmpkcaopnhnkdgdkcgligi");

  private void OpenFirefoxButton_Click(object sender, RoutedEventArgs e)
    => OpenLink("https://github.com/Kentarohakase/YTMPresence#firefox-desktop");

  private void OpenLink(string url)
  {
    try
    {
      Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
    catch
    {
      SetStatus(UiText.OnboardingOpenLinkFailed, isError: true);
    }
  }

  private void OpenSettingsButton_Click(object sender, RoutedEventArgs e)
  {
    OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
  }

  private void DoneButton_Click(object sender, RoutedEventArgs e)
  {
    try
    {
      SettingsStore.Update(_settingsPath, _settings, new SettingsChanges { HasSeenOnboarding = true });
      Close();
    }
    catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
    {
      Logger.Warn($"Could not save setup completion ({ex.GetType().Name}).");
      SetStatus(UiText.OnboardingSaveFailed, isError: true);
    }
  }

  private void LaterButton_Click(object sender, RoutedEventArgs e)
  {
    Close();
  }

  private void CopyToClipboard(string value, string status)
  {
    try
    {
      WriteClipboard(value);
      SetStatus(status, isError: false);
    }
    catch (System.Runtime.InteropServices.ExternalException)
    {
      SetStatus(UiText.OnboardingCopyFailed, isError: true);
    }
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
