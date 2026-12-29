using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Hosting;

using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace YTMPresence.Core;

public sealed class CompanionServer : IAsyncDisposable
{
  private const int MaxWebSocketMessageBytes = 256 * 1024;
  private const int MaxMetadataTextLength = 256;
  private const int MaxUrlLength = 2048;

  /// <summary>
  /// Frist, in der ein Socket ein gültiges Token vorzeigen muss. Danach wird er
  /// geschlossen, damit fremde Verbindungen nicht unbegrenzt offen bleiben.
  /// Großzügig bemessen: Die Extension meldet sich spätestens mit dem
  /// Keepalive nach 20 Sekunden.
  /// </summary>
  private static readonly TimeSpan UnauthenticatedSocketTimeout = TimeSpan.FromSeconds(60);

  /// <summary>
  /// WebSocket-Verbindungen unterliegen nicht der Same-Origin-Policy: Ohne
  /// Prüfung könnte jede besuchte Webseite den lokalen Companion ansprechen.
  /// Legitime Clients laufen im Extension-Kontext und senden entsprechend einen
  /// Extension-Origin; ein fehlender Origin stammt von lokalen Nicht-Browser-
  /// Clients (Tests, CLI), die ohnehin volle Benutzerrechte haben.
  /// </summary>
  private static readonly string[] AllowedOriginSchemes =
  [
    "chrome-extension",
    "moz-extension",
    "safari-web-extension"
  ];
  private static readonly UTF8Encoding StrictUtf8 = new(
      encoderShouldEmitUTF8Identifier: false,
      throwOnInvalidBytes: true);

  private readonly AppSettings _settings;
  private readonly IDiscordPresenceClient _discord;
  private readonly TimeProvider _clock;
  private readonly PresenceService _presence;

  private WebApplication? _app;
  private CancellationTokenSource? _cts;
  private Task? _idleTask;
  private int _isRunning;
  private bool _disposed;
  private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

  private int _unauthorizedCount;
  private int _rejectedOriginCount;
  private DateTimeOffset? _lastUnauthorizedUtc;
  private DateTimeOffset? _lastMessageUtc;

  private readonly ConcurrentDictionary<int, WebSocket> _activeSockets = new();
  private int _socketIdCounter;

  // Presence, Diagnose und Befehle verwenden dieselbe Quelle.
  private readonly Dictionary<int, WebSocket> _authenticatedSockets = new();
  private readonly SourceSelector _sources;
  private readonly object _sourceSync = new();

  public CompanionServer(AppSettings settings)
    : this(settings, new DiscordIpcClient(settings.DiscordClientId), TimeProvider.System)
  {
  }

  internal CompanionServer(AppSettings settings, IDiscordPresenceClient discord, TimeProvider clock)
  {
    _settings = settings;
    _discord = discord;
    _clock = clock;
    _sources = new SourceSelector(settings);
    _presence = new PresenceService(discord, settings, clock);
  }

  public bool IsRunning => Volatile.Read(ref _isRunning) == 1;

  public Task SetShowInDiscordAsync(bool enabled)
  {
    lock (_sourceSync)
    {
      ObjectDisposedException.ThrowIf(_disposed, this);
      return _presence.SetShowInDiscordAsync(enabled);
    }
  }

