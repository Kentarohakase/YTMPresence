using System.IO.Compression;
using YTMPresence.Core;

namespace YTMPresence.Core.Tests;

public class DiagnosticReportTests
{
  private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(1);
  private static readonly CompanionStatus Connected = new(
      IsRunning: true, ConnectedClients: 1, LastMessageUtc: null,
      LastTitle: null, LastArtist: null, LastAlbum: null, LastAlbumArtUrl: null, LastTrackUrl: null,
      LastIsPlaying: null, LastPositionSeconds: null, LastDurationSeconds: null,
      UnauthorizedMessages: 0, LastUnauthorizedUtc: null,
      DiscordOk: false, LastDiscordError: null, LastDiscordOkUtc: null);

  [Fact]
  public void CopiedTextAndEveryArchiveEntry_ContainOnlySupportData()
  {
    var settings = new AppSettings
    {
      SecurityToken = "private-token",
      DiscordClientId = "private-client",
      ListenHost = "private-machine",
      WebSocketPath = "/private-endpoint",
      UpdateApiUrl = "https://private-update.invalid",
      Assets = new() { LargeImageText = @"C:\Users\private-user\private-folder" },
      ShowInDiscord = false,
      LastSuccessfulUpdateCheckUtc = Now.AddMinutes(-8)
    };
    var status = Connected with
    {
      LastMessageUtc = Now.AddSeconds(-4),
      HasCurrentTrack = true,
      SelectedSource = "Edge 155 #3 private-source",
      SelectedExtensionVersion = "1.6.5",
      LastTitle = "private-title",
      LastArtist = "private-artist",
      LastAlbum = "private-album",
      LastAlbumArtUrl = "https://private-image.invalid",
      LastTrackUrl = "https://music.youtube.com/watch?v=private-id1&list=private-playlist",
      SongLink = "https://music.youtube.com/watch?v=private-id1",
      LastDiscordError = "private-error\n" + settings.SecurityToken,
      LastDiscordOutcome = DiscordCommandOutcome.Rejected,
      DiscordClearPending = true,
      UnauthorizedMessages = 2,
      LastUnauthorizedUtc = Now.AddSeconds(-23)
    };

    var directory = Directory.CreateTempSubdirectory("private-diagnostics-");
    try
    {
      File.WriteAllText(Path.Combine(directory.FullName, "app.private-log.log"), "private-log-content");
      var report = DiagnosticReport.Capture(status, settings, Now);
      var path = report.SaveZip(directory.FullName);

      Assert.Matches(@"^YTMPresence-diagnostics-\d{8}-\d{6}-\d{3}\.zip$", Path.GetFileName(path));
      AssertSafe(report.Text);
      using var archive = ZipFile.OpenRead(path);
      var entry = Assert.Single(archive.Entries);
      Assert.Equal("diagnostics.txt", entry.FullName);
      using var reader = new StreamReader(entry.Open());
      var contents = reader.ReadToEnd();
      AssertSafe(contents);
      Assert.Equal(report.Text, contents);
    }
    finally
    {
      directory.Delete(recursive: true);
    }

    static void AssertSafe(string text)
    {
      Assert.False(text.Contains("private-", StringComparison.OrdinalIgnoreCase), "Report includes private data.");
      Assert.DoesNotContain("https://", text);
      Assert.DoesNotContain("SecurityToken", text);
      Assert.DoesNotContain(" #3", text);
      Assert.Contains($"Version: {typeof(DiagnosticReport).Assembly.GetName().Version!.ToString(3)}", text);
      Assert.Contains("Show in Discord: False", text);
      Assert.Contains("Last successful update check: 480s ago", text);
      Assert.Contains("Authenticated connections: 1", text);
      Assert.Contains("Selected browser: Edge", text);
      Assert.Contains("Extension version: 1.6.5", text);
      Assert.Contains("Current track data: True", text);
      Assert.Contains("Last track update: 4s ago", text);
      Assert.Contains("Last Discord result: rejected", text);
      Assert.Contains("Clear pending: True", text);
      Assert.Contains("Authentication failures: 2", text);
      Assert.Contains("Last authentication failure: 23s ago", text);
    }
  }

  [Fact]
  public void UntrustedLabelsAndVersion_DoNotAddFields()
  {
    var status = Connected with
    {
      SelectedSource = "private-browser 100",
      SelectedExtensionVersion = "1.7.0\nprivate-field: hello"
    };

    var text = DiagnosticReport.Capture(status, new(), Now).Text;
    Assert.DoesNotContain("private-", text);
    Assert.Contains("Selected browser: unknown", text);
    Assert.Contains("Extension version: not reported", text);
  }

  [Fact]
  public void ConnectionAloneDoesNotImplyPlaybackOrDiscordReply()
  {
    var text = DiagnosticReport.Capture(Connected, new(), Now).Text;

    Assert.Contains("Authenticated connections: 1", text);
    Assert.Contains("Current track data: False", text);
    Assert.Contains("Last track update: never", text);
    Assert.Contains("Last Discord result: no response yet", text);
    Assert.Contains("Last successful Discord command: never", text);
  }

  [Theory]
  [InlineData(true, "clear accepted")]
  [InlineData(false, "activity accepted")]
  public void AcceptedCommandsDistinguishSettingAndClearing(bool cleared, string expected)
  {
    var status = Connected with
    {
      LastDiscordOutcome = DiscordCommandOutcome.Accepted,
      DiscordOk = true,
      LastDiscordWasClear = cleared,
      LastDiscordOkUtc = Now.AddSeconds(-7)
    };

    var text = DiagnosticReport.Capture(status, new(), Now).Text;
    Assert.Contains($"Last Discord result: {expected}", text);
    Assert.Contains("Last successful Discord command: 7s ago", text);
  }
}
