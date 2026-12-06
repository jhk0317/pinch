using System.Runtime.InteropServices;
using Pinch.App.Native;

namespace Pinch.App;

/// <summary>
/// Whether the screen is mirrored or presented right now (Mac <c>ScreenShareDetector</c>, Windows spec §5.4): the
/// displays in Duplicate mode (Win+P, <c>QueryDisplayConfig</c> topology clone) or presentation mode
/// (<c>SHQueryUserNotificationState</c> = <c>QUNS_PRESENTATION_MODE</c>). Not <c>QUNS_BUSY</c> (any full-screen video)
/// and not Do Not Disturb. Windows has no API for "a meeting app is sharing the screen", so that alone isn't detected.
/// </summary>
public static partial class ScreenShareDetector
{
    const uint QdcDatabaseCurrent = 0x4;
    const int TopologyClone = 0x2;
    const int ErrorSuccess = 0;
    // sizeof(DISPLAYCONFIG_PATH_INFO) and sizeof(DISPLAYCONFIG_MODE_INFO): only the topology is read, so raw buffers do.
    const int PathInfoSize = 72, ModeInfoSize = 64;

    public static bool IsActive() => IsDuplicated() || IsPresenting();

    public static bool IsPresenting() =>
        Win32.SHQueryUserNotificationState(out var state) == 0 && state == Win32.QUNS_PRESENTATION_MODE;

    public static unsafe bool IsDuplicated()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (GetDisplayConfigBufferSizes(QdcDatabaseCurrent, out var paths, out var modes) != ErrorSuccess) return false;
            var pathBuffer = new byte[Math.Max(1, paths) * PathInfoSize];
            var modeBuffer = new byte[Math.Max(1, modes) * ModeInfoSize];
            int topology;
            int result;
            fixed (byte* p = pathBuffer)
            fixed (byte* m = modeBuffer)
                result = QueryDisplayConfig(QdcDatabaseCurrent, ref paths, p, ref modes, m, &topology);
            if (result == ErrorSuccess) return topology == TopologyClone;
            if (result != 122) return false;   // ERROR_INSUFFICIENT_BUFFER: the displays changed in between, ask again
        }
        return false;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [LibraryImport("user32.dll")]
    private static unsafe partial int QueryDisplayConfig(uint flags, ref uint pathCount, byte* paths, ref uint modeCount, byte* modes, int* topology);
}
