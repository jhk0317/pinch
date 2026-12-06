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
}
