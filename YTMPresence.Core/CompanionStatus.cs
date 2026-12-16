namespace YTMPresence.Core;

public sealed record CompanionStatus(
    bool IsRunning,
    int ConnectedClients,
    DateTimeOffset? LastMessageUtc,
    string? LastTitle,
    string? LastArtist,
    string? LastAlbum,
    string? LastAlbumArtUrl,
    string? LastTrackUrl,
    bool? LastIsPlaying,
    double? LastPositionSeconds,
    double? LastDurationSeconds,
    int UnauthorizedMessages,
    DateTimeOffset? LastUnauthorizedUtc,
    bool DiscordOk,
    string? LastDiscordError,
    DateTimeOffset? LastDiscordOkUtc,
    DiscordCommandOutcome? LastDiscordOutcome = null,
    string? SelectedSource = null,
    bool DiscordNotRunning = false,
    string? SelectedExtensionVersion = null,
    bool HasCurrentTrack = false,
    bool IsAd = false,
    bool DiscordClearPending = false,
    bool LastDiscordWasClear = false,
    string? SongLink = null
);
