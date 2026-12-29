namespace YTMPresence.Core;

public sealed class PresenceService
{
  private readonly IDiscordPresenceClient _discord;
  private readonly AppSettings _settings;
  private readonly TimeProvider _clock;
  private readonly SemaphoreSlim _operationGate = new(1, 1);
  private readonly object _statusSync = new();

  private string? _lastPresenceKey;
  private DateTimeOffset _lastUpdateUtc = DateTimeOffset.MinValue;
  private volatile SourceSelector.Selection? _selection;
  private SourceSelector.Selection? _lastOutput;
  private volatile bool _showInDiscord;
  private int _visibilityRevision;

  // Track/PlayState Change Detection
  private string? _lastSongKey;
  private bool? _lastIsPlaying;

  // Verhindert, dass dieselbe abgelehnte Button-URL bei jedem Update erneut
  // protokolliert wird.
  private string? _lastRejectedButtonUrl;
  private string? _lastRejectedAlbumArtUrl;

  // Discord nimmt in large_image neben Asset-Keys auch externe HTTPS-URLs an
  // und lädt das Bild über seinen Media-Proxy. Das Discord Social SDK
  // begrenzt das Feld auf 300 Zeichen; längere Werte riskieren, dass Discord
  // die gesamte Aktivität ablehnt.
  private const int MaxLargeImageLength = 300;

  // Erweiterungen bis einschließlich 1.5.1 schneiden die Cover-URL nach 256
  // Zeichen ab. Eine URL mit genau dieser Länge ist deshalb vermutlich
  // gekürzt und würde bei Discord ein kaputtes Bild ergeben.
  private const int LegacyTruncatedUrlLength = 256;

  private const string TrackUrlPrefix = "https://music.youtube.com/watch?v=";

  // Name der Aktivität ("Hört YouTube Music"). Die verifizierte
  // Discord-Anwendung heißt "YTM Presence" und lässt sich nicht mehr frei
  // umbenennen; Discord-Clients ohne Unterstützung für das Feld zeigen
  // weiter diesen Namen.
  internal const string ActivityName = "YouTube Music";

  // Obergrenze für details_url laut Discords Activity-Objekt.
  private const int MaxTitleLinkLength = 256;

  // Discord zeichnet den Fortschrittsbalken aus Start und Ende selbst. Die
  // Position kommt in ganzen Sekunden und mit etwas Verzögerung an, deshalb
  // schwankt der daraus errechnete Start um ein bis zwei Sekunden. Erst eine
  // größere Abweichung gilt als Spulen oder Hänger und schickt neue
  // Zeitstempel.
  private const int SeekToleranceSeconds = 3;

  // Zeitstempel der zuletzt gesendeten Aktivität, Bezug für die Erkennung
  // von Spulen.
  private DiscordTimestamps? _lastSentTimestamps;

  // Zuletzt gesendete Aktivität, damit sie nach einem Verbindungsverlust
  // auch ohne neuen Status der Extension wiederhergestellt werden kann.
  private DiscordActivity? _lastSentActivity;

  private bool _discordOk;
  private bool _discordClearPending;
  private bool _lastDiscordWasClear;
  private string? _lastDiscordError;
  private DateTimeOffset? _lastDiscordOkUtc;
  private DiscordCommandOutcome? _lastDiscordOutcome;
  private bool _discordNotRunning;

  public bool DiscordOk
  {
    get { lock (_statusSync) return _discordOk; }
  }

  public string? LastDiscordError
  {
    get { lock (_statusSync) return _lastDiscordError; }
  }

  public DateTimeOffset? LastDiscordOkUtc
  {
    get { lock (_statusSync) return _lastDiscordOkUtc; }
  }

  /// <summary>Discords Antwort auf den letzten Befehl; null nach einem Verbindungsfehler.</summary>
  public DiscordCommandOutcome? LastDiscordOutcome
  {
    get { lock (_statusSync) return _lastDiscordOutcome; }
  }

  public PresenceService(IDiscordPresenceClient discord, AppSettings settings)
      : this(discord, settings, TimeProvider.System)
  {
  }

