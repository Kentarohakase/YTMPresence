using System.Text.Json;
using System.Text.Json.Nodes;
using YTMPresence.Core;

namespace YTMPresence.Core.Tests;

public class SettingsStoreTests : IDisposable
{
  private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
  private const UnixFileMode PrivateDirectory = PrivateFile | UnixFileMode.UserExecute;
  private readonly string _dir;
  private readonly string _path;

  public SettingsStoreTests()
  {
    _dir = Directory.CreateTempSubdirectory("ytmp-tests-").FullName;
    _path = Path.Combine(_dir, "settings.json");
  }

  public void Dispose()
  {
    try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
  }

  [Fact]
  public void LoadOrCreateDefault_CreatesFileWithToken()
  {
    var settings = SettingsStore.LoadOrCreateDefault(_path);

    Assert.True(File.Exists(_path));
    Assert.False(string.IsNullOrWhiteSpace(settings.SecurityToken));
    Assert.True(settings.ShowInDiscord);
    using var document = JsonDocument.Parse(File.ReadAllText(_path));
    Assert.False(document.RootElement.TryGetProperty("PlayerWindow", out _));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("null")]
  [InlineData("""{ "AlwaysOnTop": true, "Left": -800, "Top": 90, "Width": 550, "Height": 260 }""")]
  [InlineData("""{ "Width": "invalid" }""")]
  [InlineData("[1, 2]")]
  public void LoadOrCreateDefault_RemovesOnlyObsoletePlayerWindow(string? windowJson)
  {
    var profile = JsonNode.Parse("""
        {
          "DiscordClientId": "123456",
          "ListenHost": "localhost",
          "ListenPort": 28000,
          "WebSocketPath": "/music",
          "MinDiscordUpdateSeconds": 20,
          "IdleClearSeconds": 180,
          "PausedClearSeconds": 45,
          "OnlyShowWhenPlaying": true,
          "ShowAlbumArtInDiscord": false,
          "ShowTrackTitleInStatus": false,
          "AdBehavior": 1,
          "Assets": {
            "LargeImageKey": "custom",
            "LargeImageText": "Music",
            "PlaySmallImageKey": "playing",
            "PauseSmallImageKey": "paused"
          },
          "CheckForUpdatesOnStartup": false,
          "UpdateApiUrl": "https://api.github.com/repos/Kentarohakase/YTMPresence/releases/latest",
          "LastSuccessfulUpdateCheckUtc": "2026-11-16T08:30:00+00:00",
          "AllowLoopbackUpdateSource": false,
          "HasSeenOnboarding": true,
          "SecurityToken": "existing-test-token"
        }
        """)!.AsObject();
    if (windowJson is not null)
      profile["PlayerWindow"] = JsonNode.Parse(windowJson);

    File.WriteAllText(_path, profile.ToJsonString());
    profile.Remove("PlayerWindow");
    profile["ShowInDiscord"] = true;

    var upgraded = SettingsStore.LoadOrCreateDefault(_path);
    Assert.Equal("existing-test-token", upgraded.SecurityToken);
    Assert.True(JsonNode.DeepEquals(profile, JsonNode.Parse(File.ReadAllText(_path))));

    var reloaded = SettingsStore.LoadOrCreateDefault(_path);
    Assert.Equal("ws://localhost:28000/music", reloaded.GetWebSocketEndpoint());
    Assert.True(reloaded.HasSeenOnboarding);
    Assert.True(JsonNode.DeepEquals(profile, JsonSerializer.SerializeToNode(reloaded)));
    Assert.Empty(Directory.GetFiles(_dir, "settings.corrupt-*.json"));
  }

