using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InputPilot.Core.Update;

namespace InputPilot.Core.Tests;

public sealed class UpdateTests : IDisposable
{
    private const string Api = "https://api.example.com/", Feed = Api + "latest";
    private readonly string _dir = Directory.CreateTempSubdirectory("inputpilot-update-").FullName;
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly Dictionary<string, byte[]> _files = [];
    private readonly List<Uri> _requests = [];
    private TimeSpan _limit = TimeSpan.FromMinutes(1);

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_dir, true);
    }

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(answer(request));
    }

    private UpdateClient Client() => new(new HttpClient(new Server(request =>
    {
        _requests.Add(request.RequestUri!);
        return _files.TryGetValue(request.RequestUri!.ToString(), out var body)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = body.Length > 0 ? new ByteArrayContent(body) : new StreamContent(new StalledStream()) }
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    })), new Uri(Feed), _key.ExportSubjectPublicKeyInfoPem(), _limit);

    /// <summary>A connection that stays open and sends nothing.</summary>
    private sealed class StalledStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            await Task.Delay(TimeSpan.FromSeconds(20), cancel);
            return 0;
        }
    }

    private static byte[] Zip(string entry = Installer.ExeName)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
        using (var writer = new StreamWriter(zip.CreateEntry(entry).Open())) writer.Write("program");
        return memory.ToArray();
    }

    private void Release(string version, byte[]? zip = null, string product = "InputPilot", string assetHost = Api)
    {
        zip ??= Zip();
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(new { product, version, sha256 = Convert.ToHexString(SHA256.HashData(zip)), size = zip.Length });
        var assets = new Dictionary<string, byte[]>
        {
            [$"InputPilot-{version}.zip"] = zip, ["update.json"] = json, ["update.json.sig"] = _key.SignData(json, HashAlgorithmName.SHA256),
        };
        _files[Feed] = JsonSerializer.SerializeToUtf8Bytes(new { assets = assets.Keys.Select(name => new { name, url = assetHost + name }) });
        foreach (var (name, body) in assets) _files[assetHost + name] = body;
    }

    private Task<Version?> Download(string current = "1.0.0") => Client().DownloadAsync(new Version(current), _dir);
    private bool Unpacked => File.Exists(Path.Combine(UpdateClient.AppFolder(_dir), Installer.ExeName));

    [Fact]
    public async Task A_newer_signed_version_is_downloaded_and_unpacked()
    {
        Release("1.0.1");
        Assert.Equal(new Version(1, 0, 1), await Download());
        Assert.True(Unpacked);
    }

    [Theory]
    [InlineData("1.0.0")]
    [InlineData("0.9.9")]
    public async Task The_same_or_an_older_version_is_left_alone(string version)
    {
        Release(version);
        Assert.Null(await Download());
        Assert.DoesNotContain(_requests, r => r.ToString().EndsWith(".zip"));
    }

    [Fact]
    public async Task A_changed_package_is_refused()
    {
        Release("1.0.1");
        var zip = _files[Api + "InputPilot-1.0.1.zip"];
        zip[40] ^= 1;
        await Assert.ThrowsAsync<InvalidDataException>(() => Download());
        Assert.False(Unpacked);
    }

    [Fact]
    public async Task A_longer_package_is_refused()
    {
        Release("1.0.1");
        _files[Api + "InputPilot-1.0.1.zip"] = [.. _files[Api + "InputPilot-1.0.1.zip"], 0];
        await Assert.ThrowsAsync<InvalidDataException>(() => Download());
        Assert.False(Unpacked);
    }

    [Fact]
    public async Task A_manifest_that_was_edited_or_signed_by_another_key_is_refused()
    {
        Release("1.0.1");
        byte[] json = _files[Api + "update.json"];
        _files[Api + "update.json"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(json).Replace("1.0.1", "1.0.2"));
        await Assert.ThrowsAsync<InvalidDataException>(() => Download());

        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        _files[Api + "update.json"] = json;
        _files[Api + "update.json.sig"] = other.SignData(json, HashAlgorithmName.SHA256);
        await Assert.ThrowsAsync<InvalidDataException>(() => Download());
        Assert.False(Unpacked);
    }

    [Fact]
    public async Task Signed_content_that_is_not_an_update_is_refused()
    {
        Release("1.0.1", product: "Other");
        await Assert.ThrowsAsync<InvalidDataException>(() => Download());
        Release("1.0.1.5");
        await Assert.ThrowsAsync<InvalidDataException>(() => Download());
        Release("1.0.1", Zip("readme.txt"));
        await Assert.ThrowsAsync<InvalidDataException>(() => Download());
    }

    [Fact]
    public async Task Files_on_another_server_are_not_fetched()
    {
        Release("1.0.1", assetHost: "https://elsewhere.example.com/");
        await Assert.ThrowsAsync<InvalidDataException>(() => Download());
        Assert.All(_requests, r => Assert.Equal("api.example.com", r.Host));
    }

    [Fact]
    public async Task A_stalled_download_is_given_up()
    {
        Release("1.0.1");
        _files[Api + "InputPilot-1.0.1.zip"] = [];
        _limit = TimeSpan.FromMilliseconds(300);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Download());
        Assert.False(Unpacked);
    }

    [Fact]
    public async Task No_release_yet_is_not_an_error() => Assert.Null(await Download());

    private (Installer Installer, string Target) Installation()
    {
        string source = Path.Combine(_dir, "source"), target = Path.Combine(_dir, "target");
        Directory.CreateDirectory(Path.Combine(source, "Assets"));
        File.WriteAllText(Path.Combine(source, Installer.ExeName), "new");
        File.WriteAllText(Path.Combine(source, "Assets", "icon"), "new");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, Installer.ExeName), "old");
        File.WriteAllText(Path.Combine(target, "gone.dll"), "old");
        var installer = new Installer(target);
        installer.Prepare(source);
        return (installer, target);
    }

    [Fact]
    public void Installing_replaces_the_whole_folder_and_can_be_undone()
    {
        var (installer, target) = Installation();
        installer.Swap(TimeSpan.Zero);
        Assert.Equal("new", File.ReadAllText(installer.Exe));
        Assert.True(File.Exists(Path.Combine(target, "Assets", "icon")));
        Assert.False(File.Exists(Path.Combine(target, "gone.dll")));

        installer.Restore(TimeSpan.Zero);
        Assert.Equal("old", File.ReadAllText(installer.Exe));
        Assert.True(File.Exists(Path.Combine(target, "gone.dll")));
    }

    [Fact]
    public void A_folder_in_use_is_left_as_it_was()
    {
        var (installer, target) = Installation();
        using (File.OpenRead(Path.Combine(target, "gone.dll")))
            Assert.ThrowsAny<Exception>(() => installer.Swap(TimeSpan.FromMilliseconds(300)));
        Assert.Equal("old", File.ReadAllText(installer.Exe));
        Assert.True(File.Exists(Path.Combine(target, "gone.dll")));
    }

    [Fact]
    public void Cleaning_up_keeps_the_only_copy()
    {
        var (installer, target) = Installation();
        Directory.Move(target, target + ".old"); // as after a power cut between the two renames
        installer.CleanUp();
        Assert.True(Directory.Exists(target + ".old"));
        installer.Restore(TimeSpan.Zero);
        installer.CleanUp();
        Assert.Equal(["source", "target"], Directory.GetDirectories(_dir).Select(Path.GetFileName).Order());
    }
}