  internal PresenceService(IDiscordPresenceClient discord, AppSettings settings, TimeProvider clock)
  {
    _discord = discord;
    _settings = settings;
    _clock = clock;
    _showInDiscord = settings.ShowInDiscord;
    _discordClearPending = !_showInDiscord;
  }

  /// <summary>Der letzte Fehler war: Discord läuft nicht.</summary>
  public bool DiscordNotRunning
  {
    get { lock (_statusSync) return _discordNotRunning; }
  }

  public (bool DiscordOk, string? LastDiscordError, DateTimeOffset? LastDiscordOkUtc, DiscordCommandOutcome? LastDiscordOutcome, bool DiscordNotRunning) GetStatusSnapshot()
  {
    lock (_statusSync)
      return (_discordOk, _lastDiscordError, _lastDiscordOkUtc, _lastDiscordOutcome, _discordNotRunning);
  }

  internal (bool DiscordOk, string? LastDiscordError, DateTimeOffset? LastDiscordOkUtc, DiscordCommandOutcome? LastDiscordOutcome,
      bool DiscordNotRunning, bool DiscordClearPending, bool LastDiscordWasClear) GetDisplayStatusSnapshot()
  {
    lock (_statusSync)
      return (_discordOk, _lastDiscordError, _lastDiscordOkUtc, _lastDiscordOutcome,
          _discordNotRunning, _discordClearPending, _lastDiscordWasClear);
  }

  public async Task SetShowInDiscordAsync(bool enabled)
  {
    // Block queued sends immediately. Only the latest enable request may
    // reopen the gate, after any in-flight SET and its matching clear.
    int revision;
    lock (_statusSync)
    {
      revision = ++_visibilityRevision;
      if (!enabled)
        _showInDiscord = false;
    }

    await _operationGate.WaitAsync();
    try
    {
      if (!enabled)
      {
        await ClearPresenceAsync(CancellationToken.None);
        return;
      }

      lock (_statusSync)
      {
        if (revision != _visibilityRevision)
          return;
        _showInDiscord = true;
      }

      if (_selection is { } current && CanSend(current))
        await HandleCoreAsync(current, CancellationToken.None, force: true);
    }
    finally
    {
      _operationGate.Release();
    }
  }

  public Task HandleAsync(YtmState state, CancellationToken ct)
  {
    if (!string.Equals(state.Source, "ytmusic", StringComparison.Ordinal))
      return Task.CompletedTask;

    var now = _clock.GetUtcNow();
    var pausedSince = SourceSelector.Selection.PauseStart(state, _selection, now);
    return HandleSelectionAsync(new SourceSelector.Selection(state, now, pausedSince, 0), ct);
  }

  internal async Task HandleSelectionAsync(SourceSelector.Selection? selection, CancellationToken ct)
  {
    // Record source loss even when a previous Discord call is still waiting
    // for a reply. The existing activity retains its original idle deadline.
    lock (_statusSync)
      _selection = selection;

    if (selection is not null && !_showInDiscord)
      return;

    await _operationGate.WaitAsync(ct);
    try
    {
      if (selection is not null && CanSend(selection))
        await HandleCoreAsync(selection, ct);
    }
    finally
    {
      _operationGate.Release();
    }
  }

  private bool CanSend(SourceSelector.Selection selection)
    => _showInDiscord && ReferenceEquals(selection, _selection) && selection.IsCurrent(_clock.GetUtcNow(), _settings);

