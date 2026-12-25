using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal sealed record ReleaseAsset(string Name, Uri Url, long Size, string Digest, long Id);
internal sealed record UpdateInfo(Version Version, Uri ReleaseUrl, ReleaseAsset Installer,
    ReleaseAsset Thumbnail, ReleaseAsset Page)
{
    // A feature release remains opt-in even if its optional presentation
    // files cannot be decoded. Never silently install a promoted release.
    public bool IsFeatureRelease => Thumbnail != null && Page != null;
}

// Only this repository's stable releases and exact asset names are trusted.
internal static class Updater
{
    public const string Repository = "tkhoanphu68-pixel/quaymanhinh";
    public const string RepositoryUrl = "https://github.com/" + Repository;
    public const string ReleasesUrl = RepositoryUrl + "/releases";
    const string Api = "https://api.github.com/repos/" + Repository + "/releases/latest";
    public static readonly string Current = typeof(Updater).Assembly.GetName().Version.ToString(3);
    static readonly HttpClient http = Create();

    static HttpClient Create()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ScreenRec/" + Current);
        return client;
    }

    internal static UpdateInfo ParseRelease(string json, Version installed)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if ((root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) ||
            (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True))
            return null;
        string tag = root.GetProperty("tag_name").GetString();
        if (string.IsNullOrWhiteSpace(tag) ||
            !Version.TryParse(tag.TrimStart('v'), out var version) || version.Build < 0 || version.Revision >= 0)
            throw new InvalidDataException("Unsupported release version.");
        if (version <= installed) return null;
        var releaseUrl = new Uri(ReleasesUrl + "/tag/" + Uri.EscapeDataString(tag));
        ReleaseAsset installer = null, thumbnail = null, page = null;
        foreach (var item in root.GetProperty("assets").EnumerateArray())
        {
            string name = item.GetProperty("name").GetString();
            if (name != "ScreenRec-Setup.exe" && name != "thumbnail.tbn" && name != "page.xml") continue;
            if (!item.TryGetProperty("browser_download_url", out var urlValue) ||
                !Uri.TryCreate(urlValue.GetString(), UriKind.Absolute, out var url)) continue;
            var expected = new Uri(ReleasesUrl + "/download/" + Uri.EscapeDataString(tag) + "/" + Uri.EscapeDataString(name));
            if (url.Scheme != "https" || !url.IsDefaultPort || url.UserInfo.Length != 0 ||
                url.Query.Length != 0 || url.Fragment.Length != 0 ||
                !string.Equals(url.Host, expected.Host, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Uri.UnescapeDataString(url.AbsolutePath), Uri.UnescapeDataString(expected.AbsolutePath), StringComparison.Ordinal))
                continue;
            long size = item.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var n) ? n : 0;
            long id = item.TryGetProperty("id", out var idValue) && idValue.TryGetInt64(out var k) ? k : 0;
            string digest = item.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            var asset = new ReleaseAsset(name, url, size, digest, id);
            if (name == "ScreenRec-Setup.exe") installer = asset;
            else if (name == "thumbnail.tbn") thumbnail = asset;
            else page = asset;
        }
        if (installer == null) throw new InvalidDataException("The newer release does not contain ScreenRec-Setup.exe.");
        return new UpdateInfo(version, releaseUrl, installer, thumbnail, page);
    }

    public static async Task<UpdateInfo> Check(CancellationToken token)
    {
        string json = await http.GetStringAsync(Api, token).ConfigureAwait(false);
        return ParseRelease(json, Version.Parse(Current));
    }

    static void VerifyDigest(string digest, byte[] hash)
    {
        // Older GitHub assets did not expose a digest; retain compatibility.
        if (string.IsNullOrEmpty(digest)) return;
        string actual = "sha256:" + Convert.ToHexString(hash);
        if (!string.Equals(digest, actual, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Release asset checksum does not match GitHub.");
    }

    // Optional media/XML is bounded even if Content-Length is missing.
    internal static async Task<byte[]> ReadAsset(ReleaseAsset asset, int limit, CancellationToken token)
    {
        if (asset.Size < 0 || asset.Size > limit) throw new InvalidDataException("Optional release asset is too large.");
        using var response = await http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Optional release asset is too large.");
        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            int count = await stream.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
            if (count == 0) break;
            if (output.Length + count > limit) throw new InvalidDataException("Optional release asset is too large.");
            output.Write(buffer, 0, count);
        }
        var bytes = output.ToArray();
        if (asset.Size > 0 && asset.Size != bytes.Length) throw new InvalidDataException("Release asset size does not match.");
        VerifyDigest(asset.Digest, SHA256.HashData(bytes));
        return bytes;
    }

    public static async Task<string> Download(UpdateInfo update, IProgress<int> progress, CancellationToken token)
    {
        const long Limit = 1024L * 1024 * 1024;
        var asset = update.Installer;
        if (asset.Size < 0 || asset.Size > Limit) throw new InvalidDataException("Installer is too large.");
        var file = Path.Combine(Path.GetTempPath(), $"ScreenRec-Setup-{update.Version}-{Guid.NewGuid():N}.exe");
        string part = file + ".part";
        try
        {
            using var response = await http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? asset.Size;
            if (total > Limit || (asset.Size > 0 && total > 0 && total != asset.Size))
                throw new InvalidDataException("Installer size does not match GitHub.");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
            using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, true))
            {
                var buffer = new byte[128 * 1024];
                long received = 0;
                int last = -2;
                while (true)
                {
                    int count = await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
                    if (count == 0) break;
                    received += count;
                    if (received > Limit) throw new InvalidDataException("Installer is too large.");
                    await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                    hash.AppendData(buffer, 0, count);
                    int percent = total > 0 ? (int)Math.Min(99, received * 100 / total) : -1;
                    if (percent != last) { progress?.Report(percent); last = percent; }
                }
                if (received == 0 || (total > 0 && total != received) || (asset.Size > 0 && asset.Size != received))
                    throw new InvalidDataException("Installer download is incomplete.");
            }
            VerifyDigest(asset.Digest, hash.GetHashAndReset());
            // A release asset named .exe must at least have a PE/DOS header.
            using (var f = File.OpenRead(part))
                if (f.ReadByte() != 'M' || f.ReadByte() != 'Z') throw new InvalidDataException("Downloaded installer is not a Windows executable.");
            File.Move(part, file);
            progress?.Report(100);
            return file;
        }
        catch { try { File.Delete(part); } catch { } throw; }
    }
}
