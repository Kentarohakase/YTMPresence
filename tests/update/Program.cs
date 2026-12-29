using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;
using YTMPresence.Core;
using YTMPresence.Core.Updates;

const string start = "1.6.99";
const string silent = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-";
var input = Directory.GetParent(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!.FullName;
var sandbox = Environment.UserName.Equals("WDAGUtilityAccount", StringComparison.OrdinalIgnoreCase)
    && input.Equals(@"C:\YtmQA", StringComparison.OrdinalIgnoreCase);
var runner = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true"
    && Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted";
if ((!sandbox && !runner) || args.Length != 1 || !Guid.TryParseExact(args[0], "N", out _))
  throw new InvalidOperationException("Run scripts/test-signed-update.ps1 in a fresh test environment.");

var output = sandbox ? @"C:\YtmResult" : Path.Combine(input, "..", "result");
var install = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "YTMPresence");
var exe = Path.Combine(install, "app", "YTMPresence.exe");
var settingsFile = SettingsStore.GetDefaultSettingsPath();
var updates = TemporaryUpdateWorkspace.GetDefaultRoot();
var stage = "preflight";
try
{
  Report("running");
  var test = JsonSerializer.Deserialize<Fixture>(File.ReadAllText(Path.Combine(input, "checks.json")))!;
  var setupName = $"YTMPresence-{test.Version}-win-x64-setup.exe";
  var first = Path.Combine(input, "start.exe");
  Check(test.Run == args[0] && !Directory.Exists(install) && !File.Exists(settingsFile)
      && !Process.GetProcessesByName("YTMPresence").Any()
      && (!Directory.Exists(updates) || !Directory.EnumerateFileSystemEntries(updates).Any()), "A fresh profile is required.");
  Check(Hash(first) == test.StartSetup && Hash(Path.Combine(input, setupName)) == test.TargetSetup, "Fixture mismatch.");
  using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(test.Interactive ? 15 : 6));
  var ct = timeout.Token;

  Stage("install");
  using (var installer = Start(first, silent))
    await CheckExit(installer, ct);
  CheckVersion(start, test.StartCore);

  await using var feed = TestFeed.Create(input, test.Version, setupName);
  await feed.StartAsync(ct);
  var origin = feed.Urls.Single();
  var settings = new AppSettings
  {
    HasSeenOnboarding = true, CheckForUpdatesOnStartup = false, ListenPort = 17379,
    SecurityToken = Guid.NewGuid().ToString("N"), ShowInDiscord = false,
    UpdateApiUrl = $"{origin}/valid/releases/latest", AllowLoopbackUpdateSource = true
  };
  SettingsStore.Save(settingsFile, settings);
  using var before = Start(exe);
  await CheckHealth(before, ct);

  using var service = new UpdateDownloadService(new() { UrlValidator = UpdateUrlValidator.ForSettings(settings) });
  string[] cases = ["manifest", "signature", "installer"];
  for (int i = 0; i < cases.Length; ++i)
  {
    Stage($"reject-{cases[i]}");
    var altered = new AppSettings { AllowLoopbackUpdateSource = true, UpdateApiUrl = $"{origin}/changed-{i}/releases/latest" };
    var candidate = await FindUpdate(altered);
    try
    {
      using var unexpected = await service.DownloadAndVerifyAsync(candidate, ct: ct);
      throw new InvalidOperationException("Altered download accepted.");
    }
    catch (UpdateSecurityException)
    {
      Check(!before.HasExited && !Directory.EnumerateFileSystemEntries(updates).Any(), "Failed download left files behind.");
      Console.WriteLine($"Rejected changed {cases[i]} and removed the download.");
    }
  }

  var log = Logger.GetCurrentLogFilePath();
  if (test.Interactive)
  {
    Stage("tray");
    Console.WriteLine($"Use the tray to check for updates, download {test.Version}, install it and launch the app.");
    await CheckExit(before, ct);
  }
  else
  {
    Stage("verified-launch");
    var update = await FindUpdate(settings);
    Process? launched = null;
    // Dispose the package as soon as setup starts, just as on app shutdown.
    using (var package = await service.DownloadAndVerifyAsync(update, ct: ct))
    {
      Check(Hash(package.FilePath) == test.TargetSetup, "Downloaded an unexpected setup.");
      await UpdateInstaller.LaunchVerifiedSetupAsync(package, path =>
      {
        launched = Start(path, silent);
        return true;
      }, ct);
    }
    using var installer = launched!;
    await CheckExit(installer, ct);
    await CheckExit(before, ct);
  }

  Stage("restart");
  var expectedLaunch = test.Interactive ? "Started update setup process " : "Shutdown was requested by the installer.";
  var lines = File.ReadAllLines(log);
  int verified = Array.FindIndex(lines, line => line.Contains($"Update setup verified: {setupName} ")
      && line.Contains($"SHA256 {test.TargetSetup.ToLowerInvariant()}"));
  Check(verified >= 0 && lines.Skip(verified + 1).Any(line => line.Contains(expectedLaunch)), "No verified update handoff.");
  using var after = test.Interactive ? await WaitForRestart(ct) : Start(exe);
  await CheckHealth(after, ct);
  Check(after.Id != before.Id && string.Equals(after.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase),
      "Unexpected replacement process.");
  CheckVersion(test.Version, test.TargetCore);
  var saved = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(settingsFile))!;
  Check(saved.SecurityToken == settings.SecurityToken && saved.ListenPort == settings.ListenPort && !saved.ShowInDiscord,
      "The update changed pairing, port or privacy settings.");

  Stage("cleanup");
  using var grace = CancellationTokenSource.CreateLinkedTokenSource(ct);
  grace.CancelAfter(TimeSpan.FromSeconds(30));
  while (Directory.Exists(updates) && Directory.EnumerateFileSystemEntries(updates).Any())
    await Task.Delay(250, grace.Token);
  Check(!after.HasExited, "The new app exited during cleanup.");
  if (runner)
  {
    using var stop = EventWaitHandle.OpenExisting(InstallerCoordination.GetShutdownEventName(Path.GetDirectoryName(exe)!));
    stop.Set();
    await CheckExit(after, ct);
  }
  Console.WriteLine($"Passed {start} -> {test.Version}: restart, installed files, settings and cleanup.");
  Report("passed");
  return 0;

  async Task<UpdateCheckResult> FindUpdate(AppSettings source)
  {
    var found = await UpdateChecker.CheckLatestAsync(start, source, ct);
    Check(found.IsUpdateAvailable && found.LatestVersion == test.Version, "Update metadata check failed.");
    return found;
  }
}
catch (Exception error)
{
  Console.Error.WriteLine($"Failed during {stage}: {error.GetType().Name} - {error.Message}");
  Report("failed");
  return 1;
}