  private async Task HandleCoreAsync(SourceSelector.Selection selection, CancellationToken ct, bool force = false)
  {
    var state = selection.State;
    var sourceChanged = _lastOutput?.SourceId != selection.SourceId;
    if ((_settings.OnlyShowWhenPlaying && !state.IsPlaying) ||
        (state.IsAd && _settings.AdBehavior == AdBehavior.Clear))
    {
      if (_lastOutput is not null || !_lastDiscordWasClear)
        await ClearPresenceAsync(ct);
      return;
    }

    _lastOutput = selection;
    var rawTitle = state.Title ?? "";
    var rawArtist = ResolveArtist(state);
    var songKey = state.IsAd ? "AD" : $"{Clamp(rawTitle, 128)}\u001F{Clamp(rawArtist, 128)}";
    var playStateChanged = _lastIsPlaying is null || _lastIsPlaying.Value != state.IsPlaying;
    var trackChanged = !string.Equals(songKey, _lastSongKey, StringComparison.Ordinal);

    _lastSongKey = songKey;
    _lastIsPlaying = state.IsPlaying;
    var criticalChange = force || sourceChanged || trackChanged || playStateChanged;

    if (state.IsAd)
    {
      if (_settings.AdBehavior == AdBehavior.ShowAdvertisement)
        await TryUpdateAsync(selection, "AD", BuildAdActivity(), criticalChange, ct);
      return;
    }

    if (string.IsNullOrWhiteSpace(rawTitle))
      return;

    var title = Clamp(rawTitle, 128);
    var artist = Clamp(rawArtist, 128);

    var trackUrl = GetBestTrackUrl(state);

    var largeImage = SelectLargeImage(state);
    var timestamps = TryBuildTimestamps(state, selection.LastSeenUtc);
    if (!sourceChanged && !trackChanged)
      timestamps = StabilizeTimestamps(timestamps);
    var activity = BuildActivity(state, title, artist, trackUrl, largeImage, timestamps);

    // Der Key enthält alles, was Discord anzeigt. Normales Abspielen ändert
    // ihn nicht; ein Update folgt bei Track, Wiedergabestatus, Bild,
    // Pausenposition oder Spulen. Das Bild gehört dazu, damit ein
    // nachgereichtes Cover die Presence aktualisiert.
    var key = $"{state.IsPlaying}|{title}|{artist}|{trackUrl}|{largeImage}|{activity.Assets?.LargeText}|{activity.State}|" +
        $"{activity.StatusDisplayType}|{timestamps?.StartUnixSeconds}-{timestamps?.EndUnixSeconds}";

    // Neue Zeitstempel im selben Track heißen Spulen oder ein Hänger beim
    // Abspielen (siehe StabilizeTimestamps). Discords Balken soll sofort
    // folgen, nicht erst nach dem Mindestintervall.
    var seeked = timestamps is not null && _lastSentTimestamps is not null && timestamps != _lastSentTimestamps;

    // Nach einer Pause folgt unter Umständen keine weitere Meldung. Die
    // letzte Position und ein nachgereichtes Cover dürfen nicht verloren gehen.
    await TryUpdateAsync(selection, key, activity, force: criticalChange || seeked || !state.IsPlaying, ct);
  }

  public async Task ClearIfIdleAsync(CancellationToken ct)
  {
    await _operationGate.WaitAsync(ct);
    try
    {
      await ClearIfIdleCoreAsync(ct);
    }
    finally
    {
      _operationGate.Release();
    }
  }

  private async Task ClearIfIdleCoreAsync(CancellationToken ct)
  {
    // Only the background timer retries an unconfirmed clear. Track updates
    // must not hammer Discord while it is unavailable.
    var now = _clock.GetUtcNow();
    lock (_statusSync)
    {
      if (_selection?.IsExpired(now, _settings) == true)
        _selection = null;
    }

    if (_discordClearPending || _lastOutput?.IsExpired(now, _settings) == true)
    {
      await ClearPresenceAsync(ct);
      // A paused source may never send another update. Enabling sharing
      // while offline must still take effect after the pending clear.
      if (!_discordClearPending && _selection is { } latest && CanSend(latest))
        await HandleCoreAsync(latest, ct);
      return;
    }

    if (!_discord.IsReady && _selection is { } current && CanSend(current))
      await HandleCoreAsync(current, ct);
  }

  private async Task ClearPresenceAsync(CancellationToken ct)
  {
    _lastOutput = null;
    _lastPresenceKey = null;
    _lastUpdateUtc = DateTimeOffset.MinValue;
    _lastSongKey = null;
    _lastIsPlaying = null;
    _lastSentTimestamps = null;
    _lastSentActivity = null;

    lock (_statusSync)
      _discordClearPending = true;

    try
    {
      await _discord.EnsureConnectedAsync(ct);
      RecordResult(await _discord.ClearActivityAsync(ct), clear: true);
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      throw;
    }
    catch (Exception ex)
    {
      MarkDiscordError(ex, clear: true);
    }
  }

