namespace YTMPresence.Core;

/// <summary>
/// Only supplied values participate in a save. An open form can also pass its
/// original values so untouched controls leave more recent tray changes alone.
/// </summary>
public sealed class SettingsChanges
{
  public string? ListenHost { get; init; }
  public int? ListenPort { get; init; }
  public string? WebSocketPath { get; init; }
  public string? SecurityToken { get; init; }
  public string? DiscordClientId { get; init; }
  public int? MinDiscordUpdateSeconds { get; init; }
  public int? IdleClearSeconds { get; init; }
  public int? PausedClearSeconds { get; init; }
  public bool? OnlyShowWhenPlaying { get; init; }
  public bool? ShowAlbumArtInDiscord { get; init; }
  public bool? ShowTrackTitleInStatus { get; init; }
  public AdBehavior? AdBehavior { get; init; }
  public bool? ShowInDiscord { get; init; }
  public bool? HasSeenOnboarding { get; init; }
  public DateTimeOffset? LastSuccessfulUpdateCheckUtc { get; init; }

  public static SettingsChanges Capture(AppSettings settings) => new()
  {
    ListenHost = settings.ListenHost,
    ListenPort = settings.ListenPort,
    WebSocketPath = settings.WebSocketPath,
    SecurityToken = settings.SecurityToken,
    DiscordClientId = settings.DiscordClientId,
    MinDiscordUpdateSeconds = settings.MinDiscordUpdateSeconds,
    IdleClearSeconds = settings.IdleClearSeconds,
    PausedClearSeconds = settings.PausedClearSeconds,
    OnlyShowWhenPlaying = settings.OnlyShowWhenPlaying,
    ShowAlbumArtInDiscord = settings.ShowAlbumArtInDiscord,
    ShowTrackTitleInStatus = settings.ShowTrackTitleInStatus,
    AdBehavior = settings.AdBehavior,
    ShowInDiscord = settings.ShowInDiscord,
    HasSeenOnboarding = settings.HasSeenOnboarding,
    LastSuccessfulUpdateCheckUtc = settings.LastSuccessfulUpdateCheckUtc,
  };

  internal void ApplyTo(AppSettings settings, SettingsChanges? original = null)
  {
    if (ListenHost is { } host && host != original?.ListenHost)
      settings.ListenHost = host;
    if (ListenPort is { } port && port != original?.ListenPort)
      settings.ListenPort = port;
    if (WebSocketPath is { } path && path != original?.WebSocketPath)
      settings.WebSocketPath = path;
    if (SecurityToken is { } token && token != original?.SecurityToken)
      settings.SecurityToken = token;
    if (DiscordClientId is { } clientId && clientId != original?.DiscordClientId)
      settings.DiscordClientId = clientId;
    if (MinDiscordUpdateSeconds is { } interval && interval != original?.MinDiscordUpdateSeconds)
      settings.MinDiscordUpdateSeconds = interval;
    if (IdleClearSeconds is { } idle && idle != original?.IdleClearSeconds)
      settings.IdleClearSeconds = idle;
    if (PausedClearSeconds is { } paused && paused != original?.PausedClearSeconds)
      settings.PausedClearSeconds = paused;
    if (OnlyShowWhenPlaying is { } playingOnly && playingOnly != original?.OnlyShowWhenPlaying)
      settings.OnlyShowWhenPlaying = playingOnly;
    if (ShowAlbumArtInDiscord is { } art && art != original?.ShowAlbumArtInDiscord)
      settings.ShowAlbumArtInDiscord = art;
    if (ShowTrackTitleInStatus is { } title && title != original?.ShowTrackTitleInStatus)
      settings.ShowTrackTitleInStatus = title;
    if (AdBehavior is { } ads && ads != original?.AdBehavior)
      settings.AdBehavior = ads;
    if (ShowInDiscord is { } show && show != original?.ShowInDiscord)
      settings.ShowInDiscord = show;
    if (HasSeenOnboarding is { } seen && seen != original?.HasSeenOnboarding)
      settings.HasSeenOnboarding = seen;
    if (LastSuccessfulUpdateCheckUtc is { } checkedAt && checkedAt != original?.LastSuccessfulUpdateCheckUtc)
      settings.LastSuccessfulUpdateCheckUtc = checkedAt;
  }
}
