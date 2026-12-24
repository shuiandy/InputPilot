using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace InputPilot.Core.Update;

/// <summary>What a release says about its package. Only a signed manifest is trusted, and it names the version itself,
/// so an old signed package cannot be offered again under a newer release name.</summary>
public sealed record UpdateManifest(string Product, Version Version, string Sha256, long Size)
{
    public const string ProductName = "InputPilot", FileName = "update.json", SignatureName = "update.json.sig";
    private const long MaxSize = 1L << 30;

    public string PackageName => $"InputPilot-{Version}.zip";

    /// <exception cref="InvalidDataException">The signature or the content is wrong.</exception>
    public static UpdateManifest Read(byte[] json, byte[] signature, string publicKeyPem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(publicKeyPem);
        if (!key.VerifyData(json, signature, HashAlgorithmName.SHA256)) throw new InvalidDataException("The update signature is wrong.");
        UpdateManifest? manifest;
        try { manifest = JsonSerializer.Deserialize<UpdateManifest>(json, JsonSerializerOptions.Web); }
        catch (JsonException e) { throw new InvalidDataException("The update manifest cannot be read.", e); }
        if (manifest is not { Product: ProductName, Version: { Build: >= 0, Revision: -1 }, Sha256.Length: 64, Size: > 0 and <= MaxSize })
            throw new InvalidDataException("The update manifest is not valid.");
        return manifest;
    }

    /// <summary>Checks the package and unpacks it from the same open file, so it cannot change in between.</summary>
    /// <exception cref="InvalidDataException">The package is not the signed one.</exception>
    public void Unpack(string package, string folder)
    {
        using var file = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length != Size || !Convert.ToHexString(SHA256.HashData(file)).Equals(Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The update package does not match its signed manifest.");
        file.Position = 0;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        zip.ExtractToDirectory(folder);
        if (!File.Exists(Path.Combine(folder, Installer.ExeName))) throw new InvalidDataException("The update package has no program in it.");
    }
}
