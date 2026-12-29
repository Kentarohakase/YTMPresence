using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YTMPresence.Core;

public sealed class DiscordIpcClient : IDiscordPresenceClient, IAsyncDisposable
{
  private const int MaxFrameBytes = 10_000_000;
  internal const string UnavailableMessage = "Discord IPC is not reachable. Is the Discord desktop app running?";

  // Wenn Discord nicht läuft, würde jeder eingehende State sonst erneut alle
  // Pipes durchprobieren (bis zu ~5s). Mit einer kurzen Sperre bleibt der
  // Companion auch ohne Discord flüssig und verbindet sich automatisch neu.
  private static readonly TimeSpan ConnectCooldown = TimeSpan.FromSeconds(15);
  private DateTimeOffset _nextConnectAttemptUtc = DateTimeOffset.MinValue;

  // Discord antwortet normalerweise innerhalb von Millisekunden. Der
  // Companion-Server wartet pro eingehender Nachricht auf das Ergebnis,
  // deshalb bleibt die Wartezeit kurz.
  internal static readonly TimeSpan DefaultReplyTimeout = TimeSpan.FromSeconds(3);
  internal static readonly TimeSpan DefaultReadyTimeout = TimeSpan.FromSeconds(5);

  private readonly string _clientId;
  private readonly Func<CancellationToken, Task<Stream>> _connect;
  private readonly TimeSpan _replyTimeout;
  private readonly TimeSpan _readyTimeout;
  private string? _lastConnectError;
  private bool _disposed;
  private const int CloseOpcode = 2;

  // Die Leseschleife einer geschlossenen Pipe kann noch laufen, während
  // die nächste Verbindung bereits auf READY wartet.
  private sealed class Connection(Stream stream)
  {
    internal Stream Stream { get; } = stream;
    internal CancellationTokenSource Stopped { get; } = new();
    internal TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal SemaphoreSlim SendLock { get; } = new(1, 1);
    internal ConcurrentDictionary<string, TaskCompletionSource<DiscordCommandResult>> Replies { get; } =
        new(StringComparer.Ordinal);
  }

  private Connection? _connection;
  private readonly SemaphoreSlim _connectLock = new(1, 1);

  private static readonly JsonSerializerOptions JsonOptions = new()
  {
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
  };

  public DiscordIpcClient(string clientId)
    : this(clientId, ConnectAsync, DefaultReplyTimeout, DefaultReadyTimeout)
  {
  }

  /// <summary>Für Tests: ein eigener Datenstrom statt der Discord-Pipe.</summary>
  internal DiscordIpcClient(
    string clientId,
    Func<CancellationToken, Task<Stream>> connect,
    TimeSpan replyTimeout,
    TimeSpan readyTimeout)
  {
    _clientId = clientId;
    _connect = connect;
    _replyTimeout = replyTimeout;
    _readyTimeout = readyTimeout;
  }

  public bool IsReady => Volatile.Read(ref _connection)?.Ready.Task.IsCompletedSuccessfully == true;

  public async Task EnsureConnectedAsync(CancellationToken ct)
  {
    if (IsReady) return;

    await _connectLock.WaitAsync(ct);
    try
    {
      ObjectDisposedException.ThrowIf(_disposed, this);
      if (IsReady) return;

      if (DateTimeOffset.UtcNow < _nextConnectAttemptUtc)
      {
        if (_lastConnectError is not null)
          throw new InvalidOperationException(_lastConnectError);
        throw new DiscordUnavailableException(UnavailableMessage);
      }

      Connection? connection = null;
      try
      {
        connection = new Connection(await _connect(ct));
        Volatile.Write(ref _connection, connection);
        var handshake = JsonSerializer.Serialize(new { v = 1, client_id = _clientId }, JsonOptions);
        await SendRawJsonFrameAsync(connection, 0, handshake, ct);

        // Discord verwirft Befehle vor READY. Bei einem pausierten Track
        // kommt danach möglicherweise keine weitere Nachricht.
        var stopped = connection.Stopped.Token;
        _ = Task.Run(() => DrainIncomingAsync(connection, stopped));
        try
        {
          await connection.Ready.Task.WaitAsync(_readyTimeout, ct);
        }
        catch (TimeoutException ex)
        {
          throw new InvalidOperationException("Discord did not confirm the connection.", ex);
        }
      }
      catch (Exception ex)
      {
        if (connection is not null)
          await ResetAsync(connection);

        // Schließt der Browser während des Handshakes, darf die nächste
        // Quelle sofort verbinden. Bei Fehlern bleibt der Grund erhalten.
        if (!ct.IsCancellationRequested)
        {
          _lastConnectError = ex is DiscordUnavailableException ? null : ex.Message;
          _nextConnectAttemptUtc = DateTimeOffset.UtcNow + ConnectCooldown;
        }
        throw;
      }

      _lastConnectError = null;
      _nextConnectAttemptUtc = DateTimeOffset.MinValue;
    }
    finally
    {
      _connectLock.Release();
    }
  }

