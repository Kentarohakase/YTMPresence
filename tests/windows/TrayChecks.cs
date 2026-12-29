using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using YTMPresence.Core;
using YTMPresence.TrayWpf;
using WpfButton = System.Windows.Controls.Button;

namespace YTMPresence.Windows.Tests;

internal static class TrayChecks
{
  private static readonly CompanionStatus Waiting = new(true, 1, null, null, null, null, null, null,
      null, null, null, 0, null, false, null, null);

  internal static void CheckStatus(App app, bool german)
  {
    using var menu = app.CreateTrayMenu(autostartEnabled: null);
    var setup = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == UiText.SetupMenu);
    var maintenance = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == UiText.MaintenanceMenu);
    Check(setup.DropDownItems[1].Text == UiText.AutostartUnavailable && !setup.DropDownItems[1].Enabled);
    Check(setup.DropDownItems[2].Enabled);
    app.UpdateTrayStatus(Waiting with { UnauthorizedMessages = 1 });
    Check(maintenance.DropDownItems[1].Text == (german ? "Sicherheit: 1 ungültiger Token" : "Security: 1 invalid token"));
    app.UpdateTrayStatus(Waiting with { DiscordNotRunning = true });
    Check(menu.Items[2].Text == UiText.DiscordNotRunning);
    app.UpdateTrayStatus(Waiting with { LastDiscordOutcome = DiscordCommandOutcome.NoReply });
    Check(menu.Items[2].Text == UiText.DiscordNoReply);
    app.UpdateTrayStatus(Waiting with { LastDiscordOutcome = DiscordCommandOutcome.Rejected });
    Check(menu.Items[2].Text!.Contains(UiText.DiscordDeclined));

    Check(UiText.DiagUpdateCheckLastSuccess(UiText.AgeText(TimeSpan.Zero)) ==
        (german ? "Zuletzt erfolgreich: gerade eben" : "Last successful check: just now"));
    Check(UiText.AgeText(TimeSpan.FromDays(1)) == (german ? "vor einem Tag" : "1 day ago"));
    Check(UiText.AgeText(TimeSpan.FromDays(15)) == (german ? "vor 15 Tagen" : "15 days ago"));
  }

  internal static void Run(App app, double scale)
  {
    var directory = Directory.CreateTempSubdirectory("ytm-tray-");
    try
    {
      var path = Path.Combine(directory.FullName, "settings.json");
      app.LoadSettings(path);
      using var menu = app.CreateTrayMenu(autostartEnabled: false);
      using var font = new Font(menu.Font!.FontFamily, (float)(9 * scale));
      menu.Font = font;

      var actions = menu.Items.OfType<ToolStripMenuItem>().Where(i => i.Enabled && i.Available).ToArray();
      app.UpdateTrayStatus(Waiting);
      Check(menu.Items[0].Text == UiText.ConnectedWaiting && menu.Items[2].Text!.Contains(UiText.NoDiscordResponse));
      Check(!menu.Items[5].Enabled);
      app.UpdateTrayStatus(Waiting with
      {
        HasCurrentTrack = true, SelectedSource = "Edge 155 #2", LastTitle = "A&B " + new string('W', 250),
        LastIsPlaying = true, SongLink = "https://music.youtube.com/watch?v=abcdefghijk"
      });
      Check(menu.Items[1].Text!.Contains("A&&B") && menu.Items[1].Text!.EndsWith("…"));
      Check(menu.Items[5].Enabled && menu.GetPreferredSize(System.Drawing.Size.Empty).Width <= 1024);
      app.UpdateTrayStatus(Waiting with { DiscordClearPending = true });
      Check(!menu.Items[5].Enabled && menu.Items[2].Text!.Contains(UiText.ClearPending));
      app.UpdateTrayStatus(Waiting with { DiscordOk = true, LastDiscordWasClear = true });
      Check(menu.Items[2].Text!.Contains(UiText.ClearConfirmed));

      Check(actions.Select(item => item.Text).SequenceEqual(new[]
      {
        UiText.ShowInDiscord, UiText.OpenYtm, UiText.DisplayMenu, UiText.Settings, UiText.Diagnostics,
        UiText.SetupMenu, UiText.MaintenanceMenu, UiText.CheckForUpdates, UiText.Exit
      }));
      Check(actions.All(item => item.CanSelect));
      Check(actions[5].DropDownItems.OfType<ToolStripMenuItem>().Any(item => item.Text == UiText.CopyToken));
      Check(actions[6].DropDownItems.OfType<ToolStripMenuItem>().Any(item => item.Text == UiText.GenerateNewToken));

      var options = actions[2].DropDownItems.OfType<ToolStripMenuItem>().Where(i => i.Enabled).ToArray();
      Check(options.Length == 4 && options[1].Checked);
      foreach (var index in new[] { 3, 2, 1 })
      {
        options[index].PerformClick();
        options[0].PerformClick();
        var saved = SettingsStore.LoadOrCreateDefault(path);
        Check(saved.OnlyShowWhenPlaying == options[0].Checked && saved.AdBehavior == (AdBehavior)(index - 1));
        Check(options[index].Checked && options.Skip(1).Count(item => item.Checked) == 1);
      }
      actions[0].PerformClick();
      Check(!actions[0].Checked && !SettingsStore.LoadOrCreateDefault(path).ShowInDiscord);
      actions[0].PerformClick();
      Check(actions[0].Checked && SettingsStore.LoadOrCreateDefault(path).ShowInDiscord);
    }
    finally
    {
      directory.Delete(recursive: true);
    }
  }

  internal static void CheckTokenCopy(Window window, AppSettings settings)
  {
    if (window is not (SettingsWindow or OnboardingWindow)) return;
    string? copied = null;
    void SetClipboard(Action<string> writer)
    {
      if (window is SettingsWindow form) form.WriteClipboard = writer;
      else ((OnboardingWindow)window).WriteClipboard = writer;
    }

    var copy = (WpfButton)window.FindName("CopyTokenButton");
    settings.SecurityToken = Guid.NewGuid().ToString("N");
    SetClipboard(value => copied = value);
    copy.RaiseEvent(new RoutedEventArgs(WpfButton.ClickEvent));
    Check(copied == settings.SecurityToken);
    SetClipboard(_ => throw new ExternalException());
    copy.RaiseEvent(new RoutedEventArgs(WpfButton.ClickEvent));
    var message = ((System.Windows.Controls.TextBlock)window.FindName("StatusText")).Text;
    Check(message == (window is SettingsWindow ? UiText.SettingsTokenCopyFailed : UiText.OnboardingCopyFailed));
    Check(((System.Windows.Controls.TextBlock)window.FindName("SecurityTokenBox")).Text == "••••••••");
  }

  private static void Check(bool condition, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
  {
    if (!condition) throw new InvalidOperationException($"Tray or clipboard check failed on line {line}.");
  }
}
