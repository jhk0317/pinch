using System.Runtime.InteropServices;

namespace Pinch.App;

/// <summary>How long nobody has used the keyboard or mouse (the Mac's <c>userIdleSeconds</c>).</summary>
public static partial class UserActivity
{
    [StructLayout(LayoutKind.Sequential)]
    struct LASTINPUTINFO
    {
        public uint Size;
        public uint Time;
    }

    /// <summary>Seconds since the last input in this session; 0 when Windows can't say.</summary>
    public static double IdleSeconds()
    {
        var info = new LASTINPUTINFO { Size = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return 0;
        // Both are milliseconds since boot in 32 bits; unsigned subtraction survives the 49.7-day wrap.
        return unchecked((uint)Environment.TickCount - info.Time) / 1000.0;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LASTINPUTINFO info);
}
