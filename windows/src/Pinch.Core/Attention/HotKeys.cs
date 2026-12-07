namespace Pinch.Core;

/// <summary>The global shortcut choices as <c>RegisterHotKey</c> wants them (Windows spec §5.6).</summary>
public static class HotKeys
{
    const uint Alt = 1, Control = 2, Shift = 4, NoRepeat = 0x4000;
    const uint Space = 0x20, J = 0x4A;

    public static (uint Modifiers, uint VirtualKey, string Label)? For(HotKeyChoice choice) => choice switch
    {
        HotKeyChoice.ControlOptionSpace => (Control | Alt | NoRepeat, Space, "Ctrl+Alt+Space"),
        HotKeyChoice.ControlOptionJ => (Control | Alt | NoRepeat, J, "Ctrl+Alt+J"),
        HotKeyChoice.CommandShiftJ => (Control | Shift | NoRepeat, J, "Ctrl+Shift+J"),
        _ => null,
    };
}