  [Fact]
  public void Update_HidingSurvivesAConnectionChangeAndRestart()
  {
    File.WriteAllText(_path, """{ "SecurityToken": "synthetic" }""");
    var settings = SettingsStore.LoadOrCreateDefault(_path);
    Assert.True(settings.ShowInDiscord);

    Assert.False(SettingsStore.Update(_path, settings, new SettingsChanges { ShowInDiscord = false }));
    Assert.True(SettingsStore.Update(_path, settings, new SettingsChanges { ListenPort = 28001 }));
    var reloaded = SettingsStore.LoadOrCreateDefault(_path);
    Assert.False(reloaded.ShowInDiscord);
    Assert.Equal(28001, reloaded.ListenPort);

    Assert.False(SettingsStore.Update(_path, reloaded, new SettingsChanges { ShowInDiscord = true }));
    Assert.True(SettingsStore.LoadOrCreateDefault(_path).ShowInDiscord);
  }

  [Theory]
  [InlineData(AdBehavior.ShowAdvertisement)]
  [InlineData(AdBehavior.Ignore)]
  [InlineData(AdBehavior.Clear)]
  public void Update_TrayActionsChangeJustOneOption(AdBehavior ads)
  {
    var settings = SettingsStore.LoadOrCreateDefault(_path);

    Assert.False(SettingsStore.Update(_path, settings, new SettingsChanges { AdBehavior = ads }));
    Assert.Equal(ads, settings.AdBehavior);
    Assert.False(settings.OnlyShowWhenPlaying);
    Assert.False(SettingsStore.Update(_path, settings, new SettingsChanges { OnlyShowWhenPlaying = true }));
    Assert.Equal(ads, settings.AdBehavior);
    Assert.True(settings.OnlyShowWhenPlaying);

    var reloaded = SettingsStore.LoadOrCreateDefault(_path);
    Assert.Equal(ads, reloaded.AdBehavior);
    Assert.True(reloaded.OnlyShowWhenPlaying);
    Assert.False(SettingsStore.Update(_path, reloaded, new SettingsChanges { AdBehavior = AdBehavior.Ignore }));
    Assert.True(SettingsStore.LoadOrCreateDefault(_path).OnlyShowWhenPlaying);
  }

  [Fact]
  public void Update_UntouchedFormFieldsKeepNewTrayValuesWithoutRestart()
  {
    var settings = SettingsStore.LoadOrCreateDefault(_path);
    var opened = SettingsChanges.Capture(settings);
    var rotated = SecurityTokenHelper.GenerateSecureToken();
    Assert.True(SettingsStore.Update(_path, settings, new SettingsChanges { SecurityToken = rotated }));
    var checkedAt = DateTimeOffset.UtcNow;
    Assert.False(SettingsStore.Update(_path, settings, new SettingsChanges
    {
      AdBehavior = AdBehavior.Clear,
      OnlyShowWhenPlaying = true,
      ShowInDiscord = false,
      LastSuccessfulUpdateCheckUtc = checkedAt,
      HasSeenOnboarding = true
    }));

    var submitted = new SettingsChanges
    {
      SecurityToken = opened.SecurityToken,
      AdBehavior = opened.AdBehavior,
      OnlyShowWhenPlaying = opened.OnlyShowWhenPlaying,
      ShowAlbumArtInDiscord = false
    };
    Assert.False(SettingsStore.Update(_path, settings, submitted, opened));

    foreach (var result in new[] { settings, SettingsStore.LoadOrCreateDefault(_path) })
    {
      Assert.True(result.SecurityToken == rotated);
      Assert.Equal(AdBehavior.Clear, result.AdBehavior);
      Assert.True(result.OnlyShowWhenPlaying);
      Assert.False(result.ShowInDiscord);
      Assert.False(result.ShowAlbumArtInDiscord);
      Assert.Equal(checkedAt, result.LastSuccessfulUpdateCheckUtc);
      Assert.True(result.HasSeenOnboarding);
    }
  }

