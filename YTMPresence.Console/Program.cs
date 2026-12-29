using YTMPresence.Core;

var german = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";
var settingsPath = SettingsStore.GetDefaultSettingsPath();
var settings = SettingsStore.LoadOrCreateDefault(settingsPath);

using var stopCts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
  e.Cancel = true;
  stopCts.Cancel();
};

await using var server = new CompanionServer(settings);
try
{
  await server.StartAsync();
}
catch (Exception ex) when (CompanionServer.IsAddressInUse(ex))
{
  Console.Error.WriteLine(german
      ? $"Port {settings.ListenPort} ist bereits belegt. Läuft der Companion schon?"
      : $"Port {settings.ListenPort} is in use. Is the companion already running?");
  Environment.ExitCode = 1;
  return;
}

Console.WriteLine((german ? "Companion läuft: " : "Companion running: ") + settings.GetWebSocketEndpoint());
Console.WriteLine((german ? "Einstellungen: " : "Settings: ") + settingsPath);
Console.WriteLine(german ? "Strg+C zum Beenden." : "Press Ctrl+C to exit.");

try
{
  await Task.Delay(Timeout.InfiniteTimeSpan, stopCts.Token);
}
catch (OperationCanceledException)
{
}
