using System.Runtime.InteropServices;

namespace Pinch.Hook;

/// <summary>Walks up the parent chain of a process (Toolhelp snapshot: one system call, AOT-safe). Windows only.</summary>
public static partial class ProcessAncestry
{
    /// <summary>The nearest ancestor of <paramref name="pid"/> (not itself) whose executable name matches, within <paramref name="maxDepth"/> levels.</summary>
    public static int? Find(int pid, Func<string, bool> isMatch, int maxDepth = 8)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var table = Snapshot();
        var current = pid;
        var seen = new HashSet<int>();
        for (var depth = 0; depth < maxDepth; depth++)
        {
            if (!table.TryGetValue(current, out var entry) || !seen.Add(current)) return null;
            var parent = entry.Parent;
            if (parent == 0 || !table.TryGetValue(parent, out var up)) return null;
            if (isMatch(up.Name)) return parent;
            current = parent;
        }
        return null;
    }

    static unsafe Dictionary<int, (int Parent, string Name)> Snapshot()
    {
        var table = new Dictionary<int, (int, string)>();
        var handle = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return table;
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)sizeof(PROCESSENTRY32W) };
            for (var ok = Process32FirstW(handle, ref entry); ok; ok = Process32NextW(handle, ref entry))
                table[(int)entry.th32ProcessID] = ((int)entry.th32ParentProcessID, new string(entry.szExeFile));
        }
        finally { CloseHandle(handle); }
        return table;
    }

    const uint TH32CS_SNAPPROCESS = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    unsafe struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public nuint th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        public fixed char szExeFile[260];
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