  public CompanionStatus GetStatusSnapshot()
  {
    lock (_sourceSync)
    {
      var discord = _presence.GetDisplayStatusSnapshot();
      var running = IsRunning;
      var selected = _sources.Selected;
      var current = running && selected is not null &&
          _authenticatedSockets.TryGetValue(selected.SourceId, out var ws) && ws.State == WebSocketState.Open &&
          selected.IsCurrent(_clock.GetUtcNow(), _settings) ? selected.State : null;

      return new CompanionStatus(
          IsRunning: running,
          ConnectedClients: _authenticatedSockets.Count,
          LastMessageUtc: _lastMessageUtc,
          LastTitle: current?.Title,
          LastArtist: current?.Artist,
          LastAlbum: current?.Album,
          LastAlbumArtUrl: PresenceService.IsYouTubeImageUrl(current?.AlbumArtUrl) ? current?.AlbumArtUrl : null,
          LastTrackUrl: current?.Url,
          LastIsPlaying: current?.IsPlaying,
          LastPositionSeconds: current?.PositionSeconds,
          LastDurationSeconds: current?.DurationSeconds,
          UnauthorizedMessages: Volatile.Read(ref _unauthorizedCount),
          LastUnauthorizedUtc: _lastUnauthorizedUtc,
          DiscordOk: discord.DiscordOk,
          LastDiscordError: discord.LastDiscordError,
          LastDiscordOkUtc: discord.LastDiscordOkUtc,
          LastDiscordOutcome: discord.LastDiscordOutcome,
          SelectedSource: current is null ? null : _sources.SelectedLabel,
          DiscordNotRunning: discord.DiscordNotRunning,
          SelectedExtensionVersion: current is null ? null : _sources.SelectedExtensionVersion,
          HasCurrentTrack: current is not null,
          IsAd: current?.IsAd == true,
          DiscordClearPending: discord.DiscordClearPending,
          LastDiscordWasClear: discord.LastDiscordWasClear,
          SongLink: current?.SongLink
      );
    }
  }

  public string? GetCurrentSongLink(CompanionStatus displayed)
  {
    if (displayed.SongLink is null)
      return null;

    var current = GetStatusSnapshot();
    return current.SelectedSource == displayed.SelectedSource &&
        current.LastTitle == displayed.LastTitle && current.LastArtist == displayed.LastArtist &&
        current.SongLink == displayed.SongLink
        ? current.SongLink
        : null;
  }

  public async Task StartAsync()
  {
    await _lifecycleGate.WaitAsync();
    try
    {
      ObjectDisposedException.ThrowIf(_disposed, this);
      await StartCoreAsync();
    }
    finally
    {
      _lifecycleGate.Release();
    }
  }