  public Task<DiscordCommandResult> SetActivityAsync(DiscordActivity activity, CancellationToken ct)
  {
    var nonce = NewNonce();
    return SendCommandAsync(nonce, BuildSetActivityJson(activity, nonce), ct);
  }

  /// <summary>Baut die Nachricht zum Setzen der Presence; Null-Felder entfallen.</summary>
  internal static string BuildSetActivityJson(DiscordActivity activity, string nonce)
  {
    var payload = new
    {
      cmd = "SET_ACTIVITY",
      args = new { pid = Environment.ProcessId, activity },
      nonce
    };
    return JsonSerializer.Serialize(payload, JsonOptions);
  }

  public Task<DiscordCommandResult> ClearActivityAsync(CancellationToken ct)
  {
    var nonce = NewNonce();
    return SendCommandAsync(nonce, BuildClearActivityJson(nonce), ct);
  }

  /// <summary>
  /// Baut die Nachricht zum Entfernen der Presence.
  ///
  /// Discords RPC kennt kein CLEAR_ACTIVITY - die dokumentierten Befehle sind
  /// SET_ACTIVITY, SEND_ACTIVITY_JOIN_INVITE und CLOSE_ACTIVITY_REQUEST.
  /// Geloescht wird ueber SET_ACTIVITY mit <c>activity: null</c>.
  ///
  /// Der Null-Wert muss dabei tatsaechlich im JSON stehen. Die normalen
  /// Optionen lassen Null-Felder weg (erwuenscht, damit optionale
  /// Activity-Felder nicht als null uebertragen werden) - hier wuerde dadurch
  /// aber genau die Angabe verschwinden, auf die es ankommt. Deshalb wird die
  /// Nachricht direkt zusammengesetzt statt serialisiert.
  /// </summary>
  internal static string BuildClearActivityJson(string nonce)
    => $$"""
      {"cmd":"SET_ACTIVITY","args":{"pid":{{Environment.ProcessId}},"activity":null},"nonce":"{{nonce}}"}
      """;

  // Hex ohne Bindestriche: braucht im handgebauten JSON keine Maskierung.
  private static string NewNonce() => Guid.NewGuid().ToString("N");

  /// <summary>
  /// Sendet einen Befehl und wartet auf die Antwort mit derselben Nonce.
  ///
  /// Früher galt ein Befehl als erfolgreich, sobald der Frame geschrieben war;
  /// eine Ablehnung landete nur im Log, und die Diagnose meldete weiter OK.
  /// Bleibt die Antwort aus, ist das ein eigenes Ergebnis und kein Fehler der
  /// Verbindung. Bricht die Verbindung vorher ab, wirft der Aufruf.
  /// </summary>
  private async Task<DiscordCommandResult> SendCommandAsync(string nonce, string json, CancellationToken ct)
  {
    var connection = Volatile.Read(ref _connection);
    if (connection is null || !connection.Ready.Task.IsCompletedSuccessfully)
      throw new InvalidOperationException("Discord IPC is not connected.");

    var reply = new TaskCompletionSource<DiscordCommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
    connection.Replies[nonce] = reply;

    try
    {
      await SendRawJsonFrameAsync(connection, 1, json, ct);
      return await reply.Task.WaitAsync(_replyTimeout, ct);
    }
    catch (TimeoutException)
    {
      Logger.Warn($"Discord did not answer within {(int)_replyTimeout.TotalMilliseconds} ms.");
      return DiscordCommandResult.NoReply;
    }
    finally
    {
      connection.Replies.TryRemove(nonce, out _);
    }
  }

