using System.Text;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Pinch.Core;

namespace Pinch.Core.Tests;

/// <summary>
/// The Windows half of the Mac's feed (Plan 5 Task 2): the item for Windows, its EdDSA signature (the Mac's key format:
/// base64 of the raw 32-byte public key, like Sparkle's <c>sign_update</c>), and when a downloaded update installs.
/// </summary>
public class UpdateFeedTests
{
    /// <summary>What <c>generate_appcast</c> writes for the DMG, plus the Windows item Task 3's release step adds.</summary>
    static string Feed(params (string Version, string Os, string Url)[] items)
    {
        var body = new StringBuilder();
        foreach (var (version, os, url) in items)
        {
            var osAttribute = os.Length > 0 ? $" sparkle:os=\"{os}\"" : "";
            body.Append($"""
                    <item>
                        <title>{version}</title>
                        <pubDate>Mon, 07 Dec 2026 10:00:00 +0000</pubDate>
                        <sparkle:version>{version}</sparkle:version>
                        <sparkle:shortVersionString>{version}</sparkle:shortVersionString>
                        <sparkle:minimumSystemVersion>14.0</sparkle:minimumSystemVersion>
                        <enclosure url="{url}" length="1234"{osAttribute} type="application/octet-stream" sparkle:edSignature="c2lnLXt7dmVyc2lvbn19"/>
                    </item>

            """);
        }
        return $"""
            <?xml version="1.0" standalone="yes"?>
            <rss xmlns:sparkle="http://www.andymatuschak.org/xml-namespaces/sparkle" version="2.0">
                <channel>
                    <title>Pinch</title>
            {body}    </channel>
            </rss>
            <!-- sparkle-signatures:
            edSignature: AAAA
            length: 1
            -->
            """;
    }

    const string Dmg = "https://github.com/jhk0317/pinch/releases/download/v0.5.0/Pinch-0.5.0.dmg";
    const string Exe = "https://github.com/jhk0317/pinch/releases/download/v0.5.0/Pinch-0.5.0-setup.exe";

    [Fact]
    public void PicksTheWindowsItem()
    {
        var item = UpdateFeed.PickWindowsItem(Feed(("0.5.0", "", Dmg), ("0.5.0", "windows", Exe)), "0.4.4");
        Assert.NotNull(item);
        Assert.Equal("0.5.0", item.Value.Version);
        Assert.Equal(Exe, item.Value.Url);
        Assert.Equal("c2lnLXt7dmVyc2lvbn19", item.Value.EdSignature);
        Assert.Equal(1234, item.Value.Length);
    }

    [Fact]
    public void AMacOnlyFeedHasNothingForWindows()
    {
        Assert.Null(UpdateFeed.PickWindowsItem(Feed(("0.5.0", "", Dmg), ("0.5.1", "macos", Dmg)), "0.4.4"));
    }

    [Fact]
    public void PicksTheNewestWindowsItem()
    {
        var feed = Feed(("0.5.0", "windows", Exe), ("0.10.0", "windows", Exe.Replace("0.5.0", "0.10.0")), ("0.9.9", "windows", Exe));
        Assert.Equal("0.10.0", UpdateFeed.PickWindowsItem(feed, "0.4.4")?.Version);
    }

    [Fact]
    public void IgnoresOlderOrEqual()
    {
        var feed = Feed(("0.5.0", "", Dmg), ("0.4.4", "windows", Exe), ("0.4.3", "windows", Exe), ("0.4", "windows", Exe));
        Assert.Null(UpdateFeed.PickWindowsItem(feed, "0.4.4"));
        Assert.Null(UpdateFeed.PickWindowsItem(Feed(("0.5.0", "windows", Exe)), "0.5.0"));
        Assert.Null(UpdateFeed.PickWindowsItem(Feed(("0.5.0", "windows", Exe)), "1.0"));
    }