  private async Task StartCoreAsync()
  {
    if (_app is not null)
      return;

    Logger.Info($"CompanionServer starting on {_settings.GetWebSocketEndpoint()}");

    _cts = new CancellationTokenSource();

    var builder = WebApplication.CreateSlimBuilder();
    builder.WebHost.UseUrls(_settings.GetListenUrl().ToString());

    var app = builder.Build();
    app.UseWebSockets();

    app.MapGet("/health", () => Results.Ok("ok"));

    app.Map(_settings.WebSocketPath, async (HttpContext ctx) =>
    {
      if (!ctx.WebSockets.IsWebSocketRequest)
      {
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
      }

      var origin = ctx.Request.Headers["Origin"].ToString();
      if (!IsAllowedOrigin(origin))
      {
        var rejected = Interlocked.Increment(ref _rejectedOriginCount);
        if (rejected <= 3 || rejected % 10 == 0)
          Logger.Warn($"Rejected WebSocket connection from a disallowed origin. Total: {rejected}");

        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
      }

      using var ws = await ctx.WebSockets.AcceptWebSocketAsync();

      var socketId = Interlocked.Increment(ref _socketIdCounter);
      _activeSockets[socketId] = ws;
      var sourceLabel = SourceSelector.DescribeSource(ctx.Request.Headers.UserAgent.ToString(), socketId);

      string? extensionVersion = null;

      // Eigene Frist bis zum ersten gültigen Token. Nach der Authentifizierung
      // wird sie abgeschaltet und wieder gegen RequestAborted gelaufen.
      using var authCts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
      authCts.CancelAfter(UnauthenticatedSocketTimeout);
      var authenticated = false;

      void MarkAuthenticated()
      {
        if (authenticated)
          return;

        authenticated = true;
        authCts.CancelAfter(Timeout.InfiniteTimeSpan);
        lock (_sourceSync)
        {
          _authenticatedSockets.Add(socketId, ws);
          Logger.Info($"Extension client {sourceLabel} authenticated. Active clients: {_authenticatedSockets.Count}");
        }
      }

      Logger.Info("Extension socket connected.");

      try
      {
        var buffer = new byte[64 * 1024];

        while (ws.State == WebSocketState.Open && !ctx.RequestAborted.IsCancellationRequested)
        {
          var receiveToken = authenticated ? ctx.RequestAborted : authCts.Token;

          var json = await ReceiveTextAsync(ws, buffer, receiveToken);
          if (json is null)
            break;

          var (testOutcome, reportedVersion) = await TryHandleTestMessageAsync(ws, json, MarkAuthenticated, ctx.RequestAborted);
          if (testOutcome != TestMessageOutcome.NotATestMessage)
          {
            if (testOutcome == TestMessageOutcome.ValidToken)
              extensionVersion = reportedVersion ?? extensionVersion;

            continue;
          }

          YtmState? state;
          try
          {
            state = JsonSerializer.Deserialize<YtmState>(json);
          }
          catch (JsonException)
          {
            Logger.Warn("Received invalid playback JSON.");
            continue;
          }

          if (state is null)
            continue;

          if (!TokensMatch(state.Token, _settings.SecurityToken))
          {
            var invalidCount = Interlocked.Increment(ref _unauthorizedCount);
            lock (_sourceSync)
              _lastUnauthorizedUtc = _clock.GetUtcNow();

            if (invalidCount <= 3 || invalidCount % 10 == 0)
            {
              Logger.Warn($"Received invalid token. Total: {invalidCount}");
            }

            continue;
          }

          var validState = TryNormalizeState(state, out var normalizedState);
          Task update;
          lock (_sourceSync)
          {
            MarkAuthenticated();
            if (!validState || !IsRunning)
              continue;

            var previousId = _sources.SelectedId;
            var current = _sources.Update(socketId, sourceLabel, normalizedState, _clock.GetUtcNow(), extensionVersion);
            if (current is null)
              continue;

            if (previousId is not null && previousId != _sources.SelectedId)
              Logger.Info($"Selected source switched to {_sources.SelectedLabel}.");

            update = ApplySelectionAsync(ctx.RequestAborted);
          }
          await update;
        }
      }
      catch (Exception ex) when (ex is WebSocketException or ConnectionAbortedException or ObjectDisposedException ||
                                 (ex is OperationCanceledException && authCts.IsCancellationRequested))
      {
        // Der Browser kann auch während einer Testantwort oder eines
        // Discord-Befehls die Verbindung schließen.
      }
      finally
      {
        _activeSockets.TryRemove(socketId, out _);
        if (authenticated)
          await DisconnectSourceAsync(socketId, sourceLabel);
        else if (authCts.IsCancellationRequested && !ctx.RequestAborted.IsCancellationRequested)
        {
          Logger.Warn(
            $"Closed socket without a valid token after {UnauthenticatedSocketTimeout.TotalSeconds:0} seconds.");
        }
        else
        {
          Logger.Info("Unauthenticated extension socket disconnected.");
        }
      }
    });

    try
    {
      await app.StartAsync(_cts.Token);
      _app = app;
      Volatile.Write(ref _isRunning, 1);
    }
    catch
    {
      await app.DisposeAsync();
      _cts.Dispose();
      _cts = null;
      throw;
    }

    var serverCts = _cts!;
    _idleTask = RunIdleLoopAsync(serverCts.Token);

    Logger.Info("CompanionServer started successfully.");
  }

  // Queue changes in selection order under _sourceSync. Await IPC after releasing it.
  private Task ApplySelectionAsync(CancellationToken ct)
  {
    var selected = _sources.Selected;
    if (selected is not null)
      _lastMessageUtc = selected.LastSeenUtc;

    return _presence.HandleSelectionAsync(selected, ct);
  }

