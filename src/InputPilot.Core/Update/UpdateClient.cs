using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace InputPilot.Core.Update;

/// <summary>Reads the latest GitHub release and downloads its package.</summary>
/// <param name="token">Asked only when the release cannot be seen without signing in, as with a private repository.</param>
public sealed class UpdateClient(HttpClient http, Uri feed, string publicKeyPem, Func<Task<string?>> token)
{
    private const int MaxSmallFile = 1 << 20;
    private string? _token;

    /// <summary>Both are fixed when the program is built, so nothing on the PC can point it at another source.</summary>
    public static string? PublicKey { get; } = ReadKey();
    public static Uri Feed { get; } = new(typeof(UpdateClient).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "UpdateFeed").Value!);

    public static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("InputPilot", null));
        return http;
    }

    /// <summary>Downloads, checks and unpacks a version newer than <paramref name="current"/>. Null when there is none.</summary>
    public async Task<Version?> DownloadAsync(Version current, string folder, Action<Version>? found = null, CancellationToken cancel = default)
    {
        Dictionary<string, Uri> assets;
        using (var response = await FindReleaseAsync(cancel))
        {
            if (response is null) return null;
            using var release = JsonDocument.Parse(await ReadSmallAsync(response, cancel));
            assets = release.RootElement.GetProperty("assets").EnumerateArray()
                .ToDictionary(a => a.GetProperty("name").GetString()!, a => new Uri(a.GetProperty("url").GetString()!));
        }
        var manifest = UpdateManifest.Read(await GetSmallAsync(UpdateManifest.FileName), await GetSmallAsync(UpdateManifest.SignatureName), publicKeyPem);
        if (manifest.Version <= current) return null;
        found?.Invoke(manifest.Version);

        Directory.CreateDirectory(folder);
        string package = Path.Combine(folder, "package.zip");
        using (var response = await SendAsync(Asset(manifest.PackageName), cancel))
        {
            response.EnsureSuccessStatusCode();
            await using var from = await response.Content.ReadAsStreamAsync(cancel);
            await using var to = File.Create(package);
            await CopyAsync(from, to, manifest.Size, cancel);
        }
        manifest.Unpack(package, AppFolder(folder));
        File.Delete(package);
        return manifest.Version;

        Uri Asset(string name) => assets.TryGetValue(name, out var url) ? url : throw new InvalidDataException($"The release has no {name}.");

        async Task<byte[]> GetSmallAsync(string name)
        {
            using var response = await SendAsync(Asset(name), cancel);
            response.EnsureSuccessStatusCode();
            return await ReadSmallAsync(response, cancel);
        }
    }

    public static string AppFolder(string folder) => Path.Combine(folder, "app");

    /// <summary>Null when nothing has been released yet.</summary>
    private async Task<HttpResponseMessage?> FindReleaseAsync(CancellationToken cancel)
    {
        var response = await SendAsync(feed, cancel);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized)
        {
            // GitHub answers "not found" both for a private repository and for one without releases.
            _token = await token() ?? throw new UpdateAccessException();
            response.Dispose();
            response = await SendAsync(feed, cancel);
            if (response.StatusCode == HttpStatusCode.NotFound) { response.Dispose(); return null; }
        }
        if (response.StatusCode == HttpStatusCode.Unauthorized) { response.Dispose(); throw new UpdateAccessException(); }
        response.EnsureSuccessStatusCode();
        return response;
    }

    private Task<HttpResponseMessage> SendAsync(Uri url, CancellationToken cancel)
    {
        // The token goes to the host of the feed only. HttpClient itself drops it when GitHub redirects to its storage.
        if (url.Scheme != feed.Scheme || url.Authority != feed.Authority) throw new InvalidDataException("The release points to another server.");
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd(url == feed ? "application/vnd.github+json" : "application/octet-stream");
        if (_token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
    }

    private static async Task<byte[]> ReadSmallAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        using var memory = new MemoryStream();
        await using var from = await response.Content.ReadAsStreamAsync(cancel);
        await CopyAsync(from, memory, MaxSmallFile, cancel);
        return memory.ToArray();
    }

    private static async Task CopyAsync(Stream from, Stream to, long limit, CancellationToken cancel)
    {
        var buffer = new byte[81920];
        long total = 0;
        for (int read; (read = await from.ReadAsync(buffer, cancel)) > 0;)
        {
            if ((total += read) > limit) throw new InvalidDataException("The download is larger than expected.");
            await to.WriteAsync(buffer.AsMemory(0, read), cancel);
        }
    }

    /// <summary>The sign-in of GitHub CLI, if it is installed. It is not stored anywhere.</summary>
    public static async Task<string?> GitHubCliToken()
    {
        try
        {
            using var gh = Process.Start(new ProcessStartInfo("gh", ["auth", "token", "--hostname", "github.com"])
            {
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath(),
            })!;
            gh.ErrorDataReceived += (_, _) => { };
            gh.BeginErrorReadLine();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                string text = (await gh.StandardOutput.ReadToEndAsync(limit.Token)).Trim();
                await gh.WaitForExitAsync(limit.Token);
                return gh.ExitCode == 0 && text.Length > 0 ? text : null;
            }
            catch (OperationCanceledException) { gh.Kill(true); return null; }
        }
        catch (System.ComponentModel.Win32Exception) { return null; } // not installed
    }

    private static string? ReadKey()
    {
        using var stream = typeof(UpdateClient).Assembly.GetManifestResourceStream("update-key.pem");
        return stream is null ? null : new StreamReader(stream).ReadToEnd();
    }
}

/// <summary>The releases are private and there is no GitHub sign-in that can read them.</summary>
public sealed class UpdateAccessException() : Exception("The releases cannot be read without signing in to GitHub.");