  private DiscordActivity BuildAdActivity()
    => new(
        Details: "YouTube Music",
        State: PresenceText.Advertisement,
        Timestamps: null,
        Assets: new DiscordAssets(
            LargeImage: _settings.Assets.LargeImageKey,
            LargeText: _settings.Assets.LargeImageText,
            SmallImage: null,
            SmallText: null),
        Buttons: null,
        Type: DiscordActivityType.Listening,
        Name: ActivityName
    );

  private async Task TryUpdateAsync(SourceSelector.Selection selection, string key, DiscordActivity activity, bool force, CancellationToken ct)
  {
    var now = _clock.GetUtcNow();
    var minInterval = TimeSpan.FromSeconds(_settings.MinDiscordUpdateSeconds);

    // Nach einem Verbindungsverlust, etwa bei einem Neustart von Discord, ist
    // die Aktivität dort verschwunden, auch wenn der Key gleich geblieben
    // ist. Bis 1.6.0 holte das der Zeittext nach, der alle paar Sekunden ein
    // Update erzwang.
    var sameActivity = string.Equals(key, _lastPresenceKey, StringComparison.Ordinal);
    var reconnecting = !_discord.IsReady;
    var changed = !sameActivity || reconnecting;

    // Das Mindestintervall gilt innerhalb einer Verbindung. Nach einem
    // Neustart könnte eine Pause sonst vor dem ersten Update ablaufen.
    var allowed = force || reconnecting || _lastPresenceKey is null || (now - _lastUpdateUtc) >= minInterval;

    if (!changed || !allowed)
      return;

    // A newer selection can arrive during the handshake. It must still be
    // sent if it matches the last activity on the previous connection.
    if (reconnecting)
      _lastPresenceKey = null;

    try
    {
      await _discord.EnsureConnectedAsync(ct);

      // Kein CLEAR vor dem SET: SET_ACTIVITY ersetzt die Aktivität von sich
      // aus. Der frühere "Discord Cache Fix" sendete ein Löschen und wartete
      // 200 ms - wirkungslos, solange das Löschen den nicht existierenden
      // Befehl CLEAR_ACTIVITY benutzte. Seit das Löschen tatsächlich
      // funktioniert, würde derselbe Ablauf die Presence bei jedem Track- und
      // Play/Pause-Wechsel kurz verschwinden lassen.
      if (sameActivity && _lastSentActivity is not null)
        activity = _lastSentActivity;

      Task<DiscordCommandResult> send;
      lock (_statusSync)
      {
        if (!CanSend(selection))
          return;
        send = _discord.SetActivityAsync(activity, ct);
      }
      var result = await send;

      // Auch eine abgelehnte oder unbeantwortete Aktivität gilt als gesendet:
      // Dieselbe Aktivität erneut zu schicken, würde nur dasselbe Ergebnis
      // bringen. Die nächste Änderung sendet ohnehin neu.
      _lastPresenceKey = key;
      _lastSentTimestamps = activity.Timestamps;
      _lastSentActivity = activity;
      _lastUpdateUtc = now;

      RecordResult(result, clear: false);
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      throw;
    }
    catch (Exception ex)
    {
      MarkDiscordError(ex, clear: false);
    }
  }

