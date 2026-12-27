using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal sealed record ReleaseAsset(string Name, Uri Url, long Size, string Digest, long Id);
internal sealed record UpdateInfo(Version Version, Uri ReleaseUrl, ReleaseAsset Installer,
    ReleaseAsset Thumbnail, ReleaseAsset Page, bool Conflict=false)
{
    // A feature release remains opt-in even if its optional presentation
    // files cannot be decoded. Never silently install a promoted release.
    public bool IsFeatureRelease => Conflict || (Thumbnail != null && Page != null);
}

internal sealed class UpdateCheckException : IOException
{
    public DateTimeOffset? RetryAt { get; }
    public UpdateCheckException(string message, DateTimeOffset? retryAt = null) : base(message) { RetryAt = retryAt; }
}

// Release asset manifest and normal GitHub web redirects; no REST token/API.
internal static class Updater
{
    public const string Repository = "tkhoanphu68-pixel/quaymanhinh";
    public const string RepositoryUrl = "https://github.com/" + Repository;
    public const string ReleasesUrl = RepositoryUrl + "/releases";
    internal const string LatestManifest = ReleasesUrl + "/latest/download/update.json";
    internal const string LatestRelease = ReleasesUrl + "/latest";
    public static readonly string Current = typeof(Updater).Assembly.GetName().Version.ToString(3);
    static readonly HttpClient http = Create(true), probe = Create(false);
    static readonly SemaphoreSlim checkLock = new(1, 1);
    static UpdateInfo cached;
    static DateTimeOffset? lastSuccessful;
    static DateTimeOffset retryAt;
    public static DateTime? LastSuccessfulCheck => lastSuccessful?.LocalDateTime;