    [Fact]
    public void ABrokenOrHostileFeedOffersNothing()
    {
        Assert.Null(UpdateFeed.PickWindowsItem("<html>not found</html>", "0.4.4"));
        Assert.Null(UpdateFeed.PickWindowsItem("<rss><channel><item>", "0.4.4"));
        // A DTD (entity expansion) is refused, not parsed.
        const string dtd = """<?xml version="1.0"?><!DOCTYPE rss [<!ENTITY a "aaaa">]><rss><channel/></rss>""";
        Assert.Null(UpdateFeed.PickWindowsItem(dtd, "0.4.4"));
        // An item without a signature, a URL that isn't http(s), or a version with a path in it is passed over.
        Assert.Null(UpdateFeed.PickWindowsItem(Feed(("0.5.0", "windows", Exe)).Replace(" sparkle:edSignature=\"c2lnLXt7dmVyc2lvbn19\"", ""), "0.4.4"));
        Assert.Null(UpdateFeed.PickWindowsItem(Feed(("0.5.0", "windows", "file:///C:/Windows/System32/calc.exe")), "0.4.4"));
        Assert.Null(UpdateFeed.PickWindowsItem(Feed(("0.5.0/../../x", "windows", Exe)), "0.4.4"));
    }

    [Theory]
    [InlineData("0.4.4", "0.4.5", -1)]
    [InlineData("0.4.10", "0.4.9", 1)]
    [InlineData("0.5", "0.5.0", 0)]
    [InlineData("1.0", "0.99.99", 1)]
    [InlineData("0.5.0-beta", "0.5.0", -1)]
    public void ComparesVersionsByNumber(string a, string b, int expected)
    {
        Assert.Equal(expected, Math.Sign(UpdateFeed.CompareVersions(a, b)));
    }

    static (string PublicKey, Func<byte[], string> Sign) ThrowawayKey()
    {
        var key = new Ed25519PrivateKeyParameters(new SecureRandom());
        var publicKey = Convert.ToBase64String(key.GeneratePublicKey().GetEncoded());
        return (publicKey, data =>
        {
            var signer = new Ed25519Signer();
            signer.Init(true, key);
            signer.BlockUpdate(data, 0, data.Length);
            return Convert.ToBase64String(signer.GenerateSignature());
        });
    }

    [Fact]
    public void GoodSignatureIsAccepted()
    {
        var (publicKey, sign) = ThrowawayKey();
        var installer = Encoding.UTF8.GetBytes("MZ pretend installer");
        Assert.True(UpdateFeed.VerifySignature(installer, sign(installer), publicKey));
    }

    [Fact]
    public void BadSignatureIsRejected()
    {
        var (publicKey, sign) = ThrowawayKey();
        var installer = Encoding.UTF8.GetBytes("MZ pretend installer");
        var signature = sign(installer);
        var tampered = (byte[])installer.Clone();
        tampered[^1] ^= 1;
        Assert.False(UpdateFeed.VerifySignature(tampered, signature, publicKey));
        // Another key's signature, and broken inputs, are refused without throwing.
        var (otherKey, _) = ThrowawayKey();
        Assert.False(UpdateFeed.VerifySignature(installer, signature, otherKey));
        Assert.False(UpdateFeed.VerifySignature(installer, "", publicKey));
        Assert.False(UpdateFeed.VerifySignature(installer, "not base64!", publicKey));
        Assert.False(UpdateFeed.VerifySignature(installer, Convert.ToBase64String(new byte[64]), publicKey));
        Assert.False(UpdateFeed.VerifySignature(installer, signature, Convert.ToBase64String(new byte[16])));
        Assert.False(UpdateFeed.VerifySignature(installer, signature, ""));
    }