  [Fact]
  public async Task Update_ConcurrentSavesKeepIndependentChanges()
  {
    var settings = SettingsStore.LoadOrCreateDefault(_path);
    var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    async Task SaveAsync(SettingsChanges changes)
    {
      await start.Task;
      SettingsStore.Update(_path, settings, changes);
    }

    var hide = SaveAsync(new SettingsChanges { ShowInDiscord = false });
    var changeAds = SaveAsync(new SettingsChanges { AdBehavior = AdBehavior.Clear });
    var onboarding = SaveAsync(new SettingsChanges { HasSeenOnboarding = true });
    start.SetResult();
    await Task.WhenAll(hide, changeAds, onboarding);

    foreach (var result in new[] { settings, SettingsStore.LoadOrCreateDefault(_path) })
    {
      Assert.False(result.ShowInDiscord);
      Assert.Equal(AdBehavior.Clear, result.AdBehavior);
      Assert.True(result.HasSeenOnboarding);
    }
  }

  [Fact]
  public void Update_RestartsOnlyForEffectiveConnectionChanges()
  {
    var settings = SettingsStore.LoadOrCreateDefault(_path);
    var opened = SettingsChanges.Capture(settings);
    Assert.True(SettingsStore.Update(_path, settings, new SettingsChanges { ListenPort = 28001 }));
    Assert.False(SettingsStore.Update(_path, settings, new SettingsChanges
    {
      ListenPort = 28001,
      WebSocketPath = "ws",
      PausedClearSeconds = 25
    }, opened));
    Assert.Equal(25, settings.PausedClearSeconds);
    Assert.Equal("/ws", settings.WebSocketPath);
    Assert.True(SettingsStore.Update(_path, settings, new SettingsChanges { ListenHost = "localhost" }));
    Assert.False(SettingsStore.Update(_path, settings, new SettingsChanges { ListenHost = "LOCALHOST" }));
    Assert.True(SettingsStore.Update(_path, settings, new SettingsChanges { WebSocketPath = "/music" }));
    Assert.True(SettingsStore.Update(_path, settings, new SettingsChanges { DiscordClientId = "123456" }));
  }

  [Fact]
  public void Update_FailedWriteLeavesOnlyThePrivacyChoiceActive()
  {
    var settings = SettingsStore.LoadOrCreateDefault(_path);
    var before = File.ReadAllText(_path);
    var original = SettingsChanges.Capture(settings);
    var blockedPath = Path.Combine(_path, "settings.json");
    var changes = new SettingsChanges
    {
      SecurityToken = SecurityTokenHelper.GenerateSecureToken(),
      OnlyShowWhenPlaying = true,
      AdBehavior = AdBehavior.Clear,
      ListenPort = 28001
    };

    Assert.ThrowsAny<IOException>(() => SettingsStore.Update(blockedPath, settings, changes, original));
    Assert.True(settings.SecurityToken == original.SecurityToken);
    Assert.Equal(original.ListenPort, settings.ListenPort);
    Assert.False(settings.OnlyShowWhenPlaying);
    Assert.Equal(AdBehavior.ShowAdvertisement, settings.AdBehavior);
    Assert.True(settings.ShowInDiscord);

    Assert.ThrowsAny<IOException>(() => SettingsStore.Update(blockedPath, settings, new SettingsChanges { ShowInDiscord = false }));
    Assert.False(settings.ShowInDiscord);
    Assert.ThrowsAny<IOException>(() => SettingsStore.Update(blockedPath, settings, new SettingsChanges { ShowInDiscord = true }));
    Assert.False(settings.ShowInDiscord);
    Assert.True(before == File.ReadAllText(_path));
    Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
  }

  [Fact]
  public void SaveThenLoad_RoundtripsValues()
  {
    var original = new AppSettings
    {
      DiscordClientId = "123456",
      ListenPort = 28000,
      WebSocketPath = "/socket",
      SecurityToken = "fixed-token"
    };

    SettingsStore.Save(_path, original);
    var loaded = SettingsStore.LoadOrCreateDefault(_path);

    Assert.Equal("123456", loaded.DiscordClientId);
    Assert.Equal(28000, loaded.ListenPort);
    Assert.Equal("/socket", loaded.WebSocketPath);
    Assert.Equal("fixed-token", loaded.SecurityToken);
  }

