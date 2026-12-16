namespace YTMPresence.Core;

/// <summary>
/// Wählt unter mehreren Extension-Verbindungen genau eine Quelle aus.
///
/// Die Extension wählt in jedem Browserprofil einen Tab aus. Hier wird
/// entschieden, welches Profil die Wiedergabedaten für Discord liefert.
///
/// Die Regel ist dieselbe wie in der Extension: Eine spielende Quelle behält
/// die Auswahl. Pausiert sie, übernimmt eine andere, die gerade spielt. Spielt
/// keine, bleibt die bisherige ausgewählt. Fällt die ausgewählte weg, übernimmt
/// zuerst eine spielende, sonst die zuletzt spielende.
///
/// Nicht threadsicher: Der Aufrufer serialisiert.
/// </summary>
internal sealed class SourceSelector(AppSettings? settings = null)
{
  /// <summary>
  /// Eine spielende Quelle meldet sich etwa jede Sekunde. Bleibt sie länger
  /// still, zählt ihr letzter Zustand nicht mehr als "spielt gerade".
  /// </summary>
  internal static readonly TimeSpan PlayingFreshness = TimeSpan.FromSeconds(15);

  private readonly AppSettings _settings = settings ?? new AppSettings();
  private readonly Dictionary<int, Selection> _sources = new();

  internal sealed record Selection(
    YtmState State,
    DateTimeOffset LastSeenUtc,
    DateTimeOffset? PausedSinceUtc,
    int SourceId,
    string? Label = null,
    string? ExtensionVersion = null,
    DateTimeOffset? LastPlayingUtc = null)
  {
    public static DateTimeOffset? PauseStart(YtmState state, Selection? previous, DateTimeOffset observed)
    {
      if (state.IsPlaying || state.IsAd)
        return null;

      return previous?.PausedSinceUtc is { } paused &&
          previous.State.Title == state.Title && previous.State.Artist == state.Artist
          ? paused
          : observed;
    }

    public bool IsExpired(DateTimeOffset now, AppSettings settings)
      => now - LastSeenUtc >= TimeSpan.FromSeconds(settings.IdleClearSeconds) ||
         (PausedSinceUtc is { } paused && now - paused >= TimeSpan.FromSeconds(settings.PausedClearSeconds));

    public bool IsCurrent(DateTimeOffset now, AppSettings settings)
      => !IsExpired(now, settings) && (!State.IsPlaying || now - LastSeenUtc <= PlayingFreshness);
  }

  public int? SelectedId { get; private set; }

  public Selection? Selected => SelectedId is int id ? _sources.GetValueOrDefault(id) : null;

  public string? SelectedLabel => Selected?.Label;

  /// <summary>Version der ausgewählten Extension, sofern sie eine meldet.</summary>
  public string? SelectedExtensionVersion => Selected?.ExtensionVersion;