  private DiscordActivity BuildActivity(
      YtmState state,
      string title,
      string artist,
      string trackUrl,
      string largeImage,
      DiscordTimestamps? timestamps)
  {
    var album = NormalizeAlbum(state.Album, title, artist);

    // Über dem Cover verdeckt das Play/Pause-Symbol einen Teil des Bildes.
    // Der Wiedergabestatus steht ohnehin im Statustext; nur zum Logo bleibt
    // das Symbol erhalten.
    var showsAlbumArt = !string.Equals(largeImage, _settings.Assets.LargeImageKey, StringComparison.Ordinal);

    var largeText = string.IsNullOrWhiteSpace(album)
        ? _settings.Assets.LargeImageText
        : $"{album} · {_settings.Assets.LargeImageText}";
    var assets = new DiscordAssets(
        LargeImage: largeImage,
        LargeText: Clamp(largeText, 128),
        SmallImage: showsAlbumArt ? null
            : state.IsPlaying ? _settings.Assets.PlaySmallImageKey : _settings.Assets.PauseSmallImageKey,
        SmallText: showsAlbumArt ? null
            : state.IsPlaying ? PresenceText.Playing : PresenceText.Paused
    );

    // Discord lehnt die *gesamte* Aktivität ab, wenn ein einzelner Button eine
    // ungültige URL trägt - dann erscheint gar keine Presence. Ein fragwürdiger
    // Link darf deshalb höchstens sich selbst kosten, nicht die Anzeige.
    var buttons = new List<DiscordButton>();

    if (IsValidButtonUrl(trackUrl))
    {
      buttons.Add(new DiscordButton(PresenceText.OpenOnYouTubeMusic, trackUrl));
    }
    else if (!string.Equals(trackUrl, _lastRejectedButtonUrl, StringComparison.Ordinal))
    {
      _lastRejectedButtonUrl = trackUrl;
      Logger.Warn("Track button omitted because its URL is invalid.");
    }

    buttons.Add(new DiscordButton("YouTube Music", "https://music.youtube.com/"));

    // Beim Abspielen zeigt Discord aus den Zeitstempeln einen eigenen
    // Fortschrittsbalken mit Zeiten. Eine Zeit im Text wäre doppelt und
    // erzwang früher alle paar Sekunden ein Update. Bei Pause gibt es keinen
    // Balken; dort bleibt die Position im Text.
    string stateLine;
    if (state.IsPlaying)
    {
      stateLine = AppendAlbum(artist, album);
    }
    else
    {
      stateLine = TryGetTimes(state, out var pos, out _)
          ? PresenceText.PausedAt(Fmt(pos), artist)
          : PresenceText.PausedWithoutTime(AppendAlbum(artist, album));
    }

    // Ohne Angabe zeigt Discord in der Statuszeile den Namen der Aktivität
    // ("YouTube Music"); Details ist hier der Songtitel.
    return new DiscordActivity(
        Details: title,
        State: Clamp(stateLine, 128),
        Timestamps: timestamps,
        Assets: assets,
        Buttons: buttons.ToArray(),
        Type: DiscordActivityType.Listening,
        StatusDisplayType: _settings.ShowTrackTitleInStatus ? DiscordStatusDisplayType.Details : null,
        DetailsUrl: GetTitleLinkUrl(trackUrl),
        Name: ActivityName
    );
  }

  /// <summary>
  /// Link hinter dem Songtitel (details_url). Nur ein Track hat einen
  /// sinnvollen Link; eine Suchseite oder die Startseite bleibt ohne.
  ///
  /// Discord lehnt die ganze Aktivität ab, wenn die URL länger als 256 Zeichen
  /// oder ungültig ist. Ein langer Freigabelink wird deshalb auf die Video-ID
  /// gekürzt, statt die Presence zu kosten.
  /// </summary>
  internal static string? GetTitleLinkUrl(string trackUrl)
  {
    if (!TryExtractV(trackUrl, out var v))
      return null;

    if (trackUrl.StartsWith(TrackUrlPrefix, StringComparison.OrdinalIgnoreCase) &&
        trackUrl.Length <= MaxTitleLinkLength &&
        IsValidButtonUrl(trackUrl))
    {
      return trackUrl;
    }

    var shortUrl = TrackUrlPrefix + Uri.EscapeDataString(v);
    return shortUrl.Length <= MaxTitleLinkLength && IsValidButtonUrl(shortUrl) ? shortUrl : null;
  }

  /// <summary>
  /// Cover des Tracks als großes Bild, sonst das App-Logo aus den
  /// Discord-Assets. Ein unbrauchbares Cover kostet nur das Bild, nicht die
  /// Presence.
  /// </summary>
  private string SelectLargeImage(YtmState state)
  {
    var fallback = _settings.Assets.LargeImageKey;
    var url = state.AlbumArtUrl;

    if (!_settings.ShowAlbumArtInDiscord || string.IsNullOrWhiteSpace(url))
      return fallback;

    if (IsDiscordAlbumArtUrl(url))
      return PreferThumbnailWithoutLetterbox(url);

    if (!string.Equals(url, _lastRejectedAlbumArtUrl, StringComparison.Ordinal))
    {
      _lastRejectedAlbumArtUrl = url;
      Logger.Info($"Album art not used for Discord (URL length {url.Length}). Using the default image.");
    }

    return fallback;
  }