  [Fact]
  public void LoadOrCreateDefault_EnablesAlbumArtForSettingsWithoutTheOption()
  {
    // settings.json aus Versionen vor der Option kennt das Feld nicht.
    File.WriteAllText(_path, """{ "SecurityToken": "fixed-token", "OnlyShowWhenPlaying": true }""");

    var loaded = SettingsStore.LoadOrCreateDefault(_path);

    Assert.True(loaded.ShowAlbumArtInDiscord);
    Assert.True(loaded.ShowTrackTitleInStatus);
    Assert.True(loaded.OnlyShowWhenPlaying);
  }

  [Fact]
  public void SaveThenLoad_KeepsDisabledTrackTitleInStatus()
  {
    SettingsStore.Save(_path, new AppSettings { ShowTrackTitleInStatus = false });

    var loaded = SettingsStore.LoadOrCreateDefault(_path);

    Assert.False(loaded.ShowTrackTitleInStatus);
  }

  [Fact]
  public void SaveThenLoad_KeepsDisabledAlbumArt()
  {
    SettingsStore.Save(_path, new AppSettings { ShowAlbumArtInDiscord = false });

    var loaded = SettingsStore.LoadOrCreateDefault(_path);

    Assert.False(loaded.ShowAlbumArtInDiscord);
  }

  [Fact]
  public void Normalize_ClampsPortAndIntervals()
  {
    var settings = new AppSettings
    {
      ListenPort = 999_999,
      MinDiscordUpdateSeconds = 1,
      IdleClearSeconds = 1,
    };

    SettingsStore.Save(_path, settings);
    var loaded = SettingsStore.LoadOrCreateDefault(_path);

    Assert.Equal(65535, loaded.ListenPort);
    Assert.Equal(5, loaded.MinDiscordUpdateSeconds);
    Assert.Equal(10, loaded.IdleClearSeconds);
  }

  [Fact]
  public void Normalize_FixesEmptyHostAndPath()
  {
    var settings = new AppSettings
    {
      ListenHost = "   ",
      WebSocketPath = "ws"
    };

    SettingsStore.Save(_path, settings);
    var loaded = SettingsStore.LoadOrCreateDefault(_path);

    Assert.Equal("127.0.0.1", loaded.ListenHost);
    Assert.Equal("/ws", loaded.WebSocketPath);
  }

  [Fact]
  public void Normalize_GeneratesTokenWhenEmpty()
  {
    var settings = new AppSettings { SecurityToken = "" };

    SettingsStore.Save(_path, settings);

    Assert.False(string.IsNullOrWhiteSpace(settings.SecurityToken));
  }

  [Fact]
  public void LoadOrCreateDefault_CorruptedJsonIsPreservedAndRecovered()
  {
    const string corruptedJson = "{ this is not valid json";
    File.WriteAllText(_path, corruptedJson);

    var settings = SettingsStore.LoadOrCreateDefault(_path);

    Assert.False(string.IsNullOrWhiteSpace(settings.SecurityToken));

    using var document = JsonDocument.Parse(File.ReadAllText(_path));
    Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);

