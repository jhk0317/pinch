using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace Pinch.Core;

/// <summary>
/// The Windows half of the Mac's Sparkle feed (Windows spec §5.8, Mac spec §5.10): the same <c>appcast.xml</c> carries
/// an item whose enclosure says <c>sparkle:os="windows"</c> (the installer), signed with the Mac's EdDSA key. The Mac's
/// Sparkle skips that item; Windows takes only it.
/// </summary>
public static partial class UpdateFeed
{
    public const string SparkleNamespace = "http://www.andymatuschak.org/xml-namespaces/sparkle";
    static readonly XNamespace Sparkle = SparkleNamespace;

    /// <summary>
    /// The newest item for Windows whose <c>sparkle:version</c> is above <paramref name="currentVersion"/>, or null (none,
    /// or a feed that isn't one: a 404 page, broken XML, a DTD). Items without a signature, with a download that isn't
    /// https (http only to this PC, for a local test feed), or with an odd version string are passed over.
    /// </summary>
    public static (string Version, string Url, string EdSignature, long Length)? PickWindowsItem(string appcastXml, string currentVersion)
    {
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16 * 1024 * 1024 };
            using var reader = XmlReader.Create(new StringReader(appcastXml), settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }
        (string Version, string Url, string EdSignature, long Length)? best = null;
        foreach (var item in document.Descendants("item"))
        {
            foreach (var enclosure in item.Elements("enclosure"))
            {
                if (!string.Equals((string?)enclosure.Attribute(Sparkle + "os"), "windows", StringComparison.OrdinalIgnoreCase)) continue;
                var version = ((string?)item.Element(Sparkle + "version") ?? (string?)enclosure.Attribute(Sparkle + "version"))?.Trim();
                var url = ((string?)enclosure.Attribute("url"))?.Trim();
                var signature = ((string?)enclosure.Attribute(Sparkle + "edSignature"))?.Trim();
                if (version is null || !VersionPattern().IsMatch(version) || url is null || !IsDownloadUrl(url) || string.IsNullOrEmpty(signature)) continue;
                long.TryParse((string?)enclosure.Attribute("length"), NumberStyles.None, CultureInfo.InvariantCulture, out var length);
                if (CompareVersions(version, currentVersion) <= 0) continue;
                if (best is null || CompareVersions(version, best.Value.Version) > 0) best = (version, url, signature, length);
            }
        }
        return best;
    }

    /// <summary>https, or http to this PC (a local test feed). Never a file or another scheme.</summary>
    static bool IsDownloadUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));

    /// <summary>A version string safe to put in a file name: digits first, then letters, digits, <c>.</c>, <c>-</c>, <c>+</c>.</summary>
    [GeneratedRegex("^[0-9][0-9A-Za-z.+-]{0,31}$")]
    private static partial Regex VersionPattern();

    /// <summary>
    /// Dotted versions compared part by part as numbers (missing parts are 0: "0.5" = "0.5.0"); a pre-release
    /// ("0.5.0-beta") comes before its release; build metadata after <c>+</c> is ignored.
    /// </summary>
    public static int CompareVersions(string a, string b)
    {
        static (string[] Parts, string? Pre) Split(string v)
        {
            var plus = v.IndexOf('+');
            if (plus >= 0) v = v[..plus];
            var dash = v.IndexOf('-');
            var pre = dash >= 0 ? v[(dash + 1)..] : null;
            var core = dash >= 0 ? v[..dash] : v;
            return (core.Split('.'), pre);
        }
        var (x, xPre) = Split(a.Trim());
        var (y, yPre) = Split(b.Trim());
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var p = i < x.Length ? x[i] : "0";
            var q = i < y.Length ? y[i] : "0";
            var order = long.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var m)
                && long.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                ? m.CompareTo(n) : string.CompareOrdinal(p, q);
            if (order != 0) return order;
        }
        if (xPre is null) return yPre is null ? 0 : 1;
        return yPre is null ? -1 : string.CompareOrdinal(xPre, yPre);
    }

    /// <summary>
    /// Whether a downloaded installer may install: its own version (<paramref name="fileVersion"/>, the ProductVersion
    /// inside the signed file; Inno's <c>AppVersion</c>, from VERSION) is the feed's <paramref name="feedVersion"/> and
    /// above <paramref name="currentVersion"/>. The feed's <c>sparkle:version</c> isn't covered by the signature, so this
    /// stops an older, genuinely signed installer relabelled as a newer one (a downgrade, repeated every day).
    /// </summary>
    public static bool AcceptVersion(string feedVersion, string? fileVersion, string currentVersion)
    {
        var own = fileVersion?.Trim();
        return !string.IsNullOrEmpty(own) && VersionPattern().IsMatch(own)
            && CompareVersions(own, feedVersion) == 0 && CompareVersions(own, currentVersion) > 0;
    }

    /// <summary>Base64 of a raw 32-byte Ed25519 public key (Config/app.env <c>SPARKLE_PUBLIC_KEY</c>, Sparkle's format).</summary>
    public static bool IsPublicKey(string publicKeyBase64) => Decode(publicKeyBase64) is { Length: PublicKeySize };

    /// <summary>
    /// Whether <paramref name="edSignature"/> (base64, Sparkle's <c>sparkle:edSignature</c>) is the Ed25519 signature of
    /// <paramref name="file"/> by the key <paramref name="publicKeyBase64"/>. Anything malformed is false.
    /// </summary>
    public static bool VerifySignature(byte[] file, string edSignature, string publicKeyBase64)
    {
        if (Decode(publicKeyBase64) is not { Length: PublicKeySize } key) return false;
        if (Decode(edSignature) is not { Length: SignatureSize } signature) return false;
        try
        {
            var verifier = new Ed25519Signer();
            verifier.Init(false, new Ed25519PublicKeyParameters(key));
            verifier.BlockUpdate(file, 0, file.Length);
            return verifier.VerifySignature(signature);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    static byte[]? Decode(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;
        try { return Convert.FromBase64String(base64.Trim()); }
        catch (FormatException) { return null; }
    }

    const int PublicKeySize = 32, SignatureSize = 64;
}

/// <summary>
/// When a downloaded, verified update installs on its own (the Mac's <c>Updater.installIfQuiet</c>): only while
/// automatic installs are on, nothing blocks it (uninstall), and <see cref="QuietInstall"/> says the user is away; a try
/// that didn't end Pinch is repeated after a minute. The waiting time counts from when this version became ready.
/// </summary>
public sealed class UpdateInstallGate
{
    public const double RetryAfter = 60;
    DateTimeOffset? readySince;
    DateTimeOffset lastAttempt = DateTimeOffset.MinValue;

    public string? ReadyVersion { get; private set; }
    /// <summary>When <see cref="ReadyVersion"/> became ready (kept in preferences so the day's patience survives a relaunch).</summary>
    public DateTimeOffset? ReadySince => readySince;

    /// <summary>
    /// <paramref name="version"/> is downloaded and verified. A version that was ready already keeps its time;
    /// otherwise <paramref name="since"/> (remembered from before a relaunch: <see cref="ReadySinceFor"/>) or now.
    /// </summary>
    public void Ready(string version, DateTimeOffset now, DateTimeOffset? since = null)
    {
        if (ReadyVersion != version) readySince = since is { } at && at <= now ? at : now;
        ReadyVersion = version;
    }

    /// <summary>
    /// When <paramref name="version"/> became ready, given what preferences remember: the remembered time for the same
    /// version (not in the future), else now (a newer version supersedes it).
    /// </summary>
    public static DateTimeOffset ReadySinceFor(string version, DateTimeOffset now, string? rememberedVersion, DateTimeOffset? rememberedSince) =>
        rememberedVersion == version && rememberedSince is { } at && at <= now ? at : now;

    /// <summary>A download remembered from before a relaunch that isn't installed yet: Pinch looks for it again at launch.</summary>
    public static bool RememberedStillAhead(string? rememberedVersion, string currentVersion) =>
        rememberedVersion is not null && UpdateFeed.CompareVersions(rememberedVersion, currentVersion) > 0;

    /// <summary>
    /// Quitting Pinch installs a ready update (Mac spec §5.10: "otherwise on quit") while automatic installs are on and
    /// nothing blocks it (uninstall). The retry pause doesn't apply: this is the last chance.
    /// </summary>
    public bool ShouldInstallOnQuit(bool installsAutomatically, bool blocked) => ReadyVersion is not null && installsAutomatically && !blocked;

    public void Clear()
    {
        ReadyVersion = null;
        readySince = null;
    }

    /// <summary>A minute since the last try (the menu's "Restart to Update" asks only this).</summary>
    public bool MayAttempt(DateTimeOffset now) => ReadyVersion is not null && (now - lastAttempt).TotalSeconds >= RetryAfter;

    public void Attempted(DateTimeOffset now) => lastAttempt = now;

    public bool ShouldInstallQuietly(double userIdleSeconds, bool hasPendingWork, bool blocked, bool installsAutomatically, DateTimeOffset now) =>
        ReadyVersion is not null && !blocked && installsAutomatically
        && QuietInstall.IsQuiet(userIdleSeconds, hasPendingWork, (now - (readySince ?? now)).TotalSeconds)
        && MayAttempt(now);
}