  /// <summary>
  /// Prüft, ob eine Cover-URL an Discord gehen darf: HTTPS, ohne Leer- oder
  /// Steuerzeichen, innerhalb von Discords Längenlimit und von einem der
  /// Bild-Hosts, die YouTube Music für Cover benutzt. Andere URLs aus der
  /// Seite sollen Discord nicht zum Abruf beliebiger Adressen veranlassen.
  /// </summary>
  internal static bool IsDiscordAlbumArtUrl(string? url)
  {
    if (string.IsNullOrWhiteSpace(url) ||
        url.Length > MaxLargeImageLength ||
        url.Length == LegacyTruncatedUrlLength)
    {
      return false;
    }

    return IsYouTubeImageUrl(url);
  }

  /// <summary>
  /// Prüft eine Cover-URL ohne Discords Längenlimit: HTTPS auf Port 443, ohne
  /// Userinfo, Leer- oder Steuerzeichen und von einem YouTube-Music-Bild-Host.
  /// </summary>
  internal static bool IsYouTubeImageUrl(string? url)
  {
    if (string.IsNullOrWhiteSpace(url))
      return false;

    foreach (var c in url)
    {
      if (char.IsWhiteSpace(c) || char.IsControl(c))
        return false;
    }

    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
        !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
        !uri.IsDefaultPort ||
        !string.IsNullOrEmpty(uri.UserInfo))
    {
      return false;
    }

