namespace Pinch.Core.Tests;

public class InstanceLockTests
{
    [Fact]
    public void SecondLockFails()
    {
        var file = Path.Combine(Path.GetTempPath(), "pinch-lock-" + Guid.NewGuid().ToString("N"), ".lock");
        try
        {
            var first = InstanceLock.Acquire(file);
            Assert.NotNull(first);
            Assert.Null(InstanceLock.Acquire(file));
            first!.Dispose();
            using var again = InstanceLock.Acquire(file);
            Assert.NotNull(again);
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch { } }
    }

    /// <summary>Only a lock another copy holds means "already running"; any other failure is the caller's to log and survive.</summary>
    [Fact]
    public void OtherOpenFailuresThrow()
    {
        var dir = Directory.CreateTempSubdirectory("pinch-lock-").FullName;
        try
        {
            Assert.ThrowsAny<IOException>(() => InstanceLock.Acquire(Path.Combine(dir, "bad<name>.lock")));
            var notADir = Path.Combine(dir, "file");
            File.WriteAllText(notADir, "");
            Assert.ThrowsAny<IOException>(() => InstanceLock.Acquire(Path.Combine(notADir, ".lock")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