  private async Task DisconnectSourceAsync(int socketId, string sourceLabel)
  {
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    Task update;
    lock (_sourceSync)
    {
      _authenticatedSockets.Remove(socketId);
      Logger.Info($"Extension client {sourceLabel} disconnected. Active clients: {_authenticatedSockets.Count}");

      var wasSelected = _sources.SelectedId == socketId;
      _sources.Remove(socketId, _clock.GetUtcNow());
      if (!wasSelected || !IsRunning)
        return;

      Logger.Info($"Selected source switched to {_sources.SelectedLabel ?? "none"}.");
      update = ApplySelectionAsync(timeout.Token);
    }

    try
    {
      await update;
    }
    catch (OperationCanceledException) when (timeout.IsCancellationRequested)
    {
      Logger.Warn("Timed out applying the fallback source.");
    }
  }

  private async Task RunIdleLoopAsync(CancellationToken ct)
  {
    while (!ct.IsCancellationRequested)
    {
      try
      {
        await Task.Delay(TimeSpan.FromSeconds(10), ct);
        await _presence.ClearIfIdleAsync(ct);
      }
      catch (OperationCanceledException) when (ct.IsCancellationRequested)
      {
        break;
      }
      catch (Exception ex)
      {
        Logger.Error(ex, "Error in the idle-clear background task.");
      }
    }
  }

  public async Task StopAsync(CancellationToken ct)
  {
    await _lifecycleGate.WaitAsync(ct);
    try
    {
      await StopCoreAsync(ct);
    }
    finally
    {
      _lifecycleGate.Release();
    }
  }

  private async Task StopCoreAsync(CancellationToken ct)
  {
    Task drain;
    lock (_sourceSync)
    {
      Volatile.Write(ref _isRunning, 0);
      drain = _presence.HandleSelectionAsync(null, CancellationToken.None);
    }

    if (_app is null)
    {
      await drain;
      return;
    }

    var app = _app;
    var idleTask = _idleTask;

    Logger.Info("CompanionServer stopping.");

    try { _cts?.Cancel(); }
    catch (AggregateException ex) { Logger.Error(ex, "Error cancelling the companion server."); }

    try
    {
      try
      {
        await CloseAllSocketsAsync();
        await app.StopAsync(ct);
      }
      finally
      {
        try
        {
          await app.DisposeAsync();
        }
        catch (Exception ex)
        {
          Logger.Error(ex, "Error disposing the companion web host.");
        }

        if (idleTask is not null)
        {
          try
          {
            await idleTask;
          }
          catch (OperationCanceledException)
          {
          }
        }
      }

      Logger.Info("CompanionServer stopped successfully.");
    }
    finally
    {
      await drain;
      _app = null;
      _idleTask = null;
      _cts?.Dispose();
      _cts = null;
    }
  }

