using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

// This feed runs only in the test VM. Only the three named files can be served.
internal static class TestFeed
{
  public static WebApplication Create(string input, string version, string setup)
  {
    var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
    builder.Logging.ClearProviders();
    builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));
    var feed = builder.Build();
    string[] assets = ["SHA256SUMS.txt", "SHA256SUMS.txt.sig", setup];

    feed.MapGet("/{scenario}/releases/latest", (string scenario) => Results.Json(new
    {
      tag_name = $"v{version}",
      html_url = $"{feed.Urls.Single()}/release",
      assets = assets.Select(name => new { name, browser_download_url = $"{feed.Urls.Single()}/{scenario}/{name}" })
    }));

    feed.MapGet("/release", () => Results.Text($"YTMPresence {version} (test)"));
    feed.MapGet("/{scenario}/{name}", (string scenario, string name) =>
    {
      int index = Array.IndexOf(assets, name);
      if (index < 0) return Results.NotFound();

      var path = Path.Combine(input, name);
      // Change one byte in the response only. Never change the signed files on disk.
      if (scenario != $"changed-{index}") return Results.File(path, "application/octet-stream");

      var bytes = File.ReadAllBytes(path);
      bytes[index == 0 ? 0 : bytes.Length - 1] ^= 1;
      return Results.Bytes(bytes);
    });

    return feed;
  }
}