    [Theory]
    // The signed installer's own version (Inno's ProductVersion, from VERSION) must be the feed's and above this copy's:
    // the feed's sparkle:version isn't signed, so an older signed installer relabelled "99.0" is refused.
    [InlineData("0.5.0", "0.5.0", "0.4.4", true)]
    [InlineData("0.5.0", "0.5", "0.4.4", true)]
    [InlineData("99.0", "0.4.3", "0.4.4", false)]
    [InlineData("99.0", "0.5.0", "0.4.4", false)]
    [InlineData("0.4.4", "0.4.4", "0.4.4", false)]
    [InlineData("0.5.0", "0.4.0", "0.4.4", false)]
    [InlineData("0.5.0", null, "0.4.4", false)]
    [InlineData("0.5.0", "", "0.4.4", false)]
    [InlineData("0.5.0", " 0.5.0 ", "0.4.4", true)]
    public void AcceptsOnlyTheSignedFilesOwnNewerVersion(string feedVersion, string? fileVersion, string currentVersion, bool expected)
    {
        Assert.Equal(expected, UpdateFeed.AcceptVersion(feedVersion, fileVersion, currentVersion));
    }

    [Fact]
    public void TheMacsPublicKeyHasTheRightShape()
    {
        // Config/app.env's SPARKLE_PUBLIC_KEY: base64 of the raw 32-byte Ed25519 key.
        Assert.True(UpdateFeed.IsPublicKey("Uw9cfXkoaqgTjJBdQ76E6DwVgm7x0C6hQ/Y95Y/c9X4="));
        Assert.False(UpdateFeed.IsPublicKey("Uw9cfXkoaqgTjJBdQ76E6DwVgm7x0C6h"));
        Assert.False(UpdateFeed.IsPublicKey("not a key"));
    }

    [Fact]
    public void UpdateWaitsForQuiet()
    {
        var t0 = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        var gate = new UpdateInstallGate();
        // Nothing ready: nothing installs.
        Assert.False(gate.ShouldInstallQuietly(3600, false, false, true, t0));
        gate.Ready("0.5.0", t0);
        // The user is here, or alerts wait, or uninstall runs, or automatic installs are off: wait.
        Assert.False(gate.ShouldInstallQuietly(QuietInstall.AwayThreshold - 1, false, false, true, t0.AddMinutes(1)));
        Assert.False(gate.ShouldInstallQuietly(QuietInstall.AwayThreshold, true, false, true, t0.AddMinutes(1)));
        Assert.False(gate.ShouldInstallQuietly(QuietInstall.AwayThreshold, false, true, true, t0.AddMinutes(1)));
        Assert.False(gate.ShouldInstallQuietly(QuietInstall.AwayThreshold, false, false, false, t0.AddMinutes(1)));
        // Away 10 minutes with nothing to show: install.
        Assert.True(gate.ShouldInstallQuietly(QuietInstall.AwayThreshold, false, false, true, t0.AddMinutes(1)));
        // A try that didn't end Pinch is retried only after a minute.
        gate.Attempted(t0.AddMinutes(1));
        Assert.False(gate.ShouldInstallQuietly(QuietInstall.AwayThreshold, false, false, true, t0.AddMinutes(1.5)));
        Assert.True(gate.ShouldInstallQuietly(QuietInstall.AwayThreshold, false, false, true, t0.AddMinutes(2)));
        // After a day of waiting, alerts no longer hold it back, but the user must be away 30 minutes.
        var day = t0.AddSeconds(QuietInstall.Patience);
        Assert.False(gate.ShouldInstallQuietly(QuietInstall.LongAwayThreshold - 1, true, false, true, day));
        Assert.True(gate.ShouldInstallQuietly(QuietInstall.LongAwayThreshold, true, false, true, day));
        // The same version found ready again keeps its waiting time; a newer one starts over.
        gate.Ready("0.5.0", day);
        Assert.True(gate.ShouldInstallQuietly(QuietInstall.LongAwayThreshold, true, false, true, day));
        gate.Ready("0.5.1", day);
        Assert.False(gate.ShouldInstallQuietly(QuietInstall.LongAwayThreshold, true, false, true, day));
        Assert.Equal("0.5.1", gate.ReadyVersion);
    }