  private async Task SendRawJsonFrameAsync(Connection connection, int opcode, string json, CancellationToken ct)
  {
    var data = Encoding.UTF8.GetBytes(json);

    var header = new byte[8];
    BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0, 4), opcode);
    BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4, 4), data.Length);

    await connection.SendLock.WaitAsync(ct);
    try
    {
      if (Volatile.Read(ref _connection) != connection)
        throw new InvalidOperationException("Discord IPC is not connected.");

      await connection.Stream.WriteAsync(header.AsMemory(0, 8), ct);
      await connection.Stream.WriteAsync(data.AsMemory(0, data.Length), ct);
      await connection.Stream.FlushAsync(ct);
    }
    catch
    {
      await ResetAsync(connection);
      throw;
    }
    finally
    {
      connection.SendLock.Release();
    }
  }

  private async Task DrainIncomingAsync(Connection connection, CancellationToken ct)
  {
    var header = new byte[8];
    string? closeReason = null;
    try
    {
      while (!ct.IsCancellationRequested)
      {
        await ReadExactAsync(connection.Stream, header, ct);
        var len = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
        if (len < 0 || len > MaxFrameBytes)
          break;

        var body = new byte[len];
        await ReadExactAsync(connection.Stream, body, ct);
        if (BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4)) == CloseOpcode)
        {
          closeReason = DescribeClose(body);
          Logger.Warn("Discord closed the IPC connection.");
          break;
        }

        HandleReply(connection, body);
      }
    }
    catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
    {
      // Die Pipe wurde geschlossen.
    }
    catch (Exception ex)
    {
      Logger.Warn($"Discord IPC read failed ({ex.GetType().Name}).");
    }
    finally
    {
      await ResetAsync(connection, closeReason);
    }
  }

  /// <summary>
  /// Ordnet eine Antwort von Discord über ihre Nonce dem wartenden Befehl zu.
  ///
  /// Die eingehenden Frames wurden früher nur gelesen und verworfen. Dadurch
  /// blieb unbemerkt, dass Discord einen ungültigen Befehl ablehnte - genau so
  /// ist das nicht existierende CLEAR_ACTIVITY lange unentdeckt geblieben.
  ///
  /// Ein Fehlerframe gehört zu einer einzelnen Nachricht und lässt die
  /// Verbindung bestehen. Frames ohne wartenden Befehl, etwa READY nach dem
  /// Handshake, werden ignoriert; Fehler darunter nur protokolliert.
  /// </summary>
  private static void HandleReply(Connection connection, byte[] body)
  {
    try
    {
      using var doc = JsonDocument.Parse(body);
      var root = doc.RootElement;
      if (root.ValueKind != JsonValueKind.Object)
        return;

      var command = TryGetString(root, "cmd");
      var evt = TryGetString(root, "evt");

      if (command == "DISPATCH" && evt == "READY")
      {
        connection.Ready.TrySetResult();
        return;
      }

      var isError = evt == "ERROR";
      var nonce = TryGetString(root, "nonce");

      TaskCompletionSource<DiscordCommandResult>? pending = null;
      if (nonce is not null)
        connection.Replies.TryRemove(nonce, out pending);

      if (!isError)
      {
        pending?.TrySetResult(DiscordCommandResult.Accepted);
        return;
      }

      int? code = null;
      string? message = null;
      if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
      {
        if (data.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var parsed))
          code = parsed;
        message = TryGetString(data, "message");
      }

      Logger.Warn($"Discord rejected a command (code {code?.ToString() ?? "none"}).");
      pending?.TrySetResult(DiscordCommandResult.Rejected(code, message));
    }
    catch (JsonException)
    {
      // Kein auswertbares JSON: nicht jeder Frame ist eine Antwort.
    }
  }

  private static string DescribeClose(byte[] body)
  {
    try
    {
      using var doc = JsonDocument.Parse(body);
      var root = doc.RootElement;
      if (root.ValueKind == JsonValueKind.Object)
      {
        var message = TryGetString(root, "message") ?? "no reason given";
        return root.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number
            ? $"{message} (code {code.GetRawText()})"
            : message;
      }
    }
    catch (JsonException)
    {
    }

    return "no reason given";
  }

  private static string? TryGetString(JsonElement element, string name)
    => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        ? value.GetString()
        : null;

  private static async Task ReadExactAsync(Stream s, byte[] buffer, CancellationToken ct)
  {
    var offset = 0;
    while (offset < buffer.Length)
    {
      var read = await s.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct);
      if (read == 0) throw new EndOfStreamException();
      offset += read;
    }
  }

  private static async Task<Stream> ConnectAsync(CancellationToken ct)
  {
    for (var i = 0; i < 10; i++)
    {
      IDisposable? transport = null;
      try
      {
        if (OperatingSystem.IsWindows())
        {
          var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
          transport = pipe;
          await pipe.ConnectAsync(500, ct);
          return pipe;
        }

        var path = ResolveUnixIpcPath(i);
        var sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        transport = sock;
        await sock.ConnectAsync(new UnixDomainSocketEndPoint(path), ct);
        return new NetworkStream(sock, ownsSocket: true);
      }
      catch
      {
        transport?.Dispose();
        ct.ThrowIfCancellationRequested();
      }
    }

    throw new DiscordUnavailableException(UnavailableMessage);
  }

  private static string ResolveUnixIpcPath(int index)
  {
    var dirs = new[]
    {
            Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"),
            Environment.GetEnvironmentVariable("TMPDIR"),
            Environment.GetEnvironmentVariable("TMP"),
            Environment.GetEnvironmentVariable("TEMP"),
            "/tmp"
        }
    .Where(d => !string.IsNullOrWhiteSpace(d))
    .Select(d => d!)
    .Distinct();

    foreach (var d in dirs)
    {
      var p = Path.Combine(d, $"discord-ipc-{index}");
      if (File.Exists(p)) return p;
    }

    return Path.Combine("/tmp", $"discord-ipc-{index}");
  }

  private async Task ResetAsync(Connection connection, string? closeReason = null)
  {
    // Nur der erste Fehler einer Verbindung räumt sie auf. Ein späterer
    // Lesefehler darf keine neuere Verbindung schließen.
    if (Interlocked.CompareExchange(ref _connection, null, connection) != connection)
      return;

    connection.Ready.TrySetException(new InvalidOperationException(closeReason is null
        ? "The connection to Discord closed before it was ready."
        : $"Discord closed the connection: {closeReason}"));

    foreach (var nonce in connection.Replies.Keys)
    {
      if (connection.Replies.TryRemove(nonce, out var pending))
        pending.TrySetException(new InvalidOperationException(closeReason is null
            ? "The connection to Discord closed before it answered."
            : $"Discord closed the connection: {closeReason}"));
    }

    try { connection.Stopped.Cancel(); }
    catch (AggregateException) { }
    connection.Stopped.Dispose();
    try { await connection.Stream.DisposeAsync(); }
    catch (IOException) { }
  }

  public async ValueTask DisposeAsync()
  {
    await _connectLock.WaitAsync();
    try
    {
      _disposed = true;
      if (_connection is { } connection)
        await ResetAsync(connection);
    }
    finally
    {
      _connectLock.Release();
    }
  }
}

/// <summary>
/// Discord läuft nicht oder ist über keine Pipe erreichbar. Eigener Typ, damit
/// die Oberfläche das von anderen Verbindungsfehlern unterscheiden kann.
/// </summary>
public sealed class DiscordUnavailableException(string message) : InvalidOperationException(message);