void Stage(string name)
{
  stage = name;
  Console.WriteLine($"Checking {stage}...");
  Report("running");
}

void Report(string status)
{
  // Only fixed stage names and the run ID cross the sandbox boundary.
  var file = Path.Combine(output, "result.json");
  File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(new { run = args[0], stage, status }));
  for (int attempt = 0; ; ++attempt)
  {
    try
    {
      File.Move(file + ".tmp", file, overwrite: true);
      break;
    }
    catch (IOException) when (attempt < 5) { Thread.Sleep(100); }
  }
}

static void Check(bool success, string message)
{
  if (!success) throw new InvalidOperationException(message);
}

static string Hash(string path)
{
  using var input = File.OpenRead(path);
  return Convert.ToHexString(SHA256.HashData(input));
}

static Process Start(string path, string arguments = "") =>
    Process.Start(new ProcessStartInfo(path, arguments) { WorkingDirectory = Path.GetDirectoryName(path)!, UseShellExecute = true })
    ?? throw new InvalidOperationException("Process did not start.");

static async Task CheckExit(Process process, CancellationToken token)
{
  await process.WaitForExitAsync(token);
  Check(process.ExitCode == 0, $"Unexpected exit code {process.ExitCode}.");
}

static async Task<Process> WaitForRestart(CancellationToken token)
{
  while (true)
  {
    var app = Process.GetProcessesByName("YTMPresence").SingleOrDefault();
    if (app is not null) return app;
    await Task.Delay(300, token);
  }
}

static async Task CheckHealth(Process app, CancellationToken token)
{
  using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
    { Timeout = TimeSpan.FromSeconds(2) };
  using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
  deadline.CancelAfter(TimeSpan.FromSeconds(60));
  while (!deadline.IsCancellationRequested)
  {
    Check(!app.HasExited, "App exited before it became ready.");
    try
    {
      var body = await http.GetStringAsync("http://127.0.0.1:17379/health", deadline.Token);
      if (body.Trim() is "ok" or "\"ok\"") return;
    }
    catch (HttpRequestException) { }
    catch (TaskCanceledException) when (!deadline.IsCancellationRequested) { }
    await Task.Delay(300, deadline.Token);
  }
  throw new TimeoutException("App did not become ready.");
}

void CheckVersion(string version, string core)
{
  var dll = Path.Combine(install, "app", "YTMPresence.dll");
  var extension = Path.Combine(install, "extension", "manifest.json");
  using var json = JsonDocument.Parse(File.ReadAllText(extension));
  const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\{B83D5CB9-A9F4-49E6-9C2C-A206C44E7218}_is1";
  Check(AssemblyName.GetAssemblyName(dll).Version == new Version(version + ".0")
      && json.RootElement.GetProperty("version").GetString() == version
      && Registry.GetValue(key, "DisplayVersion", null) as string == version
      && Hash(Path.Combine(install, "app", "YTMPresence.Core.dll")) == core, $"Expected installation {version}.");
}

internal record Fixture(string Run, string Version, string StartSetup, string TargetSetup,
    string StartCore, string TargetCore, bool Interactive);
