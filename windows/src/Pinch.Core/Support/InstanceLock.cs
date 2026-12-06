namespace Pinch.Core;

/// <summary>One running copy per data folder: an exclusive open of the lock file, kept open for the process life.</summary>
public sealed class InstanceLock : IDisposable
{
    readonly FileStream stream;
    InstanceLock(FileStream stream) => this.stream = stream;

    /// <summary>The lock, or null when another copy holds it.</summary>
    public static InstanceLock? Acquire(string lockFile)
    {
        var dir = Path.GetDirectoryName(lockFile);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        try { return new InstanceLock(new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)); }
        catch (IOException) { return null; }
    }

    public void Dispose() => stream.Dispose();
}
