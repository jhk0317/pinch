using System.Runtime.InteropServices;

namespace Pinch.App.Native;

/// <summary>
/// How many blocks of native memory are in use, for the self-test. Pinch runs for weeks, and what a Windows component
/// leaves behind shows neither in the .NET heap nor soon in the process's size (docs/verification.md, "Memory on Windows").
/// </summary>
public static partial class HeapBlocks
{
    public static int Count()
    {
        for (var i = 0; i < 2; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        var heaps = new IntPtr[256];
        var count = 0;
        foreach (var heap in heaps.Take((int)Math.Min(GetProcessHeaps((uint)heaps.Length, heaps), (uint)heaps.Length)))
        {
            if (!HeapLock(heap)) continue;
            var entry = new Entry();
            while (HeapWalk(heap, ref entry))
                if ((entry.Flags & Busy) != 0) count++;
            HeapUnlock(heap);
        }
        return count;
    }

    const ushort Busy = 4;   // PROCESS_HEAP_ENTRY_BUSY

    [StructLayout(LayoutKind.Sequential)]
    struct Entry
    {
        public IntPtr Data;
        public uint Size;
        public byte Overhead, Region;
        public ushort Flags;
        public long A, B, C;
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetProcessHeaps(uint count, [Out] IntPtr[] heaps);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool HeapWalk(IntPtr heap, ref Entry entry);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool HeapLock(IntPtr heap);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool HeapUnlock(IntPtr heap);
}