    return IsAlbumArtHost(uri.Host);
  }

  /// <summary>
  /// Bei Musikvideos liefert YouTube Music ein Video-Vorschaubild statt eines
  /// Covers. Die 4:3-Varianten (default, hqdefault, sddefault) enthalten bei
  /// 16:9-Videos schwarze Balken oben und unten, die in Discords quadratischem
  /// Bildfeld auffallen. mqdefault zeigt dasselbe Bild in 16:9 ohne Balken und
  /// existiert für jedes Video. Größere 16:9-Varianten wie maxresdefault
  /// fehlen bei manchen Videos; Discord zeigt dann gar kein Bild.
  /// </summary>
  internal static string PreferThumbnailWithoutLetterbox(string url)
  {
    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
        !string.Equals(uri.Host, "i.ytimg.com", StringComparison.OrdinalIgnoreCase))
    {
      return url;
    }

    // Erwartet /vi/<id>/<name>.jpg oder /vi_webp/<id>/<name>.webp. Die
    // Query (sqp, rs) gehört zur jeweiligen Variante und entfällt.
    var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
    if (segments.Length != 3 || segments[0] is not ("vi" or "vi_webp"))
      return url;

    var videoId = segments[1];
    var variant = Path.GetFileNameWithoutExtension(segments[2]);
    if (!IsVideoId(videoId) || variant is not ("default" or "hqdefault" or "sddefault"))
      return url;

    return $"https://i.ytimg.com/vi/{videoId}/mqdefault.jpg";
  }

  internal static bool IsVideoId(string value)
      => value.Length == 11 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

  private static bool IsAlbumArtHost(string host)
  {
    // ytimg.com und ggpht.com liefern ausschließlich YouTube-Bilder.
    if (host.EndsWith(".ytimg.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".ggpht.com", StringComparison.OrdinalIgnoreCase))
    {
      return true;
    }

    // googleusercontent.com hostet auch beliebige Nutzerinhalte (etwa Drive).
    // Cover liegen auf den nummerierten Bild-Hosts lhN und ytN.
    const string googleUserContent = ".googleusercontent.com";
    if (!host.EndsWith(googleUserContent, StringComparison.OrdinalIgnoreCase))
      return false;

    var label = host[..^googleUserContent.Length];
    return IsNumberedLabel(label, "lh") || IsNumberedLabel(label, "yt");
  }

  private static bool IsNumberedLabel(string label, string prefix)
  {
    if (!label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
      return false;

    var number = label[prefix.Length..];
    return number.Length is >= 1 and <= 2 && number.All(char.IsAsciiDigit);
  }

  private static bool TryGetTimes(YtmState state, out double pos, out double dur)
  {
    pos = 0;
    dur = 0;

    if (state.PositionSeconds is not double p || state.DurationSeconds is not double d)
      return false;

    if (!double.IsFinite(p) || !double.IsFinite(d))
      return false;

    if (d <= 0 || p < 0 || p >= TimeSpan.MaxValue.TotalSeconds)
      return false;

    // clamp p to [0..d] (YT kann manchmal kurz drüber liegen)
    if (p > d) p = d;

    pos = p;
    dur = d;
    return true;
  }

  /// <summary>
  /// Behält die zuletzt gesendeten Zeitstempel, solange die neuen nur im
  /// Rahmen der Messungenauigkeit abweichen. So bleibt der Key bei normaler
  /// Wiedergabe gleich; erst Spulen, ein Hänger oder ein neuer Track ergibt
  /// neue Zeitstempel und damit ein Update.
  /// </summary>
  private DiscordTimestamps? StabilizeTimestamps(DiscordTimestamps? current)
  {
    var previous = _lastSentTimestamps;
    if (current is null || previous is null)
      return current;

    return IsWithinSeekTolerance(current.StartUnixSeconds, previous.StartUnixSeconds) &&
           IsWithinSeekTolerance(current.EndUnixSeconds, previous.EndUnixSeconds)
        ? previous
        : current;
  }

  private static bool IsWithinSeekTolerance(long? current, long? previous)
      => current is long a && previous is long b && Math.Abs(a - b) <= SeekToleranceSeconds;

  private static string Fmt(double seconds)
  {
    if (!double.IsFinite(seconds) || seconds < 0) return "0:00";
    var ts = TimeSpan.FromSeconds(seconds);
    return ts.TotalHours >= 1
        ? $"{(long)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
        : $"{ts.Minutes}:{ts.Seconds:D2}";
  }

  private static DiscordTimestamps? TryBuildTimestamps(YtmState state, DateTimeOffset observed)
  {
    if (!state.IsPlaying)
      return null;

    if (state.PositionSeconds is not double pos || state.DurationSeconds is not double dur)
      return null;

    if (!double.IsFinite(pos) || !double.IsFinite(dur))
      return null;

    if (dur <= 0 || pos < 0 || pos > dur ||
        pos >= (observed - DateTimeOffset.MinValue).TotalSeconds ||
        dur - pos >= (DateTimeOffset.MaxValue - observed).TotalSeconds)
      return null;

    var start = observed - TimeSpan.FromSeconds(pos);
    var end = start + TimeSpan.FromSeconds(dur);

    return new DiscordTimestamps(start.ToUnixTimeSeconds(), end.ToUnixTimeSeconds());
  }

  private static string GetBestTrackUrl(YtmState state)
  {
    var candidate =
        !string.IsNullOrWhiteSpace(state.ShareUrl) ? state.ShareUrl!.Trim() :
        !string.IsNullOrWhiteSpace(state.Url) ? state.Url.Trim() :
        "";

    if (candidate.StartsWith(TrackUrlPrefix, StringComparison.OrdinalIgnoreCase))
      return candidate;

    if (TryExtractV(candidate, out var v))
      return TrackUrlPrefix + Uri.EscapeDataString(v);

    if (TryNormalizeMusicUrl(candidate, out var musicUrl))
      return musicUrl;

    return "https://music.youtube.com/";
  }

  /// <summary>
  /// Prüft, ob eine URL als Discord-Button taugt.
  ///
  /// <see cref="Uri.TryCreate(string, UriKind, out Uri)"/> allein reicht nicht:
  /// Die Methode akzeptiert auch Zeichenketten mit Leerzeichen. Discord
  /// verlangt eine bereits korrekt kodierte URI und weist sonst die komplette
  /// Aktivität ab ("url must be a valid uri").
  /// </summary>
  internal static bool IsValidButtonUrl(string? url)
  {
    if (string.IsNullOrWhiteSpace(url) || url.Length > 512)
      return false;

    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
      return false;

    if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
    {
      return false;
    }

    foreach (var c in url)
    {
      if (char.IsWhiteSpace(c) || char.IsControl(c))
        return false;
    }

    return true;
  }

  private static bool TryNormalizeMusicUrl(string candidate, out string url)
  {
    url = "";
    if (string.IsNullOrWhiteSpace(candidate)) return false;

    try
    {
      var uri = new Uri(candidate, UriKind.Absolute);
      if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        return false;

      if (!string.Equals(uri.Host, "music.youtube.com", StringComparison.OrdinalIgnoreCase))
        return false;

      // AbsoluteUri behaelt die Prozent-Kodierung; ToString() wuerde sie
      // aufloesen und damit eine ungueltige URI erzeugen.
      url = uri.AbsoluteUri;
      return true;
    }
    catch
    {
      return false;
    }
  }

  private static bool TryExtractV(string url, out string v)
  {
    v = "";
    if (string.IsNullOrWhiteSpace(url)) return false;

    try
    {
      var u = new Uri(url);
      var query = u.Query.TrimStart('?');
      if (string.IsNullOrWhiteSpace(query)) return false;

      foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
      {
        var kv = part.Split('=', 2);
        if (kv.Length != 2) continue;

        var key = Uri.UnescapeDataString(kv[0]);
        if (!string.Equals(key, "v", StringComparison.OrdinalIgnoreCase))
          continue;

        v = Uri.UnescapeDataString(kv[1]);
        return !string.IsNullOrWhiteSpace(v);
      }

      return false;
    }
    catch
    {
      return false;
    }
  }

  internal static string Clamp(string s, int max)
  {
    s = s.Trim();
    if (s.Length <= max)
      return s;
    if (max > 0 && char.IsHighSurrogate(s[max - 1]))
      max--;
    return s[..max].TrimEnd();
  }

  private static string ResolveArtist(YtmState state)
  {
    if (!string.IsNullOrWhiteSpace(state.Artist))
      return state.Artist;

    if (!string.IsNullOrWhiteSpace(state.Album))
      return state.Album;

    return "YouTube Music";
  }

  private static string NormalizeAlbum(string? value, string title, string artist)
  {
    if (string.IsNullOrWhiteSpace(value))
      return "";

    var album = Clamp(value, 128);
    if (string.Equals(album, title, StringComparison.OrdinalIgnoreCase))
      return "";

    if (string.Equals(album, artist, StringComparison.OrdinalIgnoreCase))
      return "";

    return album;
  }

  private static string AppendAlbum(string artist, string album)
      => string.IsNullOrWhiteSpace(album) ? artist : $"{artist} · {album}";

  // Erst Discords Antwort entscheidet über den Status, nicht das Schreiben
  // des Befehls.
  private void RecordResult(DiscordCommandResult result, bool clear)
  {
    lock (_statusSync)
    {
      _discordOk = result.Outcome == DiscordCommandOutcome.Accepted;
      _lastDiscordWasClear = clear;
      _discordClearPending = !_discordOk && (clear || _discordClearPending);
      _lastDiscordOutcome = result.Outcome;
      _discordNotRunning = false;
      if (_discordOk)
        _lastDiscordOkUtc = _clock.GetUtcNow();
      _lastDiscordError = result.Outcome switch
      {
        DiscordCommandOutcome.Accepted => null,
        DiscordCommandOutcome.Rejected => DescribeRejection(result),
        _ => "Discord did not answer."
      };
    }
  }

  private static string DescribeRejection(DiscordCommandResult result)
  {
    var message = string.IsNullOrWhiteSpace(result.ErrorMessage) ? "no reason given" : result.ErrorMessage;
    return result.ErrorCode is int code ? $"{message} (code {code})" : message;
  }

  private void MarkDiscordError(Exception ex, bool clear)
  {
    lock (_statusSync)
    {
      _lastDiscordWasClear = clear;
      _discordOk = false;
      _lastDiscordError = ex.Message;
      _lastDiscordOutcome = null;
      _discordNotRunning = ex is DiscordUnavailableException;
    }
  }
}
