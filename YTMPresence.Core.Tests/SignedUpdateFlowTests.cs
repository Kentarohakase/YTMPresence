using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using YTMPresence.Core.Updates;

namespace YTMPresence.Core.Tests;

public class SignedUpdateFlowTests
{
  private const string Setup = "YTMPresence-1.7.0-win-x64-setup.exe";
  private const string Manifest = "SHA256SUMS.txt";
  private const string Signature = Manifest + ".sig";

  public enum Change { None, SignatureBytes, ManifestBytes, SetupBytes, SetupAndManifest, AfterDownload }

  [Theory]
  [InlineData(Change.None)]
  [InlineData(Change.SignatureBytes)]
  [InlineData(Change.ManifestBytes)]
  [InlineData(Change.SetupBytes)]
  [InlineData(Change.SetupAndManifest)]
  [InlineData(Change.AfterDownload)]
  public async Task OnlyUnchangedSignedUpdate_ReachesLauncher(Change change)
  {
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var original = "Testpaket 1.7.0"u8.ToArray();
    var replacement = original.ToArray();
    replacement[^1] ^= 1;
    var manifest = Checksums(original);
    var signature = signer.SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    // Die Prüfsummenliste wird erst nach dem Signieren verändert.
    if (change == Change.SignatureBytes) signature[^1] ^= 1;
    if (change == Change.ManifestBytes) manifest = [.. manifest, (byte)'\n'];
    if (change == Change.SetupAndManifest) manifest = Checksums(replacement);
    var assets = new Dictionary<string, byte[]>
    {
      [Manifest] = manifest,
      [Signature] = signature,
      [Setup] = change is Change.SetupBytes or Change.SetupAndManifest ? replacement : original
    };

    var requests = new ConcurrentQueue<string>();
    var builder = WebApplication.CreateSlimBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));
    await using var app = builder.Build();
    app.MapGet("/releases/latest", () => Results.Json(new
    {
      tag_name = "v1.7.0",
      assets = assets.Keys.Select(name => new { name, browser_download_url = $"{app.Urls.Single()}/assets/{name}" })
    }));
    app.MapGet("/assets/{name}", (string name) =>
    {
      requests.Enqueue(name);
      return Results.Bytes(assets[name]);
    });
    await app.StartAsync(timeout.Token);

    var settings = new AppSettings
    {
      UpdateApiUrl = $"{app.Urls.Single()}/releases/latest",
      AllowLoopbackUpdateSource = true
    };
    using var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false };
    var update = await UpdateChecker.CheckLatestAsync("1.6.99", settings, timeout.Token, handler);
    Assert.True(update.IsUpdateAvailable, update.ErrorMessage);
    using var service = new UpdateDownloadService(new UpdateDownloadOptions
    {
      SigningPublicKeyPem = signer.ExportSubjectPublicKeyInfoPem(),
      UrlValidator = UpdateUrlValidator.ForSettings(settings)
    }, handler);

    var root = Directory.CreateTempSubdirectory("YTMPresence-");
    var launches = new List<string>();
    string? verifiedPath = null;
    async Task RunUpdateAsync()
    {
      using var package = await service.DownloadAndVerifyAsync(update, ct: timeout.Token, workspaceRoot: root.FullName);
      verifiedPath = package.FilePath;
      if (change == Change.AfterDownload)
        await File.WriteAllBytesAsync(verifiedPath, replacement, timeout.Token);

      // Der Test protokolliert jeden Startversuch, ohne eine Datei auszuführen.
      await UpdateInstaller.LaunchVerifiedSetupAsync(package, path =>
      {
        launches.Add(path);
        return true;
      }, timeout.Token);
    }

    try
    {
      if (change == Change.None)
      {
        await RunUpdateAsync();
        Assert.Equal(verifiedPath, Assert.Single(launches));
        Assert.True(File.Exists(verifiedPath));
        await TemporaryUpdateWorkspace.TryCleanupOnStartupAsync(root.FullName);
      }
      else
      {
        await Assert.ThrowsAsync<UpdateSecurityException>(RunUpdateAsync);
        Assert.Empty(launches);
        Assert.Equal(change == Change.AfterDownload, verifiedPath is not null);
      }

      var rejectsManifest = change is Change.ManifestBytes or Change.SignatureBytes or Change.SetupAndManifest;
      string[] expected = rejectsManifest ? [Manifest, Signature] : [Manifest, Signature, Setup];
      Assert.Equal(expected, requests.ToArray());
      Assert.Empty(root.EnumerateFileSystemInfos());
    }
    finally
    {
      root.Delete(recursive: true);
    }
  }

  private static byte[] Checksums(byte[] setup)
    => Encoding.ASCII.GetBytes($"{Convert.ToHexStringLower(SHA256.HashData(setup))}  {Setup}\n");
}