    static HttpClient Create(bool redirects)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = redirects }) { Timeout = TimeSpan.FromSeconds(30) };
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
        bool xml=false,html=false;
        foreach (var item in root.GetProperty("assets").EnumerateArray())
        {
            string name = item.GetProperty("name").GetString();
            xml |= name=="page.xml"; html |= name=="page.html";
            if (name != "ScreenRec-Setup.exe" && name != "thumbnail.tbn" && name != "page.xml" && name != "page.html") continue;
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
        return new UpdateInfo(version, releaseUrl, installer, thumbnail, xml&&html ? null : page, xml&&html);
    }

    static Version ParseTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag) || !Version.TryParse(tag.TrimStart('v'), out var version) ||
            version.Build < 0 || version.Revision >= 0 ||
            (tag != version.ToString(3) && tag != "v" + version.ToString(3)))
            throw new InvalidDataException("Unsupported release tag.");
        return version;
    }

    static Uri AssetUrl(string tag, string name) =>
        new(ReleasesUrl + "/download/" + Uri.EscapeDataString(tag) + "/" + Uri.EscapeDataString(name));

    static bool GitHubHost(Uri uri) => uri != null && uri.IsAbsoluteUri &&
        uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase);

    internal static DateTimeOffset RetryDeadline(HttpResponseMessage response, DateTimeOffset now)
    {
        DateTimeOffset at = now.AddMinutes(1);
        if (response.Headers.RetryAfter?.Date is DateTimeOffset date && date > now) at = date;
        else if (response.Headers.RetryAfter?.Delta is TimeSpan delta && delta > TimeSpan.Zero)
            at = now + delta;
        if (response.Headers.TryGetValues("x-ratelimit-reset", out var values) &&
            long.TryParse(values.FirstOrDefault(), out long seconds) &&
            seconds >= 0 && seconds <= 253402300799L)
        {
            var reset = DateTimeOffset.FromUnixTimeSeconds(seconds);
            if (reset > at) at = reset;
        }
        return at;
    }

    static void ThrowIfThrottled(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests || response.StatusCode == HttpStatusCode.Forbidden)
        {
            var until = RetryDeadline(response, DateTimeOffset.UtcNow);
            throw new UpdateCheckException("GitHub is limiting access. Retry after " + until.LocalDateTime.ToString("HH:mm") + ".", until);
        }
    }

    static bool Redirect(HttpStatusCode status) =>
        (int)status is 301 or 302 or 303 or 307 or 308;

    static Uri Location(HttpResponseMessage res, Uri request)
    {
        Uri uri = res.Headers.Location;
        return uri == null ? null : uri.IsAbsoluteUri ? uri : new Uri(request, uri);
    }

    internal static string TagFromLocation(Uri uri)
    {
        var prefix = new Uri(ReleasesUrl + "/tag/").AbsolutePath;
        if (!GitHubHost(uri) || !uri.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidDataException("GitHub did not return a release tag.");
        string tag = Uri.UnescapeDataString(uri.AbsolutePath.Substring(prefix.Length));
        ParseTag(tag);
        return tag;
    }

    static async Task<ReleaseAsset> ProbeAsset(HttpClient client, string tag, string name, CancellationToken token)
    {
        var url = AssetUrl(tag, name);
        // GET with redirects disabled reads only headers: the installer/image is
        // not downloaded to discover whether a release asset exists.
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound || response.StatusCode == HttpStatusCode.Gone) return null;
        ThrowIfThrottled(response);
        if (Redirect(response.StatusCode))
        {
            var target = Location(response, url);
            if (target == null || target.Scheme != "https" || !target.IsDefaultPort ||
                target.UserInfo.Length != 0 || !target.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unexpected release asset redirect.");
            return new ReleaseAsset(name, url, 0, null, 0);
        }
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType == "text/html")
            throw new InvalidDataException("GitHub returned a page instead of a release asset.");
        return new ReleaseAsset(name, url, response.Content.Headers.ContentLength ?? 0, null, 0);
    }

    static async Task<UpdateInfo> DiscoverOptional(HttpClient client, UpdateInfo info, CancellationToken token)
    {
        if (info == null || info.Conflict) return info;
        string tag = TagFromLocation(info.ReleaseUrl);
        // A release may receive manually attached files after publishing.
        // Check exact names, only for a newer release, never fetch their body here.
        var thumbnail = info.Thumbnail ?? await ProbeAsset(client, tag, "thumbnail.tbn", token).ConfigureAwait(false);
        if (thumbnail == null) return info;
        var xml=info.Page?.Name=="page.xml"?info.Page:await ProbeAsset(client,tag,"page.xml",token).ConfigureAwait(false);
        var html=info.Page?.Name=="page.html"?info.Page:await ProbeAsset(client,tag,"page.html",token).ConfigureAwait(false);
        bool conflict=xml!=null && html!=null;
        return info with { Thumbnail=thumbnail, Page=conflict?null:xml??html, Conflict=conflict };
    }

    static async Task<string> ReadManifest(HttpResponseMessage response, CancellationToken token)
    {
        const int limit = 64 * 1024;
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Update manifest is too large.");
        using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        byte[] buffer = new byte[4096];
        while (true)
        {
            int n = await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
            if (n == 0) break;
            if (output.Length + n > limit) throw new InvalidDataException("Update manifest is too large.");
            output.Write(buffer, 0, n);
        }
        return System.Text.Encoding.UTF8.GetString(output.ToArray()).TrimStart('﻿');
    }

    internal static async Task<UpdateInfo> CheckCore(HttpClient manifestClient, HttpClient probeClient, Version installed, CancellationToken token)
    {
        // New builds include this immutable manifest as a release asset.
        // This URL is the normal documented GitHub download endpoint, not api.github.com.
        using (var response = await manifestClient.GetAsync(LatestManifest, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
        {
            ThrowIfThrottled(response);
            if (response.StatusCode != HttpStatusCode.NotFound && response.StatusCode != HttpStatusCode.Gone)
            {
                response.EnsureSuccessStatusCode();
                string json = await ReadManifest(response, token).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("schemaVersion", out var schema) || !schema.TryGetInt32(out var v) || v != 1)
                    throw new InvalidDataException("Unsupported update.json format.");
                ParseTag(doc.RootElement.GetProperty("tag_name").GetString());
                var info = ParseRelease(json, installed);
                if (info != null && (info.Installer.Size <= 0 || info.Installer.Digest == null ||
                    !info.Installer.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ||
                    info.Installer.Digest.Length != 71 || !info.Installer.Digest.Substring(7).All(Uri.IsHexDigit)))
                    throw new InvalidDataException("Missing installer checksum in update.json.");
                return await DiscoverOptional(probeClient, info, token).ConfigureAwait(false);
            }
        }

        // Compatibility with releases created before update.json existed.
        // Resolve their public /latest redirect, then probe the exact assets.
        // This path still makes zero REST API requests.
        var latestUrl = new Uri(LatestRelease);
        using var latest = await probeClient.GetAsync(latestUrl, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        ThrowIfThrottled(latest);
        if (!Redirect(latest.StatusCode))
            throw new UpdateCheckException("No published release found on GitHub.");
        string tag = TagFromLocation(Location(latest, latestUrl));
        var version = ParseTag(tag);
        if (version <= installed) return null;
        var setup = await ProbeAsset(probeClient, tag, "ScreenRec-Setup.exe", token).ConfigureAwait(false);
        if (setup == null) throw new InvalidDataException("The newer release has no ScreenRec-Setup.exe.");
        var old = new UpdateInfo(version, new Uri(ReleasesUrl + "/tag/" + Uri.EscapeDataString(tag)), setup, null, null);
        return await DiscoverOptional(probeClient, old, token).ConfigureAwait(false);
    }

    public static async Task<UpdateInfo> Check(CancellationToken token,bool force=false)
    {
        await checkLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (now < retryAt)
                throw new UpdateCheckException("GitHub is limiting access. Retry after " + retryAt.LocalDateTime.ToString("HH:mm") + ".", retryAt);
            if (!force && lastSuccessful.HasValue && now - lastSuccessful.Value < TimeSpan.FromSeconds(45)) return cached;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(35));
                cached = await CheckCore(http, probe, Version.Parse(Current), timeout.Token).ConfigureAwait(false);
                lastSuccessful = DateTimeOffset.UtcNow;
                return cached;
            }
            catch (UpdateCheckException ex) when (ex.RetryAt.HasValue)
            {
                retryAt = ex.RetryAt.Value;
                throw;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new UpdateCheckException("The GitHub release check timed out.");
            }
            catch (HttpRequestException ex)
            {
                throw new UpdateCheckException(ex.StatusCode.HasValue ?
                    "GitHub returned HTTP " + (int)ex.StatusCode.Value + "." :
                    "Could not reach GitHub. Check network, DNS or proxy.");
            }
            catch (JsonException) { throw new UpdateCheckException("Invalid update.json from the release."); }
        }
        finally { checkLock.Release(); }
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