  public async Task<bool> SendPlayerCommandAsync(string command, CancellationToken ct = default)
  {
    if (!IsAllowedPlayerCommand(command))
      return false;

    var message = JsonSerializer.Serialize(new
    {
      type = "YTM_COMMAND",
      command,
      ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
    });

    // Nur die ausgewählte Verbindung bekommt den Befehl. Früher ging er an
    // alle: Mit Chrome und Edge gleichzeitig pausierte ein Klick beide.
    string? targetLabel;
    WebSocket? ws;
    lock (_sourceSync)
    {
      if (!IsRunning || _sources.Selected is not { } selected || !selected.IsCurrent(_clock.GetUtcNow(), _settings) ||
          !_authenticatedSockets.TryGetValue(selected.SourceId, out ws))
      {
        Logger.Info($"Player command '{command}' not sent: no selected source.");
        return false;
      }
      targetLabel = _sources.SelectedLabel;
    }

    try
    {
      if (ws.State != WebSocketState.Open)
        return false;

      await SendTextAsync(ws, message, ct);
      Logger.Info($"Player command '{command}' sent to {targetLabel}.");
      return true;
    }
    catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ConnectionAbortedException or ObjectDisposedException)
    {
      Logger.Warn($"Player command '{command}' could not be sent to {targetLabel}: {ex.Message}");
      return false;
    }
  }

  private async Task CloseAllSocketsAsync()
  {
    using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

    foreach (var pair in _activeSockets)
    {
      var ws = pair.Value;
      try
      {
        if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
          await ws.CloseAsync(
              WebSocketCloseStatus.NormalClosure,
              "Server shutting down",
              timeoutCts.Token);
        }
      }
      catch
      {
        // Best effort
      }
    }
  }

  private enum TestMessageOutcome
  {
    NotATestMessage,
    ValidToken,
    InvalidToken
  }

  private async Task<(TestMessageOutcome Outcome, string? ExtensionVersion)> TryHandleTestMessageAsync(
    WebSocket ws,
    string json,
    Action markAuthenticated,
    CancellationToken ct)
  {
    try
    {
      using var doc = JsonDocument.Parse(json);
      var root = doc.RootElement;

      if (!root.TryGetProperty("type", out var typeElement) ||
          !string.Equals(typeElement.GetString(), "YTM_TEST", StringComparison.Ordinal))
      {
        return (TestMessageOutcome.NotATestMessage, null);
      }

      var token = root.TryGetProperty("token", out var tokenElement)
          ? tokenElement.GetString()
          : null;

      // Optional: Ältere Extensions schicken keine Version.
      var extensionVersion = root.TryGetProperty("extensionVersion", out var versionElement) &&
          versionElement.ValueKind == JsonValueKind.String
          ? NormalizeExtensionVersion(versionElement.GetString())
          : null;

      var ok = TokensMatch(token, _settings.SecurityToken);

      if (ok)
      {
        markAuthenticated();
      }
      else
      {
        var invalidCount = Interlocked.Increment(ref _unauthorizedCount);
        lock (_sourceSync)
          _lastUnauthorizedUtc = _clock.GetUtcNow();

        if (invalidCount <= 3 || invalidCount % 10 == 0)
          Logger.Warn($"Invalid token in connection test. Total: {invalidCount}");
      }

      var response = JsonSerializer.Serialize(new
      {
        type = "YTM_TEST_RESULT",
        ok,
        message = ok ? "ok" : "invalid-token",
        companionVersion = System.Reflection.CustomAttributeExtensions
          .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(CompanionServer).Assembly)
          ?.InformationalVersion
      });

      await SendTextAsync(ws, response, ct);
      return ok
          ? (TestMessageOutcome.ValidToken, extensionVersion)
          : (TestMessageOutcome.InvalidToken, null);
    }
    catch (Exception ex) when (ex is JsonException or InvalidOperationException)
    {
      return (TestMessageOutcome.NotATestMessage, null);
    }
  }

  /// <summary>
  /// Nimmt nur eine Versionsnummer wie "1.5.1" an. Der Wert landet in
  /// Diagnose und Bericht und soll dort nichts anderes transportieren.
  /// </summary>
  internal static string? NormalizeExtensionVersion(string? value)
  {
    if (string.IsNullOrEmpty(value) || value.Length > 32)
      return null;

    foreach (var c in value)
    {
      if (!char.IsAsciiDigit(c) && c != '.')
        return null;
    }

    return value;
  }

  /// <summary>
  /// Erkennt, dass der Start am belegten Port gescheitert ist. Kestrel meldet
  /// das als IOException mit einer AddressInUseException darunter.
  /// </summary>
  public static bool IsAddressInUse(Exception ex)
  {
    for (Exception? current = ex; current is not null; current = current.InnerException)
    {
      if (current is AddressInUseException ||
          current is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse })
      {
        return true;
      }
    }

    return false;
  }

  /// <summary>
  /// Prüft den Origin des WebSocket-Handshakes. Fehlender Origin ist zulässig
  /// (lokale Nicht-Browser-Clients); Browser senden hier immer einen Wert, und
  /// Web-Origins werden abgelehnt.
  /// </summary>
  public static bool IsAllowedOrigin(string? origin)
  {
    if (string.IsNullOrWhiteSpace(origin))
      return true;

    // Opaker Origin (sandboxed iframe, data:/file:-Kontext) ist kein gültiger URI.
    if (!Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var uri))
      return false;

    foreach (var scheme in AllowedOriginSchemes)
    {
      if (string.Equals(uri.Scheme, scheme, StringComparison.OrdinalIgnoreCase))
        return true;
    }

    return false;
  }

  private static async Task<string?> ReceiveTextAsync(WebSocket ws, byte[] buffer, CancellationToken ct)
  {
    using var payload = new MemoryStream(capacity: Math.Min(buffer.Length, MaxWebSocketMessageBytes));
    var receivedBytes = 0;

    while (true)
    {
      var result = await ws.ReceiveAsync(buffer, ct);
      if (result.MessageType == WebSocketMessageType.Close)
      {
        if (ws.State == WebSocketState.CloseReceived)
          await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct);
        return null;
      }

      if (result.MessageType != WebSocketMessageType.Text)
        return null;

      receivedBytes += result.Count;
      if (receivedBytes > MaxWebSocketMessageBytes)
        return null;

      payload.Write(buffer, 0, result.Count);

      if (result.EndOfMessage)
      {
        try
        {
          return StrictUtf8.GetString(payload.GetBuffer(), 0, checked((int)payload.Length));
        }
        catch (DecoderFallbackException)
        {
          return null;
        }
      }
    }
  }

  private static Task SendTextAsync(WebSocket ws, string text, CancellationToken ct)
  {
    var bytes = Encoding.UTF8.GetBytes(text);
    return ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
  }

  internal static string? GetSongLink(YtmState state)
  {
    if (state.IsAd || string.IsNullOrWhiteSpace(state.Title))
      return null;

    // The address bar can still point at an earlier item in the queue.
    // A search link from the player does not identify a particular song.
    var id = GetWatchId(state.Url);
    if (id is null || (!string.IsNullOrWhiteSpace(state.ShareUrl) && GetWatchId(state.ShareUrl) != id))
      return null;

    return "https://music.youtube.com/watch?v=" + id;
  }

  private static string? GetWatchId(string? url)
  {
    if (url is null || url.Length > MaxUrlLength ||
        !url.StartsWith("https://music.youtube.com/watch?", StringComparison.OrdinalIgnoreCase) ||
        !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.AbsolutePath != "/watch" ||
        !uri.IsWellFormedOriginalString())
      return null;

    var query = QueryHelpers.ParseQuery(uri.Query);
    if (!query.TryGetValue("v", out var ids) || ids.Count != 1 ||
        !query.Keys.Contains("v", StringComparer.Ordinal) || ids[0] is not { } id)
      return null;

    return PresenceService.IsVideoId(id) ? id : null;
  }

  private static bool TryNormalizeState(YtmState state, out YtmState normalized)
  {
    normalized = state;

    if (!string.Equals(state.Source, "ytmusic", StringComparison.Ordinal))
      return false;

    var title = NormalizeText(state.Title, MaxMetadataTextLength);
    if (!state.IsAd && string.IsNullOrWhiteSpace(title))
      return false;

    var artist = NormalizeText(state.Artist, MaxMetadataTextLength);
    var album = NormalizeOptionalText(state.Album, MaxMetadataTextLength);
    if (!TryNormalizeMusicUrl(state.ShareUrl, out var trackUrl) && !TryNormalizeMusicUrl(state.Url, out trackUrl))
      trackUrl = "https://music.youtube.com/";
    var albumArtUrl = NormalizeHttpsUrl(state.AlbumArtUrl);
    var duration = NormalizeDuration(state.DurationSeconds);
    var position = NormalizePosition(state.PositionSeconds, duration);

    normalized = state with
    {
      Source = "ytmusic",
      Title = title,
      Artist = artist,
      Album = album,
      AlbumArtUrl = albumArtUrl,
      PositionSeconds = position,
      DurationSeconds = duration,
      Url = trackUrl,
      ShareUrl = trackUrl,
      SongLink = GetSongLink(state),
      Token = null
    };

    return true;
  }

  private static string NormalizeText(string? value, int maxLength)
      => PresenceService.Clamp(value ?? string.Empty, maxLength);

  private static string? NormalizeOptionalText(string? value, int maxLength)
  {
    var normalized = NormalizeText(value, maxLength);
    return normalized.Length == 0 ? null : normalized;
  }

  private static double? NormalizeDuration(double? value)
      => value is double duration && double.IsFinite(duration) && duration > 0
          ? duration
          : null;

  private static double? NormalizePosition(double? value, double? duration)
  {
    if (value is not double position || !double.IsFinite(position) || position < 0)
      return null;

    return duration is double max ? Math.Min(position, max) : position;
  }

  private static string? NormalizeHttpsUrl(string? value)
  {
    if (string.IsNullOrWhiteSpace(value) || value.Length > MaxUrlLength)
      return null;

    if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) ||
        !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
        string.IsNullOrWhiteSpace(uri.Host) ||
        !string.IsNullOrEmpty(uri.UserInfo) ||
        !uri.IsDefaultPort)
    {
      return null;
    }

    // AbsoluteUri statt ToString(): ToString() liefert laut Dokumentation die
    // *unescaped* kanonische Form ("All characters are unescaped except #, ?
    // and %"). Aus ?q=Sam%20Smith wird dabei ?q=Sam Smith - mit echten
    // Leerzeichen und damit keine gueltige URI mehr.
    return uri.AbsoluteUri;
  }

  private static bool TryNormalizeMusicUrl(string? value, out string normalized)
  {
    normalized = string.Empty;

    var httpsUrl = NormalizeHttpsUrl(value);
    if (httpsUrl is null || !Uri.TryCreate(httpsUrl, UriKind.Absolute, out var uri))
      return false;

    if (!string.Equals(uri.Host, "music.youtube.com", StringComparison.OrdinalIgnoreCase))
      return false;

    normalized = uri.AbsoluteUri;
    return true;
  }

  private static bool TokensMatch(string? providedToken, string expectedToken)
  {
    if (string.IsNullOrWhiteSpace(providedToken) || string.IsNullOrEmpty(expectedToken))
      return false;

    if (providedToken.Length != expectedToken.Length)
      return false;

    var providedBytes = Encoding.UTF8.GetBytes(providedToken);
    var expectedBytes = Encoding.UTF8.GetBytes(expectedToken);
    return CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
  }

  private static bool IsAllowedPlayerCommand(string command)
  {
    return command is "play-pause" or "next" or "previous";
  }

  public async ValueTask DisposeAsync()
  {
    await _lifecycleGate.WaitAsync();
    try
    {
      if (_disposed)
        return;

      lock (_sourceSync)
        _disposed = true;
      try
      {
        await StopCoreAsync(CancellationToken.None);
      }
      catch (Exception ex)
      {
        Logger.Error(ex, "Error stopping CompanionServer during dispose.");
      }

      try
      {
        if (_discord is IAsyncDisposable disposable)
          await disposable.DisposeAsync();
      }
      catch (Exception ex)
      {
        Logger.Error(ex, "Error disposing the Discord client.");
      }
    }
    finally
    {
      _lifecycleGate.Release();
    }
  }
}
