using System.Security.Cryptography;
using System.Text;

namespace YTMPresence.Core.Updates;

/// <summary>Signierte Originalbytes für Download und erneute Prüfung unter dem Start-Lock.</summary>
internal sealed class SignedUpdateManifest(string? signingPublicKeyPem, byte[] checksums, byte[] signature)
{
  // Zwei DER-kodierte P-256-Integer mit höchstens je 33 Bytes plus DER-Header.
  internal const int MaxSignatureBytes = 72;
  internal static string? EmbeddedKey { get; } = LoadPublicKey();

  private readonly byte[] _checksums = (byte[])checksums.Clone();
  private readonly byte[] _signature = (byte[])signature.Clone();

  private static string? LoadPublicKey()
  {
    // Niemals aus Release, settings.json, Umgebungsvariable oder Installationsverzeichnis laden.
    using var stream = typeof(SignedUpdateManifest).Assembly
      .GetManifestResourceStream("YTMPresence.UpdateSigningKey.pem");
    if (stream is null)
      return null;

    using var reader = new StreamReader(stream);
    return reader.ReadToEnd();
  }

  internal static bool IsKeyValid(string? pem)
  {
    try
    {
      using var signer = ECDsa.Create();
      ImportPublicKey(signer, pem);
      return true;
    }
    catch (UpdateSecurityException)
    {
      return false;
    }
  }

  private static void ImportPublicKey(ECDsa signer, string? pem)
  {
    var text = pem.AsSpan().Trim();
    if (!PemEncoding.TryFind(text, out var fields) ||
        text[fields.Location].Length != text.Length ||
        !text[fields.Label].SequenceEqual("PUBLIC KEY"))
      throw new UpdateSecurityException("No valid update signing public key is embedded in this build.");

    try
    {
      signer.ImportFromPem(text);
      if (signer.ExportParameters(false).Curve.Oid?.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
        throw new UpdateSecurityException("The update signing key must use P-256.");
    }
    catch (Exception ex) when (ex is CryptographicException or ArgumentException or NotSupportedException)
    {
      throw new UpdateSecurityException("The embedded update signing key is invalid.", ex);
    }
  }

  internal string GetVerifiedHash(string fileName)
  {
    using var signer = ECDsa.Create();
    ImportPublicKey(signer, signingPublicKeyPem);
    try
    {
      if (_signature.Length is 0 or > MaxSignatureBytes ||
          !signer.VerifyData(_checksums, _signature, HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence))
        throw new UpdateSecurityException("The update signature is invalid.");

      // Erst nach der Signaturprüfung dekodieren. Auch Zeilenenden sind signiert.
      var text = new UTF8Encoding(false, true).GetString(_checksums);
      return ChecksumFileParser.GetRequiredSha256(text, fileName);
    }
    catch (CryptographicException ex)
    {
      throw new UpdateSecurityException("The update signature could not be verified.", ex);
    }
    catch (DecoderFallbackException ex)
    {
      throw new UpdateSecurityException("The checksums file is not valid UTF-8.", ex);
    }
  }
}