    var backups = Directory.GetFiles(_dir, "settings.corrupt-*.json");
    var backup = Assert.Single(backups);
    Assert.Equal(corruptedJson, File.ReadAllText(backup));
    if (!OperatingSystem.IsWindows())
      Assert.Equal(PrivateFile, File.GetUnixFileMode(backup));
  }

  [Fact]
  public void Save_CreatesMissingParentDirectoryAndLeavesNoTempFile()
  {
    var nestedPath = Path.Combine(_dir, "nested", "config", "settings.json");

    SettingsStore.Save(nestedPath, new AppSettings { SecurityToken = "fixed-token" });

    Assert.True(File.Exists(nestedPath));
    Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(nestedPath)!, "*.tmp"));
    using var document = JsonDocument.Parse(File.ReadAllText(nestedPath));
    Assert.Equal(
        "fixed-token",
        document.RootElement
            .GetProperty("SecurityToken")
            .GetString());
  }

  [Fact]
  public void Save_ReplacesExistingFileWithValidJson()
  {
    SettingsStore.Save(_path, new AppSettings { SecurityToken = "first-token" });
    SettingsStore.Save(_path, new AppSettings { SecurityToken = "second-token" });

    using var document = JsonDocument.Parse(File.ReadAllText(_path));
    Assert.Equal("second-token", document.RootElement.GetProperty("SecurityToken").GetString());
    Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
  }

  [Fact]
  public void SaveAndLoad_EnforceOwnerOnlyUnixModes()
  {
    if (OperatingSystem.IsWindows())
      return;

    var directory = Path.Combine(_dir, "YTMPresence");
    var path = SettingsStore.GetSettingsPath(directory);

    SettingsStore.Save(path, new AppSettings { SecurityToken = "first-token" });

    Assert.Equal(PrivateDirectory, File.GetUnixFileMode(directory));
    Assert.Equal(PrivateFile, File.GetUnixFileMode(path));

    File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite |
        UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
        UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite |
        UnixFileMode.OtherExecute);
    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite |
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite);

    var loaded = SettingsStore.LoadOrCreateDefault(SettingsStore.GetSettingsPath(directory));

    Assert.Equal("first-token", loaded.SecurityToken);
    Assert.Equal(PrivateDirectory, File.GetUnixFileMode(directory));
    Assert.Equal(PrivateFile, File.GetUnixFileMode(path));

    SettingsStore.Save(path, new AppSettings { SecurityToken = "second-token" });
    Assert.Equal(PrivateFile, File.GetUnixFileMode(path));
  }

  [Fact]
  public void Save_LeavesSharedCustomDirectoryPermissionsAlone()
  {
    if (OperatingSystem.IsWindows())
      return;

    var mode = PrivateDirectory | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
    File.SetUnixFileMode(_dir, mode);

    Assert.Throws<UnauthorizedAccessException>(() => SettingsStore.Save(_path, new AppSettings()));
    Assert.Equal(mode, File.GetUnixFileMode(_dir));
    Assert.False(File.Exists(_path));
  }

  [Fact]
  public void LoadOrCreateDefault_RejectsUnixSymbolicLinkFile()
  {
    if (OperatingSystem.IsWindows())
      return;

    var target = Path.Combine(_dir, "target.json");
    var link = Path.Combine(_dir, "settings-link.json");
    File.WriteAllText(target, """{ "SecurityToken": "do-not-read" }""");
    File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite |
        UnixFileMode.GroupRead | UnixFileMode.OtherRead);
    var targetMode = File.GetUnixFileMode(target);
    File.CreateSymbolicLink(link, target);

    Assert.Throws<IOException>(() => SettingsStore.LoadOrCreateDefault(link));
    Assert.Equal("""{ "SecurityToken": "do-not-read" }""", File.ReadAllText(target));
    Assert.Equal(targetMode, File.GetUnixFileMode(target));
  }

  [Fact]
  public void Save_RejectsUnixSymbolicLinkDirectory()
  {
    if (OperatingSystem.IsWindows())
      return;

    var target = Path.Combine(_dir, "target");
    var link = Path.Combine(_dir, "settings-link");
    Directory.CreateDirectory(target);
    Directory.CreateSymbolicLink(link, target);

    Assert.Throws<IOException>(() => SettingsStore.Save(
        Path.Combine(link, "settings.json"),
        new AppSettings { SecurityToken = "do-not-write" }));
    Assert.False(File.Exists(Path.Combine(target, "settings.json")));
  }
}
