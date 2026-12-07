namespace Pinch.Core;

/// <summary>One running copy per data folder: an exclusive open of the lock file, kept open for the process life.</summary>
public sealed class InstanceLock : IDisposable
{
    readonly FileStream stream;
    InstanceLock(FileStream stream) => this.stream = stream;

    const int ErrorSharingViolation = 32, ErrorLockViolation = 33;

    /// <summary>
    /// The lock, or null when another copy holds it (a sharing or lock violation). Any other failure (no access, a
    /// broken path, a disk error) throws, so the caller can log it and run rather than claim another copy is running.
    /// </summary>
    public static InstanceLock? Acquire(string lockFile)
    {
        var dir = Path.GetDirectoryName(lockFile);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        try { return new InstanceLock(new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)); }
        catch (IOException e) when ((e.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation) { return null; }
    }

    public void Dispose() => stream.Dispose();
}