  /// <summary>
  /// Nimmt den Zustand einer Quelle auf. Liefert den Zustand, der jetzt
  /// gelten soll, oder null, wenn eine andere Quelle ausgewählt bleibt.
  /// </summary>
  public YtmState? Update(int sourceId, string label, YtmState state, DateTimeOffset now, string? extensionVersion = null)
  {
    _sources.TryGetValue(sourceId, out var previous);
    // Reconnects can replay cached tab data. Missing timestamps are valid on
    // older peers. A future timestamp must never extend the local deadline.
    var observed = state.TimestampUnixMs > 0 && state.TimestampUnixMs < now.ToUnixTimeMilliseconds()
        ? DateTimeOffset.FromUnixTimeMilliseconds(state.TimestampUnixMs)
        : now;
    if (state.IsPlaying && previous?.LastPlayingUtc is { } lastPlaying && observed < lastPlaying)
      return null;

    // The extension sends its cached paused tab when a playing tab closes.
    // That pause can predate the playing tab's last message on this socket.
    // Keep its original deadline and the last playback time for late messages.
    if (previous is not null && observed < previous.LastSeenUtc &&
        (state.IsPlaying || state.IsAd || !previous.State.IsPlaying ||
         (previous.State.Title == state.Title && previous.State.Artist == state.Artist)))
      return null;

    var pausedSince = Selection.PauseStart(state, previous, observed);
    var entry = new Selection(state, observed, pausedSince, sourceId, label,
        extensionVersion ?? previous?.ExtensionVersion, state.IsPlaying ? observed : previous?.LastPlayingUtc);
    if (!entry.IsCurrent(now, _settings))
      return null;

    _sources[sourceId] = entry;

    if (SelectedId is not int selectedId || !_sources.TryGetValue(selectedId, out var selected))
    {
      SelectedId = sourceId;
      return state;
    }

    if (selectedId == sourceId)
    {
      if (state.IsPlaying)
        return state;

      // Die ausgewählte Quelle pausiert. Spielt eine andere gerade, übernimmt sie.
      if (FindPlaying(now, except: sourceId) is int playingId)
      {
        SelectedId = playingId;
        return _sources[playingId].State;
      }

      return state;
    }

    if (!selected.IsCurrent(now, _settings) || (state.IsPlaying && !selected.State.IsPlaying))
    {
      SelectedId = sourceId;
      return state;
    }

    return null;
  }

  /// <summary>
  /// Entfernt eine Quelle. War sie ausgewählt, liefert die Methode den Zustand
  /// der neuen Auswahl, sonst null.
  /// </summary>
  public YtmState? Remove(int sourceId, DateTimeOffset now)
  {
    if (!_sources.Remove(sourceId) || SelectedId != sourceId)
      return null;

    SelectedId = FindPlaying(now, except: null) ?? FindMostRecentlyPlayed(now);
    return SelectedId is int id ? _sources[id].State : null;
  }

  private int? FindPlaying(DateTimeOffset now, int? except)
    => _sources
        .Where(pair => pair.Key != except && pair.Value.State.IsPlaying && pair.Value.IsCurrent(now, _settings))
        .OrderByDescending(pair => pair.Value.LastSeenUtc)
        .ThenBy(pair => pair.Key)
        .Select(pair => (int?)pair.Key)
        .FirstOrDefault();

  private int? FindMostRecentlyPlayed(DateTimeOffset now)
    => _sources
        .Where(pair => !pair.Value.State.IsPlaying && pair.Value.IsCurrent(now, _settings))
        .OrderByDescending(pair => pair.Value.LastPlayingUtc ?? DateTimeOffset.MinValue)
        .ThenByDescending(pair => pair.Value.LastSeenUtc)
        .ThenBy(pair => pair.Key)
        .Select(pair => (int?)pair.Key)
        .FirstOrDefault();

  /// <summary>
  /// Kurze Bezeichnung für Diagnose und Log, etwa "Edge 155 #3". Chrome und
  /// Edge teilen sich die Extension-ID aus dem Chrome Web Store; unterscheiden
  /// lassen sie sich nur am User-Agent der Verbindung.
  /// </summary>
  internal static string DescribeSource(string? userAgent, int connectionId)
  {
    var browser =
        FindBrowser(userAgent, "Edg/", "Edge") ??
        FindBrowser(userAgent, "OPR/", "Opera") ??
        FindBrowser(userAgent, "Firefox/", "Firefox") ??
        FindBrowser(userAgent, "Chrome/", "Chrome") ??
        "Unknown browser";

    return $"{browser} #{connectionId}";
  }

  private static string? FindBrowser(string? userAgent, string token, string name)
  {
    if (string.IsNullOrEmpty(userAgent))
      return null;

    var index = userAgent.IndexOf(token, StringComparison.Ordinal);
    if (index < 0)
      return null;

    var start = index + token.Length;
    var end = start;
    while (end < userAgent.Length && char.IsAsciiDigit(userAgent[end]))
      end++;

    return end > start ? $"{name} {userAgent[start..end]}" : name;
  }
}