    /// <summary>
    /// The feed the release writes (Task 3): <c>testdata/appcast/with-windows.xml</c> is scripts/appcast-add-windows.py's
    /// output on the real 0.4.4 feed (CI checks it still is). Windows takes the added item; the Mac's DMG stays first.
    /// </summary>
    [Fact]
    public void ReadsTheFeedTheReleaseWrites()
    {
        string? dir = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && dir is null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "testdata", "appcast");
            if (Directory.Exists(candidate)) dir = candidate;
        }
        Assert.NotNull(dir);
        var feed = File.ReadAllText(Path.Combine(dir, "with-windows.xml"));
        var item = UpdateFeed.PickWindowsItem(feed, "0.4.3");
        Assert.NotNull(item);
        Assert.Equal("0.4.4", item.Value.Version);
        Assert.Equal("https://github.com/jhk0317/pinch/releases/download/v0.4.4/Pinch-0.4.4-setup.exe", item.Value.Url);
        Assert.Equal(64, Convert.FromBase64String(item.Value.EdSignature).Length);
        Assert.Equal(41234567, item.Value.Length);
        Assert.Null(UpdateFeed.PickWindowsItem(feed, "0.4.4"));
        Assert.True(feed.IndexOf("Pinch-0.4.4.dmg", StringComparison.Ordinal) < feed.IndexOf("sparkle:os=\"windows\"", StringComparison.Ordinal));
        // The feed generate_appcast wrote has nothing for Windows.
        Assert.Null(UpdateFeed.PickWindowsItem(File.ReadAllText(Path.Combine(dir, "mac-only.xml")), "0.0.1"));
    }

    [Fact]
    public void ReadyTimeSurvivesARelaunchForTheSameVersion()
    {
        var t0 = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        var later = t0.AddHours(20);
        // Remembered in preferences for 0.5.0 since t0: after a relaunch the same version keeps that time...
        Assert.Equal(t0, UpdateInstallGate.ReadySinceFor("0.5.0", later, "0.5.0", t0));
        // ...a different version (superseded), nothing remembered, or a time in the future (clock moved) starts now.
        Assert.Equal(later, UpdateInstallGate.ReadySinceFor("0.5.1", later, "0.5.0", t0));
        Assert.Equal(later, UpdateInstallGate.ReadySinceFor("0.5.0", later, null, null));
        Assert.Equal(later, UpdateInstallGate.ReadySinceFor("0.5.0", later, "0.5.0", later.AddHours(1)));

        // A gate made ready again after the relaunch with the remembered time reaches the day's patience on time.
        var gate = new UpdateInstallGate();
        gate.Ready("0.5.0", t0.AddSeconds(QuietInstall.Patience), UpdateInstallGate.ReadySinceFor("0.5.0", later, "0.5.0", t0));
        Assert.Equal(t0, gate.ReadySince);
        Assert.True(gate.ShouldInstallQuietly(QuietInstall.LongAwayThreshold, true, false, true, t0.AddSeconds(QuietInstall.Patience)));
    }

    [Theory]
    [InlineData("0.5.0", "0.4.4", true)]
    [InlineData("0.4.4", "0.4.4", false)]
    [InlineData("0.4.0", "0.4.4", false)]
    [InlineData(null, "0.4.4", false)]
    public void ARememberedDownloadIsLookedForAgainAtLaunchUntilInstalled(string? remembered, string current, bool expected)
    {
        Assert.Equal(expected, UpdateInstallGate.RememberedStillAhead(remembered, current));
    }

    [Fact]
    public void AReadyUpdateInstallsOnQuit()
    {
        var gate = new UpdateInstallGate();
        var now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        Assert.False(gate.ShouldInstallOnQuit(true, false));
        gate.Ready("0.5.0", now);
        Assert.True(gate.ShouldInstallOnQuit(true, false));
        // Automatic installs off, or uninstalling: quit just quits. A failed try a moment ago doesn't hold it back.
        Assert.False(gate.ShouldInstallOnQuit(false, false));
        Assert.False(gate.ShouldInstallOnQuit(true, true));
        gate.Attempted(now);
        Assert.True(gate.ShouldInstallOnQuit(true, false));
    }
}
