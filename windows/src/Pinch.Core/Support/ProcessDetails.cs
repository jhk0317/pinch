using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Pinch.Core;

/// <summary>
/// Another process's arguments, folder and environment, from its process parameters (what Task Manager's "Command line"
/// column and Process Explorer read). Windows only; the counterpart of the Mac's <c>ProcessInspector.arguments(of:)</c>.
/// </summary>
public sealed partial record ProcessDetails(IReadOnlyList<string> Arguments, string? Folder, IReadOnlyDictionary<string, string> Environment)
{
    /// <summary>null when the process is gone or can't be read (another user's, or elevated).</summary>
    public static ProcessDetails? Read(int pid)
    {
        if (!OperatingSystem.IsWindows() || pid <= 0 || !Environment64) return null;
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_VM_READ, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            if (NtQueryInformationProcess(process, 0, out var basic, Marshal.SizeOf<BasicInformation>(), out _) != 0 || basic.Peb == IntPtr.Zero) return null;
            // The 64-bit PEB and RTL_USER_PROCESS_PARAMETERS, unchanged since Vista.
            if (Pointer(process, basic.Peb + 0x20) is not { } parameters || Text(process, parameters + 0x70) is not { } commandLine) return null;
            var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (Pointer(process, parameters + 0x80) is { } block && Pointer(process, parameters + 0x3F0) is { } size && Bytes(process, block, (int)Math.Clamp(size, 0, 1 << 20)) is { } raw)
                foreach (var pair in new string(MemoryMarshal.Cast<byte, char>(raw)).Split('\0').TakeWhile(p => p.Length > 0))
                    if (pair.IndexOf('=', 1) is > 0 and var cut) environment[pair[..cut]] = pair[(cut + 1)..];
            return new ProcessDetails(Split(commandLine).Skip(1).ToList(), FolderText(process, parameters + 0x38), environment);
        }
        finally { CloseHandle(process); }
    }

    /// <summary><c>codex app-server</c>: the shared background server, or the one VS Code or the Codex app starts.</summary>
    public static bool IsCodexServer(int pid) => Read(pid)?.Arguments.Contains("app-server") ?? false;

    /// <summary>The <c>codex</c> programs running in a terminal, with what tells their tab.</summary>
    public static IReadOnlyList<TerminalProcess> CodexTerminals()
    {
        var found = new List<TerminalProcess>();
        foreach (var process in Process.GetProcessesByName("codex"))
            using (process)
                if (Read(process.Id) is { Folder: { } folder } details && CodexTerminal.IsInteractive(details.Arguments))
                    found.Add(new TerminalProcess(process.Id, folder, details.Environment));
        return found;
    }

    static bool Environment64 => System.Environment.Is64BitProcess;

    static byte[]? Bytes(IntPtr process, long address, int count)
    {
        var buffer = new byte[count];
        return ReadProcessMemory(process, (IntPtr)address, buffer, count, out var read) && read == count ? buffer : null;
    }

    static long? Pointer(IntPtr process, long address) => Bytes(process, address, 8) is { } raw ? BitConverter.ToInt64(raw) : null;

    /// <summary>A UNICODE_STRING: its length in bytes, then the pointer to it.</summary>
    static string? Text(IntPtr process, long address) =>
        Bytes(process, address, 16) is { } raw && Bytes(process, BitConverter.ToInt64(raw, 8), BitConverter.ToUInt16(raw)) is { } text
            ? new string(MemoryMarshal.Cast<byte, char>(text)) : null;

    /// <summary>
    /// A process replaces its folder's text while it starts and when it moves, and for a moment the pointer leads to memory
    /// already freed (seen 1 in 20 times under load, right after the start): only a whole path counts.
    /// </summary>
    static string? FolderText(IntPtr process, long address)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (Text(process, address) is { } text && !text.Contains('\0') && Path.IsPathFullyQualified(text)) return text;
            Thread.Sleep(2);
        }
        return null;
    }

    static string[] Split(string commandLine)
    {
        var list = CommandLineToArgvW(commandLine, out var count);
        if (list == IntPtr.Zero) return [];
        try { return Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(list, i * IntPtr.Size)) ?? "").ToArray(); }
        finally { Marshal.FreeHGlobal(list); }   // LocalFree
    }

    const uint PROCESS_VM_READ = 0x10, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    struct BasicInformation
    {
        public IntPtr ExitStatus, Peb, AffinityMask, BasePriority, UniqueProcessId, ParentProcessId;
    }

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadProcessMemory(IntPtr process, IntPtr address, [Out] byte[] buffer, nint size, out nint read);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(IntPtr process, int kind, out BasicInformation information, int size, out int returned);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CommandLineToArgvW(string commandLine, out int count);
}
