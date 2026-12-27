using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

internal enum FeatureAction { Details, Dismiss }
internal sealed record FeaturePage(string Title, string Description, string PrimaryLabel,
    string SecondaryLabel, FeatureAction SecondaryAction, byte[] Html=null);
internal sealed record FeaturePackage(FeaturePage Page, byte[] Thumbnail,string Fingerprint=null);

// On-demand module, not a permanent Windows service. No XML-defined code,
// executable paths, web views or arbitrary URLs can be invoked by a card.
internal sealed class FeatureUpdateService
{
    const int MaxXml = 32 * 1024, MaxImage = 4 * 1024 * 1024;
    ReleaseAsset cachedThumbnail, cachedPage;
    Version cachedVersion;
    FeaturePackage cached;
    DateTimeOffset cachedAt;

    public async Task<FeaturePackage> Load(UpdateInfo release, CancellationToken token)
    {
        if (!release.IsFeatureRelease || release.Conflict) { Clear(); return null; }
        // Manifest hashes identify exact content. Directly attached legacy assets
        // may be replaced under the same name, so refresh those on a new check.
        if (cached != null && cachedVersion == release.Version &&
            cachedPage == release.Page && cachedThumbnail == release.Thumbnail &&
            ((!string.IsNullOrEmpty(release.Page.Digest) && !string.IsNullOrEmpty(release.Thumbnail.Digest)) ||
             DateTimeOffset.UtcNow - cachedAt < TimeSpan.FromSeconds(45))) return cached;
        Clear();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var xml = Updater.ReadAsset(release.Page, MaxXml, timeout.Token);
            var image = Updater.ReadAsset(release.Thumbnail, MaxImage, timeout.Token);
            await Task.WhenAll(xml, image).ConfigureAwait(false);
            var data=await xml.ConfigureAwait(false);
            bool html=release.Page.Name=="page.html";
            if(html && (string.IsNullOrEmpty(release.Page.Digest)||string.IsNullOrEmpty(release.Thumbnail.Digest)))return null;
            var page=html ? await HtmlFeature.Parse(data,release.Version,timeout.Token).ConfigureAwait(false):ParsePage(data,release.Version);
            var bytes = await image.ConfigureAwait(false);
            if (!ValidThumbnail(bytes)) return null;
            using var hash=System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            hash.AppendData(data);hash.AppendData(bytes);
            cached = new FeaturePackage(page,bytes,release.Version+"-"+Convert.ToHexString(hash.GetHashAndReset()));
            cachedPage = release.Page;
            cachedThumbnail = release.Thumbnail;
            cachedVersion = release.Version;
            cachedAt = DateTimeOffset.UtcNow;
            return cached;
        }
        catch (Exception) when (!token.IsCancellationRequested) { return null; }
    }

    public void Clear() { cached = null; cachedVersion = null; cachedPage = cachedThumbnail = null; }
    internal static FeaturePage ParsePage(byte[] xml, Version release)
    {
        if (xml == null || xml.Length == 0 || xml.Length > MaxXml) throw new InvalidDataException("Invalid page.xml size.");
        using var input = new MemoryStream(xml, false);
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
            MaxCharactersInDocument = MaxXml, IgnoreComments = true, IgnoreProcessingInstructions = true
        });
        var root = XDocument.Load(reader).Root;
        if (root == null || root.Name != "featureUpdate" || (string)root.Attribute("schemaVersion") != "1")
            throw new InvalidDataException("Unsupported page.xml schema.");
        var version = (string)root.Attribute("version");
        if (version != null && (!Version.TryParse(version.TrimStart('v'), out var v) || v != release))
            throw new InvalidDataException("Feature page belongs to a different release.");
        if (root.Attributes().Any(a => a.Name != "schemaVersion" && a.Name != "version") ||
            root.Elements().Any(e => e.Name != "title" && e.Name != "description" && e.Name != "primary" && e.Name != "secondary") ||
            root.Elements().GroupBy(e => e.Name).Any(g => g.Count() != 1))
            throw new InvalidDataException("Unknown or repeated page.xml field.");

        string Text(string key, int max)
        {
            var element = root.Element(key);
            if (element == null || element.HasElements || element.HasAttributes) throw new InvalidDataException("Invalid " + key);
            return Clean(element.Value, max);
        }
        var primary = root.Element("primary");
        var secondary = root.Element("secondary");
        string Button(XElement e, string defaultLabel, int max)
        {
            if (e == null) return defaultLabel;
            if (e.HasElements || !string.IsNullOrWhiteSpace(e.Value) ||
                e.Attributes().Any(a => a.Name != "label" && a.Name != "action"))
                throw new InvalidDataException("Invalid feature button.");
            return Clean((string)e.Attribute("label") ?? defaultLabel, max);
        }
        if (primary != null && (string)primary.Attribute("action") != "install")
            throw new InvalidDataException("Unsupported primary action.");
        var action = (string)secondary?.Attribute("action") ?? "details";
        var mode = action switch { "details" => FeatureAction.Details, "dismiss" => FeatureAction.Dismiss,
            _ => throw new InvalidDataException("Unsupported secondary action.") };
        return new FeaturePage(Text("title", 64), Text("description", 180),
            Button(primary, "Download and install", 28),
            Button(secondary, mode == FeatureAction.Dismiss ? "Not now" : "Release notes", 23), mode);
    }

    static string Clean(string value, int max)
    {
        var result = string.Join(" ", (value ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        if (result.Length == 0 || result.Length > max || result.Any(char.IsControl))
            throw new InvalidDataException("Invalid feature text.");
        return result;
    }

    // Decode only PNG or JPEG with reasonable pixel dimensions. Check the
    // header before handing bytes to GDI+ (avoid huge decompressed images).
    internal static bool ValidThumbnail(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 24 || bytes.Length > MaxImage) return false;
        bool Dimensions(long w, long h) => w > 0 && h > 0 && w <= 2048 && h <= 2048 && w * h <= 4_194_304;
        var s = bytes.AsSpan();
        if (s[..8].SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}))
        {
            return BinaryPrimitives.ReadUInt32BigEndian(s[8..12]) == 13 &&
                s[12..16].SequenceEqual("IHDR"u8) &&
                Dimensions(BinaryPrimitives.ReadUInt32BigEndian(s[16..20]), BinaryPrimitives.ReadUInt32BigEndian(s[20..24]));
        }
        if (s[0] != 0xff || s[1] != 0xd8) return false;
        int i = 2;
        while (i + 3 < s.Length)
        {
            if (s[i++] != 0xff) return false;
            while (i < s.Length && s[i] == 0xff) i++;
            if (i >= s.Length) return false;
            int marker = s[i++];
            if (marker == 0xd9 || marker == 0xda) return false;
            if (marker == 0x01 || (marker >= 0xd0 && marker <= 0xd7)) continue;
            if (i + 2 > s.Length) return false;
            int len = BinaryPrimitives.ReadUInt16BigEndian(s.Slice(i,2));
            if (len < 2 || i + len > s.Length) return false;
            if (marker is 0xc0 or 0xc1 or 0xc2 or 0xc3 or 0xc5 or 0xc6 or 0xc7 or 0xc9 or 0xca or 0xcb or 0xcd or 0xce or 0xcf)
                return len >= 8 && Dimensions(BinaryPrimitives.ReadUInt16BigEndian(s.Slice(i+5,2)),
                                                    BinaryPrimitives.ReadUInt16BigEndian(s.Slice(i+3,2)));
            i += len;
        }
        return false;
    }
}
