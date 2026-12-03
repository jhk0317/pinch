using System.Text;

namespace Pinch.Core.Tests;

/// <summary>Reading and writing a real settings.json on disk (spec §6.3, §6.4).</summary>
public sealed class SettingsFileTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("pinch-settings-").FullName;
    const string Helper = "C:/Users/홍 길동/AppData/Local/Pinch/bin/notifier-hook.exe";

    public void Dispose() => Directory.Delete(dir, recursive: true);

    string PathOf(string name) => Path.Combine(dir, name);

    [Fact]
    public void InstallKeepsCrlfAndDropsBom()
    {
        var path = PathOf("settings.json");
        var original = "{\r\n  \"model\": \"opus\",\r\n  \"hooks\": {\r\n    \"Stop\": [\r\n      {\r\n        \"hooks\": [\r\n          {\r\n            \"type\": \"command\",\r\n            \"command\": \"C:/tools/mine.exe\"\r\n          }\r\n        ]\r\n      }\r\n    ]\r\n  },\r\n  \"permissions\": {}\r\n}\r\n";
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(original)]);

        var file = new SettingsFile(path);
        var read = file.Read()!;
        file.Write(HookInstaller.Install(read.Text, HookInstaller.WindowsEntry(Helper)), read, UnixTime.FromSeconds(1_800_000_000));

        var bytes = File.ReadAllBytes(path);
        Assert.Equal((byte)'{', bytes[0]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));   // every line ends in CRLF
        Assert.Contains("C:/tools/mine.exe", text);
        Assert.Contains(Helper, text);
        var keys = OrderedJson.TryParse(text)!.AsObject().Select(p => p.Key).ToArray();
        Assert.Equal(["model", "hooks", "permissions"], keys);
        Assert.Single(Directory.GetFiles(dir, "settings.json.bak-*"));
    }

    [Fact]
    public void InstallThenUninstallGivesTheSameBytesBack()
    {
        var path = PathOf("settings.json");
        var original = "{\r\n  \"model\": \"opus\"\r\n}\r\n";
        File.WriteAllText(path, original);
        var file = new SettingsFile(path);
        var read = file.Read()!;
        file.Write(HookInstaller.Install(read.Text, HookInstaller.WindowsEntry(Helper)), read, UnixTime.FromSeconds(1));
        var again = file.Read()!;
        file.Write(HookInstaller.Uninstall(again.Text, HookInstaller.Marker), again, UnixTime.FromSeconds(2));
        Assert.Equal(original, File.ReadAllText(path));
    }

    [Fact]
    public void BrokenJsonStopsInstall()
    {
        var path = PathOf("settings.json");
        File.WriteAllText(path, "{ \"model\": ");
        var e = Assert.Throws<InstallerException>(() => HookInstaller.Install(new SettingsFile(path).Read()!.Text, HookInstaller.WindowsEntry(Helper)));
        Assert.Equal("invalidJSON", e.Code);
    }

    [Fact]
    public void AMissingFileReadsAsNullAndIsCreatedWithoutABackup()
    {
        var path = Path.Combine(dir, "new", ".claude", "settings.json");
        var file = new SettingsFile(path);
        Assert.Null(file.Read());
        Assert.Null(file.Write(HookInstaller.Install(null, HookInstaller.WindowsEntry(Helper)), null, UnixTime.FromSeconds(1)));
        Assert.True(File.Exists(path));
        Assert.Equal((byte)'{', File.ReadAllBytes(path)[0]);
    }

    [Fact]
    public void ASecondBackupInTheSameSecondGetsItsOwnName()
    {
        var path = PathOf("settings.json");
        File.WriteAllText(path, "{}\n");
        var file = new SettingsFile(path);
        var now = UnixTime.FromSeconds(1_800_000_000);
        var first = file.Write("{\n  \"a\": 1\n}\n", file.Read(), now);
        var second = file.Write("{\n  \"a\": 2\n}\n", file.Read(), now);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first, second);
        Assert.Equal("{}\n", File.ReadAllText(first!));
    }
}

public sealed class SettingsFileLinkTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("pinch-link-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public void WritesThroughASymlink()
    {
        var real = Path.Combine(dir, "dotfiles-settings.json");
        File.WriteAllText(real, "{}\n");
        var link = Path.Combine(dir, "settings.json");
        try { File.CreateSymbolicLink(link, real); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }   // Windows without the privilege
        var file = new SettingsFile(link);
        file.Write("{\n  \"a\": 1\n}\n", file.Read(), UnixTime.FromSeconds(1));
        Assert.NotNull(new FileInfo(link).LinkTarget);
        Assert.Equal("{\n  \"a\": 1\n}\n", File.ReadAllText(real));
    }
}
