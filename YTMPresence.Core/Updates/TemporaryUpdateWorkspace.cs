namespace YTMPresence.Core.Updates;

/// <summary>
/// Eindeutiges temporäres Arbeitsverzeichnis für genau einen Updateversuch.
/// Parallele Versuche erhalten getrennte Verzeichnisse und können sich nicht
/// gegenseitig überschreiben. <see cref="Dispose"/> räumt bestmöglich auf,
/// ohne einen ursprünglichen Fehler zu verdecken.
/// </summary>
public sealed class TemporaryUpdateWorkspace : IDisposable
{
  private const string LaunchSuffix = ".launched";
  private static readonly TimeSpan OrphanAge = TimeSpan.FromDays(2);

  private TemporaryUpdateWorkspace(string directory)
  {
    Directory = directory;
  }

  public string Directory { get; }

  /// <summary>
  /// True, wenn die Dateien beim Dispose erhalten bleiben sollen
  /// (Download-only-Ergebnis oder gestartetes Setup).
  /// </summary>
  public bool KeepFiles { get; set; }

  public static string GetDefaultRoot()
    => Path.Combine(Path.GetTempPath(), "YTMPresence", "updates");

  public static TemporaryUpdateWorkspace Create(string? rootDirectory = null)
  {
    var root = Path.GetFullPath(string.IsNullOrWhiteSpace(rootDirectory) ? GetDefaultRoot() : rootDirectory);

    for (var attempt = 0; attempt < 5; attempt++)
    {
      var candidate = Path.Combine(root, Path.GetRandomFileName());
      if (System.IO.Directory.Exists(candidate) || File.Exists(candidate))
        continue;

      System.IO.Directory.CreateDirectory(candidate);
      return new TemporaryUpdateWorkspace(candidate);
    }

    throw new UpdateDownloadException("Could not create a unique temporary update directory.");
  }

  internal void MarkSetupStarted(string fileName)
  {
    // Das Setup läuft noch, wenn die bisherige App ihren Download freigibt.
    // Nur ein erfolgreicher Prozessstart hinterlässt diese leere Markierung.
    KeepFiles = true;
    try
    {
      using var marker = new FileStream(
        Path.Combine(Directory, fileName + LaunchSuffix), FileMode.CreateNew, FileAccess.Write);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      // Das Setup ist bereits gestartet. Die altersbasierte Bereinigung bleibt aktiv.
      Logger.Warn($"Could not mark the running setup for cleanup ({ex.GetType().Name}).");
    }
  }

  public void Dispose()
  {
    if (KeepFiles)
      return;

    try
    {
      if (System.IO.Directory.Exists(Directory))
        System.IO.Directory.Delete(Directory, recursive: true);
    }
    catch (Exception ex)
    {
      // Nur protokollieren: Cleanup darf den eigentlichen Fehler nicht verdecken.
      Logger.Warn($"Could not delete temporary update directory ({ex.GetType().Name}).");
    }
  }

  /// <summary>
  /// Beim Neustart kann Inno Setup die Datei noch kurz sperren. Nur die zu Beginn
  /// gefundenen Markierungen werden erneut geprüft, keine späteren Downloads.
  /// </summary>
  public static async Task TryCleanupOnStartupAsync(string? rootDirectory = null)
  {
    var pending = new List<string>();
    CleanupOrphans(rootDirectory, OrphanAge, pending);
    pending.RemoveAll(TryRemoveLaunchedSetup);
    for (var delay = 250; pending.Count != 0 && delay <= 8000; delay *= 2)
    {
      await Task.Delay(delay).ConfigureAwait(false);
      pending.RemoveAll(TryRemoveLaunchedSetup);
    }

    if (pending.Count != 0)
      Logger.Info("Setup cleanup deferred until the next start.");
  }

  /// <summary>
  /// Entfernt verwaiste Update-Verzeichnisse nach einem Absturz.
  /// </summary>
  public static void TryCleanupStale(string? rootDirectory = null, TimeSpan? maxAge = null)
    => CleanupOrphans(rootDirectory, maxAge ?? OrphanAge, pending: null);

  private static void CleanupOrphans(string? rootDirectory, TimeSpan maxAge, List<string>? pending)
  {
    var cutoff = DateTime.UtcNow - maxAge;

    try
    {
      var root = new DirectoryInfo(string.IsNullOrWhiteSpace(rootDirectory) ? GetDefaultRoot() : rootDirectory);
      if (IsLink(root.Parent) || !root.Exists || IsLink(root))
        return;

      foreach (var directory in root.EnumerateDirectories())
      {
        try
        {
          if (IsLink(directory))
            continue;

          if (pending is not null)
          {
            var before = pending.Count;
            foreach (var marker in directory.EnumerateFiles("YTMPresence-*-win-x64-setup.exe" + LaunchSuffix))
              if (!IsLink(marker) && marker.Length == 0)
                pending.Add(marker.FullName);

            if (pending.Count != before)
              continue;
          }

          if (directory.LastWriteTimeUtc <= cutoff)
            directory.Delete(recursive: true);
        }
        catch (Exception ex)
        {
          Logger.Warn($"Could not clean up an orphaned update directory ({ex.GetType().Name}).");
        }
      }
    }
    catch (Exception ex)
    {
      Logger.Warn($"Cleanup of stale update directories failed ({ex.GetType().Name}).");
    }
  }

  private static bool IsLink(FileSystemInfo? item)
    => item is not null && (item.Attributes & FileAttributes.ReparsePoint) != 0;

  private static bool TryRemoveLaunchedSetup(string markerPath)
  {
    try
    {
      var marker = new FileInfo(markerPath);
      var directory = marker.Directory!;
      var setup = new FileInfo(markerPath[..^LaunchSuffix.Length]);
      if (IsLink(directory.Parent?.Parent) || IsLink(directory.Parent) || IsLink(directory) ||
          !marker.Exists || IsLink(marker) || marker.Length != 0 || (setup.Exists && IsLink(setup)))
        return true;

      // Die Markierung bleibt bis zum erfolgreichen Löschen bestehen. Keine
      // fremden Dateien oder Unterordner eines frischen Verzeichnisses entfernen.
      setup.Delete();
      marker.Delete();
      if (!directory.EnumerateFileSystemInfos().Any())
        directory.Delete();
      return true;
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      return false;
    }
  }
}
