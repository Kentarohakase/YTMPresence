using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using YTMPresence.Core;
using FakeDiscordClient = YTMPresence.Core.Tests.PresenceServiceTests.FakeDiscordClient;

namespace YTMPresence.Core.Tests;

public class CompanionServerTests
{
  private const string Token = "test-token-123";
  private const string WatchUrl = "https://music.youtube.com/watch?v=AbC09_efg-h";

  private static int GetFreePort()
  {
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    return port;
  }

  private static AppSettings ServerSettings(int port) => new()
  {
    ListenHost = "127.0.0.1",
    ListenPort = port,
    WebSocketPath = "/ws",
    SecurityToken = Token
  };

  private static CompanionServer CreateServer(int port)
    => new(ServerSettings(port), new FakeDiscordClient(), TimeProvider.System);

  private static async Task<ClientWebSocket> ConnectAsync(int port, CancellationToken ct, string? origin = null)
  {
    var client = new ClientWebSocket();
    if (origin is not null)
      client.Options.SetRequestHeader("Origin", origin);

    await client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), ct);
    return client;
  }

  private static async Task SendAsync(ClientWebSocket socket, string text, CancellationToken ct)
  {
    var bytes = Encoding.UTF8.GetBytes(text);
    await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
  }

  private static async Task SendFragmentedAsync(
    ClientWebSocket socket,
    byte[] payload,
    int firstFragmentLength,
    CancellationToken ct)
  {
    await socket.SendAsync(
      payload.AsMemory(0, firstFragmentLength),
      WebSocketMessageType.Text,
      endOfMessage: false,
      ct);
    await socket.SendAsync(
      payload.AsMemory(firstFragmentLength),
      WebSocketMessageType.Text,
      endOfMessage: true,
      ct);
  }

  private static async Task<string> ReceiveAsync(ClientWebSocket socket, CancellationToken ct)
  {
    var buffer = new byte[64 * 1024];
    var result = await socket.ReceiveAsync(buffer, ct);
    return Encoding.UTF8.GetString(buffer, 0, result.Count);
  }

  private static async Task PollUntilAsync(Func<bool> condition, TimeSpan timeout)
  {
    var deadline = DateTime.UtcNow + timeout;
    while (DateTime.UtcNow < deadline)
    {
      if (condition()) return;
      await Task.Delay(25);
    }
  }

  private static async Task KeepAliveAsync(ClientWebSocket client, CancellationToken ct)
  {
    await SendAsync(client, JsonSerializer.Serialize(new { type = "YTM_TEST", token = Token }), ct);
    using var response = JsonDocument.Parse(await ReceiveAsync(client, ct));
    Assert.True(response.RootElement.GetProperty("ok").GetBoolean());
  }

  private static string StateJson(string token) => JsonSerializer.Serialize(Song() with { Token = token });

  private static YtmState Song() => new(
    Source: "ytmusic",
    Title: "Test Song",
    Artist: "Test Artist",
    Album: null,
    AlbumArtUrl: null,
    IsPlaying: true,
    PositionSeconds: null,
    DurationSeconds: null,
    Url: "https://music.youtube.com/watch?v=abc123",
    ShareUrl: null,
    IsAd: false,
    TimestampUnixMs: 0,
    Token: Token);

  [Theory]
  // Kein Origin: lokale Nicht-Browser-Clients.
  [InlineData(null)]
  [InlineData("")]
  // Extension-Kontexte: Service Worker, Optionen, Popup.
  [InlineData("chrome-extension://abcdefghijklmnopabcdefghijklmnop")]
  [InlineData("moz-extension://0f9e8d7c-6b5a-4321-8765-0123456789ab")]
  [InlineData("safari-web-extension://ABCDEF01-2345-6789-ABCD-EF0123456789")]
  [InlineData("CHROME-EXTENSION://abcdefghijklmnopabcdefghijklmnop")]
  public void AllowedOrigins_AreAccepted(string? origin)
  {
    Assert.True(CompanionServer.IsAllowedOrigin(origin));
  }

  [Theory]
  // WebSockets unterliegen nicht der Same-Origin-Policy: Ohne diese Pruefung
  // koennte jede besuchte Seite den lokalen Companion ansprechen.
  [InlineData("https://evil.example")]
  [InlineData("http://localhost:3000")]
  [InlineData("https://music.youtube.com")]
  [InlineData("http://127.0.0.1:17373")]
  // Opaker Origin aus sandboxed iframe oder file:/data:-Kontext.
  [InlineData("null")]
  [InlineData("not a uri")]
  public void WebOrigins_AreRejected(string origin)
  {
    Assert.False(CompanionServer.IsAllowedOrigin(origin));
  }

  [Fact]
  public async Task Handshake_WithWebOrigin_IsRefused()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    await Assert.ThrowsAnyAsync<WebSocketException>(
      () => ConnectAsync(port, cts.Token, origin: "https://evil.example"));

    Assert.Equal(0, server.GetStatusSnapshot().ConnectedClients);
  }

  [Fact]
  public async Task Handshake_WithExtensionOrigin_IsAccepted()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = await ConnectAsync(
      port, cts.Token, origin: "chrome-extension://abcdefghijklmnopabcdefghijklmnop");
    await SendAsync(client, StateJson(Token), cts.Token);

    await PollUntilAsync(() => server.GetStatusSnapshot().ConnectedClients == 1, TimeSpan.FromSeconds(5));
    Assert.Equal(1, server.GetStatusSnapshot().ConnectedClients);
  }

  [Fact]
  public async Task TestMessage_WithValidToken_ReturnsOk()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = await ConnectAsync(port, cts.Token);
    await SendAsync(client, JsonSerializer.Serialize(new { type = "YTM_TEST", token = Token, ts = 0 }), cts.Token);
    var response = await ReceiveAsync(client, cts.Token);

    using var doc = JsonDocument.Parse(response);
    Assert.Equal("YTM_TEST_RESULT", doc.RootElement.GetProperty("type").GetString());
    Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
    var version = System.Reflection.CustomAttributeExtensions
      .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(CompanionServer).Assembly)
      ?.InformationalVersion;
    Assert.False(string.IsNullOrWhiteSpace(version));
    Assert.Equal(version, doc.RootElement.GetProperty("companionVersion").GetString());
    var connected = server.GetStatusSnapshot();
    Assert.Equal(1, connected.ConnectedClients);
    Assert.Null(connected.LastMessageUtc);
    Assert.False(connected.HasCurrentTrack);
    Assert.Null(connected.SelectedSource);
    Assert.False(connected.DiscordOk);
    Assert.Null(connected.LastDiscordOutcome);
    Assert.Null(connected.LastDiscordOkUtc);

    await KeepAliveAsync(client, cts.Token);
    await SendAsync(client, StateJson(Token), cts.Token);
    await KeepAliveAsync(client, cts.Token);
    var playing = server.GetStatusSnapshot();
    Assert.Equal(1, playing.ConnectedClients);
    Assert.True(playing.HasCurrentTrack);
    Assert.True(playing.DiscordOk);
    Assert.False(playing.LastDiscordWasClear);

    client.Abort();
    await PollUntilAsync(() => server.GetStatusSnapshot().ConnectedClients == 0, TimeSpan.FromSeconds(5));
    var closed = server.GetStatusSnapshot();
    Assert.Equal(0, closed.ConnectedClients);
    Assert.False(closed.HasCurrentTrack);
    Assert.Null(closed.SelectedSource);
    Assert.Null(closed.LastTitle);
    Assert.Null(closed.LastIsPlaying);
    Assert.Equal(playing.LastMessageUtc, closed.LastMessageUtc);
  }

  [Fact]
  public async Task TestKeepalive_DoesNotReplacePausedPlaybackOrRefreshItsTimestamp()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();
    using var client = await ConnectAsync(port, cts.Token);
    await SendAsync(client, StateJson(Token).Replace("\"isPlaying\":true", "\"isPlaying\":false", StringComparison.Ordinal), cts.Token);
    await PollUntilAsync(() => server.GetStatusSnapshot().LastMessageUtc is not null, TimeSpan.FromSeconds(5));
    var before = server.GetStatusSnapshot();
    Assert.NotNull(before.LastMessageUtc);
    Assert.False(before.LastIsPlaying);

    await SendAsync(client, JsonSerializer.Serialize(new { type = "YTM_TEST", token = Token, ts = 0 }), cts.Token);
    using var response = JsonDocument.Parse(await ReceiveAsync(client, cts.Token));
    Assert.True(response.RootElement.GetProperty("ok").GetBoolean());
    var after = server.GetStatusSnapshot();
    Assert.Equal(before.LastMessageUtc, after.LastMessageUtc);
    Assert.Equal(before.LastTitle, after.LastTitle);
    Assert.Equal(before.LastIsPlaying, after.LastIsPlaying);
  }

  [Fact]
  public async Task TestMessage_WithWrongToken_ReturnsNotOk()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = await ConnectAsync(port, cts.Token);
    await SendAsync(client, JsonSerializer.Serialize(new { type = "YTM_TEST", token = "wrong", ts = 0 }), cts.Token);
    var response = await ReceiveAsync(client, cts.Token);

    using var doc = JsonDocument.Parse(response);
    Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    Assert.True(server.GetStatusSnapshot().UnauthorizedMessages >= 1);
    Assert.Equal(0, server.GetStatusSnapshot().ConnectedClients);
  }

  [Fact]
  public async Task State_WithValidToken_CountsClientAndStoresTrack()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = await ConnectAsync(port, cts.Token);
    await SendAsync(client, StateJson(Token), cts.Token);

    await PollUntilAsync(() => server.GetStatusSnapshot().ConnectedClients >= 1, TimeSpan.FromSeconds(5));

    var snapshot = server.GetStatusSnapshot();
    Assert.Equal(1, snapshot.ConnectedClients);
    Assert.Equal("Test Song", snapshot.LastTitle);
  }

  [Fact]
  public async Task State_WithWrongToken_IsRejected()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = await ConnectAsync(port, cts.Token);
    await SendAsync(client, StateJson("wrong"), cts.Token);

    await PollUntilAsync(() => server.GetStatusSnapshot().UnauthorizedMessages >= 1, TimeSpan.FromSeconds(5));

    var snapshot = server.GetStatusSnapshot();
    Assert.True(snapshot.UnauthorizedMessages >= 1);
    Assert.Equal(0, snapshot.ConnectedClients);
  }

  [Fact]
  public async Task FragmentedUtf8State_SplitInsideMultibyteCharacter_IsDecodedCorrectly()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = await ConnectAsync(port, cts.Token);
    var json = StateJson(Token).Replace("Test Song", "Täst Song", StringComparison.Ordinal);
    var payload = Encoding.UTF8.GetBytes(json);
    var multibyteStart = Array.IndexOf(payload, (byte)0xC3);
    Assert.True(multibyteStart >= 0);

    await SendFragmentedAsync(client, payload, multibyteStart + 1, cts.Token);
    await PollUntilAsync(
      () => server.GetStatusSnapshot().LastTitle == "Täst Song",
      TimeSpan.FromSeconds(5));

    Assert.Equal("Täst Song", server.GetStatusSnapshot().LastTitle);
  }

  [Fact]
  public async Task OversizedMessage_IsRejectedWithoutUpdatingStatus()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = await ConnectAsync(port, cts.Token);
    var oversized = JsonSerializer.Serialize(new
    {
      source = "ytmusic",
      title = new string('x', 300 * 1024),
      artist = "Artist",
      isPlaying = true,
      url = "https://music.youtube.com/",
      isAd = false,
      ts = 0,
      token = Token
    });

    try
    {
      await SendAsync(client, oversized, cts.Token);
    }
    catch (WebSocketException)
    {
      // Der Server darf die Verbindung bereits während des Sends schließen.
    }

    await Task.Delay(100, cts.Token);
    Assert.Null(server.GetStatusSnapshot().LastMessageUtc);
  }

  [Fact]
  public async Task BinaryMessage_IsRejectedWithoutAuthentication()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = await ConnectAsync(port, cts.Token);
    var payload = Encoding.UTF8.GetBytes(StateJson(Token));
    await client.SendAsync(payload, WebSocketMessageType.Binary, endOfMessage: true, cts.Token);

    await Task.Delay(100, cts.Token);
    var snapshot = server.GetStatusSnapshot();
    Assert.Equal(0, snapshot.ConnectedClients);
    Assert.Null(snapshot.LastMessageUtc);
  }

  [Fact]
  public async Task AuthenticatedState_ClampsMetadataAndRejectsUnsafeUrls()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = await ConnectAsync(port, cts.Token);
    var state = new YtmState(
      Source: "ytmusic",
      Title: new string('T', 400),
      Artist: "Artist",
      Album: null,
      AlbumArtUrl: "file://attacker.invalid/share/cover.png",
      IsPlaying: true,
      PositionSeconds: 500,
      DurationSeconds: 120,
      Url: "javascript:alert(1)",
      ShareUrl: "file://attacker.invalid/share/track",
      IsAd: false,
      TimestampUnixMs: 0,
      Token: Token);

    await SendAsync(client, JsonSerializer.Serialize(state), cts.Token);
    await PollUntilAsync(
      () => server.GetStatusSnapshot().LastMessageUtc is not null,
      TimeSpan.FromSeconds(5));

    var snapshot = server.GetStatusSnapshot();
    Assert.Equal(256, snapshot.LastTitle?.Length);
    Assert.Null(snapshot.LastAlbumArtUrl);
    Assert.Equal("https://music.youtube.com/", snapshot.LastTrackUrl);
    Assert.Equal(120, snapshot.LastPositionSeconds);
  }

  [Theory]
  [InlineData("https://attacker.example/cover.png", null)]
  [InlineData("https://192.168.1.1/cover.png", null)]
  [InlineData("https://doc-0s-docs.googleusercontent.com/file", null)]
  [InlineData("https://lh3.googleusercontent.com/abc=w544-h544", "https://lh3.googleusercontent.com/abc=w544-h544")]
  [InlineData("https://i.ytimg.com/vi/abcdefghijk/hqdefault.jpg", "https://i.ytimg.com/vi/abcdefghijk/hqdefault.jpg")]
  public async Task AuthenticatedState_KeepsOnlyYouTubeImageHostsInStatus(string albumArtUrl, string? expected)
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = await ConnectAsync(port, cts.Token);
    var state = JsonSerializer.Deserialize<YtmState>(StateJson(Token))! with { AlbumArtUrl = albumArtUrl };

    await SendAsync(client, JsonSerializer.Serialize(state), cts.Token);
    await PollUntilAsync(
      () => server.GetStatusSnapshot().LastMessageUtc is not null,
      TimeSpan.FromSeconds(5));

    var snapshot = server.GetStatusSnapshot();
    Assert.NotNull(snapshot.LastMessageUtc);
    Assert.Equal(expected, snapshot.LastAlbumArtUrl);
  }

  [Theory]
  [InlineData(WatchUrl, null)]
  [InlineData(WatchUrl + "&list=PLabc&t=12&si=tracking#lyrics", WatchUrl)]
  [InlineData("https://music.youtube.com/watch?list=x&v=AbC09_efg-h", WatchUrl + "&t=25")]
  public void SongLink_KeepsOnlyTheVideoId(string url, string? shareUrl)
  {
    var state = Song() with { Url = url, ShareUrl = shareUrl };
    Assert.Equal(WatchUrl, CompanionServer.GetSongLink(state));
  }

  [Theory]
  [InlineData("https://music.youtube.com/", WatchUrl)]
  [InlineData("https://music.youtube.com/search?v=AbC09_efg-h", WatchUrl)]
  [InlineData(WatchUrl, "https://music.youtube.com/search?q=Song")]
  [InlineData(WatchUrl, "https://music.youtube.com/watch?v=abcdefghijk")]
  [InlineData(WatchUrl, "https://music.youtube.com/watch?v=bad")]
  [InlineData(WatchUrl, "https://example.com/watch?v=AbC09_efg-h")]
  [InlineData(WatchUrl + "&v=AbC09_efg-h", null)]
  [InlineData(WatchUrl + "&%76=abcdefghijk", WatchUrl)]
  [InlineData(WatchUrl + "&V=abcdefghijk", null)]
  [InlineData("https://music.youtube.com/watch?list=x", null)]
  [InlineData("https://music.youtube.com/watch?v=abc", null)]
  [InlineData("https://music.youtube.com/watch?v=AbC09_efg.h", null)]
  [InlineData("https://music.youtube.com/watch?v=AbC09_efg%2Fh", null)]
  [InlineData("https://music.youtube.com/watch?V=AbC09_efg-h", null)]
  [InlineData("https://music.youtube.com@evil.example/watch?v=AbC09_efg-h", null)]
  [InlineData("http://music.youtube.com/watch?v=AbC09_efg-h", null)]
  public void SongLink_RejectsMissingInvalidAndAmbiguousIds(string url, string? shareUrl)
  {
    Assert.Null(CompanionServer.GetSongLink(Song() with { Url = url, ShareUrl = shareUrl }));
  }

  [Fact]
  public async Task SongLink_RechecksCurrentTrackAndSourceBeforeCopying()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    var clock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
    await using var server = new CompanionServer(ServerSettings(port), new FakeDiscordClient(), clock);
    await server.StartAsync();
    using var first = await ConnectAsync(port, cts.Token);
    var song = Song() with { Url = WatchUrl + "&list=x", ShareUrl = WatchUrl };
    await SendAsync(first, JsonSerializer.Serialize(song), cts.Token);
    await KeepAliveAsync(first, cts.Token);
    var displayed = server.GetStatusSnapshot();
    Assert.Equal(WatchUrl, server.GetCurrentSongLink(displayed));

    using var second = await ConnectAsync(port, cts.Token);
    clock.Advance(TimeSpan.FromSeconds(1));
    var secondReportedAt = clock.GetUtcNow();
    await SendAsync(second, JsonSerializer.Serialize(song), cts.Token);
    await KeepAliveAsync(second, cts.Token);
    clock.Advance(TimeSpan.FromSeconds(3));
    first.Abort();
    await PollUntilAsync(() => server.GetStatusSnapshot().ConnectedClients == 1, TimeSpan.FromSeconds(5));
    Assert.Null(server.GetCurrentSongLink(displayed));
    displayed = server.GetStatusSnapshot();
    Assert.Equal(secondReportedAt, displayed.LastMessageUtc);
    Assert.Equal(WatchUrl, server.GetCurrentSongLink(displayed));

    await SendAsync(second, JsonSerializer.Serialize(song with { Title = "Different title" }), cts.Token);
    await KeepAliveAsync(second, cts.Token);
    Assert.Null(server.GetCurrentSongLink(displayed));

    await SendAsync(second, JsonSerializer.Serialize(song with { IsAd = true }), cts.Token);
    await KeepAliveAsync(second, cts.Token);
    Assert.True(server.GetStatusSnapshot().IsAd);
    Assert.Null(server.GetStatusSnapshot().SongLink);
    Assert.Null(server.GetCurrentSongLink(displayed));

    await SendAsync(second, JsonSerializer.Serialize(song with { Url = "https://music.youtube.com/" }), cts.Token);
    await KeepAliveAsync(second, cts.Token);
    Assert.Null(server.GetStatusSnapshot().SongLink);
  }

  [Theory]
  [InlineData(true, 16)]
  [InlineData(false, 60)]
  public async Task Keepalive_DoesNotKeepAnExpiredSongAvailable(bool playing, int elapsed)
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    var settings = ServerSettings(port);
    settings.PausedClearSeconds = 60;
    var clock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
    await using var server = new CompanionServer(settings, new FakeDiscordClient(), clock);
    await server.StartAsync();
    using var client = await ConnectAsync(port, cts.Token);
    await SendAsync(client, JsonSerializer.Serialize(Song() with { Url = WatchUrl, IsPlaying = playing }), cts.Token);
    await KeepAliveAsync(client, cts.Token);
    var displayed = server.GetStatusSnapshot();
    Assert.Equal(WatchUrl, displayed.SongLink);

    clock.Advance(TimeSpan.FromSeconds(elapsed));
    await KeepAliveAsync(client, cts.Token);
    var expired = server.GetStatusSnapshot();
    Assert.Equal(1, expired.ConnectedClients);
    Assert.Equal(DateTimeOffset.UnixEpoch, expired.LastMessageUtc);
    Assert.False(expired.HasCurrentTrack);
    Assert.Null(expired.LastTitle);
    Assert.Null(expired.SongLink);
    Assert.Null(server.GetCurrentSongLink(displayed));
    Assert.False(await server.SendPlayerCommandAsync("next", cts.Token));

    await SendAsync(client, PlaybackJson("Resumed", true), cts.Token);
    await KeepAliveAsync(client, cts.Token);
    Assert.True(await server.SendPlayerCommandAsync("next", cts.Token));
    Assert.Contains("\"command\":\"next\"", await ReceiveAsync(client, cts.Token));
  }

  [Fact]
  public async Task HiddenPlayback_StaysLocalAcrossServerRestarts()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var settings = ServerSettings(GetFreePort());
    var discord = new FakeDiscordClient();
    await using (var server = new CompanionServer(settings, discord, TimeProvider.System))
    {
      await server.StartAsync();
      using var client = await ConnectAsync(settings.ListenPort, cts.Token);
      await SendAsync(client, StateJson(Token), cts.Token);
      await KeepAliveAsync(client, cts.Token);
      Assert.Equal(1, discord.SetCount);

      settings.ShowInDiscord = false;
      await server.SetShowInDiscordAsync(false);
      var cleared = server.GetStatusSnapshot();
      Assert.True(cleared.LastDiscordWasClear);
      Assert.True(cleared.DiscordOk);
      Assert.False(cleared.DiscordClearPending);
      Assert.True(cleared.HasCurrentTrack);
      Assert.Equal(1, cleared.ConnectedClients);
      client.Abort();
      await server.StopAsync(cts.Token);
      await server.StartAsync();
      using var reconnected = await ConnectAsync(settings.ListenPort, cts.Token);
      await SendAsync(reconnected, PlaybackJson("Restarted", true), cts.Token);
      await KeepAliveAsync(reconnected, cts.Token);
      Assert.Equal("Restarted", server.GetStatusSnapshot().LastTitle);
      Assert.Equal(1, discord.SetCount);
    }

    settings.ListenPort = GetFreePort();
    await using var replacement = new CompanionServer(settings, discord, TimeProvider.System);
    await replacement.StartAsync();
    using var next = await ConnectAsync(settings.ListenPort, cts.Token);
    await SendAsync(next, PlaybackJson("New connection", true), cts.Token);
    await KeepAliveAsync(next, cts.Token);
    Assert.Equal("New connection", replacement.GetStatusSnapshot().LastTitle);
    Assert.Equal(1, discord.SetCount);
    await replacement.SetShowInDiscordAsync(true);
    Assert.Equal(2, discord.SetCount);
    Assert.Equal("New connection", discord.LastActivity?.Details);
  }

  [Fact]
  public async Task ConcurrentStartAndRestart_AreIdempotent()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = new CompanionServer(ServerSettings(port));

    await Task.WhenAll(server.StartAsync(), server.StartAsync());
    Assert.True(server.IsRunning);

    await server.StopAsync(cts.Token);
    Assert.False(server.IsRunning);

    await server.StartAsync();
    Assert.True(server.IsRunning);
  }

  [Fact]
  public async Task Start_WhenPortIsOccupied_FailsAndLeavesServerStopped()
  {
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();

    try
    {
      var port = ((IPEndPoint)listener.LocalEndpoint).Port;
      await using var server = CreateServer(port);

      var ex = await Assert.ThrowsAnyAsync<Exception>(() => server.StartAsync());
      Assert.False(server.IsRunning);

      // Daran erkennt die App den belegten Port und erklärt ihn, statt nur
      // "Server gestoppt" anzuzeigen.
      Assert.True(CompanionServer.IsAddressInUse(ex));
    }
    finally
    {
      listener.Stop();
    }
  }

  [Theory]
  [InlineData("1.5.1", "1.5.1")]
  [InlineData("1.6.0.2", "1.6.0.2")]
  [InlineData("", null)]
  [InlineData(null, null)]
  [InlineData("1.5.1-beta", null)]
  [InlineData("<script>", null)]
  [InlineData("123456789012345678901234567890123", null)]
  public void ExtensionVersion_AcceptsOnlyAVersionNumber(string? value, string? expected)
  {
    Assert.Equal(expected, CompanionServer.NormalizeExtensionVersion(value));
  }

  [Fact]
  public async Task ReportedExtensionVersion_IsShownForTheSelectedSource()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = await ConnectAsync(port, cts.Token);
    await SendAsync(client, JsonSerializer.Serialize(new { type = "YTM_TEST", token = Token, extensionVersion = "1.6.0" }), cts.Token);
    await ReceiveAsync(client, cts.Token);
    await SendAsync(client, PlaybackJson("Song A", isPlaying: true), cts.Token);

    await PollUntilAsync(() => server.GetStatusSnapshot().SelectedExtensionVersion is not null, TimeSpan.FromSeconds(5));
    Assert.Equal("1.6.0", server.GetStatusSnapshot().SelectedExtensionVersion);
  }

  [Fact]
  public async Task ExtensionVersion_FromAWrongToken_IsIgnored()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = await ConnectAsync(port, cts.Token);
    await SendAsync(client, JsonSerializer.Serialize(new { type = "YTM_TEST", token = "wrong", extensionVersion = "9.9.9" }), cts.Token);
    await ReceiveAsync(client, cts.Token);
    await SendAsync(client, PlaybackJson("Song A", isPlaying: true), cts.Token);

    await PollUntilAsync(() => server.GetStatusSnapshot().SelectedSource is not null, TimeSpan.FromSeconds(5));
    Assert.Null(server.GetStatusSnapshot().SelectedExtensionVersion);
  }

  [Fact]
  public void OtherStartErrors_AreNotReportedAsPortInUse()
  {
    Assert.False(CompanionServer.IsAddressInUse(new InvalidOperationException("something else")));
    Assert.False(CompanionServer.IsAddressInUse(new IOException("disk", new UnauthorizedAccessException())));
  }

  private static string PlaybackJson(string title, bool isPlaying)
    => JsonSerializer.Serialize(Song() with { Title = title, IsPlaying = isPlaying });

  // Bricht ein ClientWebSocket-Empfang ab, ist der Socket danach unbrauchbar.
  // Deshalb nur als letzter Schritt eines Tests verwenden.
  private static async Task<string?> TryReceiveAsync(ClientWebSocket socket, TimeSpan timeout)
  {
    using var cts = new CancellationTokenSource(timeout);
    try
    {
      return await ReceiveAsync(socket, cts.Token);
    }
    catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
    {
      return null;
    }
  }

  private static async Task<(ClientWebSocket Playing, ClientWebSocket Paused)> ConnectPlayingAndPausedAsync(
    CompanionServer server,
    int port,
    CancellationToken ct)
  {
    var playing = await ConnectAsync(port, ct);
    await SendAsync(playing, PlaybackJson("Song A", isPlaying: true), ct);
    await PollUntilAsync(() => server.GetStatusSnapshot().LastTitle == "Song A", TimeSpan.FromSeconds(5));

    var paused = await ConnectAsync(port, ct);
    await SendAsync(paused, PlaybackJson("Song B", isPlaying: false), ct);
    await PollUntilAsync(() => server.GetStatusSnapshot().ConnectedClients == 2, TimeSpan.FromSeconds(5));

    return (playing, paused);
  }

  [Fact]
  public async Task SecondConnection_DoesNotReplaceThePlayingOne_AndCommandsReachOnlyTheSelection()
  {
    // Früher überschrieb ein pausierter Browser die Presence des spielenden
    // und beide Browser erhielten denselben Befehl.
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    var (playing, paused) = await ConnectPlayingAndPausedAsync(server, port, cts.Token);
    using var _ = playing;
    using var __ = paused;

    var snapshot = server.GetStatusSnapshot();
    Assert.Equal(2, snapshot.ConnectedClients);
    Assert.Equal("Song A", snapshot.LastTitle);
    Assert.True(snapshot.LastIsPlaying);

    Assert.True(await server.SendPlayerCommandAsync("play-pause", cts.Token));

    var command = await ReceiveAsync(playing, cts.Token);
    Assert.Contains("\"type\":\"YTM_COMMAND\"", command);
    Assert.Contains("\"command\":\"play-pause\"", command);
    Assert.Null(await TryReceiveAsync(paused, TimeSpan.FromMilliseconds(500)));
  }

  [Fact]
  public async Task BrowserClose_IsAcknowledgedAndAllowsAFreshConnection()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();
    using var first = await ConnectAsync(port, cts.Token);
    await SendAsync(first, PlaybackJson("First", true), cts.Token);
    await KeepAliveAsync(first, cts.Token);
    await first.CloseAsync(WebSocketCloseStatus.NormalClosure, null, cts.Token);
    Assert.Equal(WebSocketCloseStatus.NormalClosure, first.CloseStatus);
    await PollUntilAsync(() => server.GetStatusSnapshot().ConnectedClients == 0, TimeSpan.FromSeconds(5));
    Assert.False(server.GetStatusSnapshot().HasCurrentTrack);

    using var second = await ConnectAsync(port, cts.Token);
    await SendAsync(second, PlaybackJson("Second", false), cts.Token);
    await KeepAliveAsync(second, cts.Token);
    Assert.Equal("Second", server.GetStatusSnapshot().LastTitle);
    Assert.Equal(1, server.GetStatusSnapshot().ConnectedClients);
  }

  [Fact]
  public async Task ClosingTheSelectedConnection_SelectsTheRemainingOne()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    var (playing, paused) = await ConnectPlayingAndPausedAsync(server, port, cts.Token);
    using var _ = playing;
    using var __ = paused;

    // Wie ein Browser, der den Tab oder das Profil schliesst.
    playing.Abort();

    // Der pausierte Browser sendet nichts mehr von sich aus. Sein letzter
    // Zustand muss trotzdem sofort gelten.
    await PollUntilAsync(() => server.GetStatusSnapshot().LastTitle == "Song B", TimeSpan.FromSeconds(5));
    var snapshot = server.GetStatusSnapshot();
    Assert.Equal("Song B", snapshot.LastTitle);
    Assert.False(snapshot.LastIsPlaying);
    Assert.Equal(1, snapshot.ConnectedClients);

    Assert.True(await server.SendPlayerCommandAsync("next", cts.Token));
    var command = await ReceiveAsync(paused, cts.Token);
    Assert.Contains("\"command\":\"next\"", command);
  }

  [Fact]
  public async Task PlayerCommand_WithoutAnySource_IsNotSent()
  {
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    Assert.False(await server.SendPlayerCommandAsync("play-pause"));
  }

  [Fact]
  public async Task SelectedSource_IsNamedAfterTheBrowser()
  {
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var port = GetFreePort();
    await using var server = CreateServer(port);
    await server.StartAsync();

    using var client = new ClientWebSocket();
    client.Options.SetRequestHeader(
      "User-Agent",
      "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/155.0.0.0 Safari/537.36 Edg/155.0.4283.45");
    await client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), cts.Token);
    await SendAsync(client, PlaybackJson("Song A", isPlaying: true), cts.Token);

    await PollUntilAsync(() => server.GetStatusSnapshot().SelectedSource is not null, TimeSpan.FromSeconds(5));
    Assert.StartsWith("Edge 155 #", server.GetStatusSnapshot().SelectedSource);
  }
}
