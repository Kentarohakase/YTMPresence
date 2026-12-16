using System.IO.Compression;
using System.Text;

namespace YTMPresence.Core;

/// <summary>
/// Copy and ZIP share this allowlist. Settings, socket labels and Discord errors
/// can contain arbitrary text and must never be serialized into the report.
/// </summary>
public sealed class DiagnosticReport
{
  public string Text { get; }

  private DiagnosticReport(string text) => Text = text;

  public static DiagnosticReport Capture(CompanionStatus? status, AppSettings settings, DateTimeOffset now)
  {
    string Age(DateTimeOffset? timestamp) => timestamp is { } time
        ? $"{Math.Max(0L, (long)(now - time).TotalSeconds)}s ago"
        : "never";

    var report = new StringBuilder();
    report.AppendLine("YTMPresence diagnostics");
    report.AppendLine($"Version: {typeof(DiagnosticReport).Assembly.GetName().Version?.ToString(3)}");
    report.AppendLine($"Show in Discord: {settings.ShowInDiscord}");
    report.AppendLine($"Check for updates on startup: {settings.CheckForUpdatesOnStartup}");
    report.AppendLine($"Last successful update check: {Age(settings.LastSuccessfulUpdateCheckUtc)}");
    if (status is null)
    {
      report.AppendLine("Server: no data");
      return new(report.ToString());
    }

    report.AppendLine($"Server: {(status.IsRunning ? "running" : "stopped")}");
    report.AppendLine($"Authenticated connections: {status.ConnectedClients}");
    report.AppendLine($"Selected browser: {Browser(status.SelectedSource)}");
    var version = CompanionServer.NormalizeExtensionVersion(status.SelectedExtensionVersion);
    report.AppendLine($"Extension version: {(Version.TryParse(version, out var parsed) ? parsed.ToString() : "not reported")}");
    report.AppendLine($"Current track data: {status.HasCurrentTrack}");
    report.AppendLine($"Last track update: {Age(status.LastMessageUtc)}");
    report.AppendLine($"Last Discord result: {DiscordResult(status)}");
    report.AppendLine($"Clear pending: {status.DiscordClearPending}");
    report.AppendLine($"Last successful Discord command: {Age(status.LastDiscordOkUtc)}");
    report.AppendLine($"Authentication failures: {status.UnauthorizedMessages}");
    report.AppendLine($"Last authentication failure: {Age(status.LastUnauthorizedUtc)}");
    return new(report.ToString());
  }

  private static string Browser(string? label) => label?.Split(' ', 2)[0] switch
  {
    null => "none",
    "Chrome" => "Chrome",
    "Edge" => "Edge",
    "Firefox" => "Firefox",
    "Opera" => "Opera",
    _ => "unknown"
  };

  private static string DiscordResult(CompanionStatus status) => status switch
  {
    { DiscordNotRunning: true } => "not running",
    { LastDiscordOutcome: DiscordCommandOutcome.Rejected } => "rejected",
    { LastDiscordOutcome: DiscordCommandOutcome.NoReply } => "no reply",
    { DiscordOk: true, LastDiscordWasClear: true } => "clear accepted",
    { DiscordOk: true } => "activity accepted",
    { LastDiscordError: not null } => "connection error",
    _ => "no response yet"
  };

  public string SaveZip(string directory)
  {
    Directory.CreateDirectory(directory);
    var filename = FormattableString.Invariant($"YTMPresence-diagnostics-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.zip");
    var path = Path.Combine(directory, filename);
    using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
    using var writer = new StreamWriter(archive.CreateEntry("diagnostics.txt").Open());
    writer.Write(Text);
    return path;
  }
}
