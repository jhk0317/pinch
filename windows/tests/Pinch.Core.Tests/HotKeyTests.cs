namespace Pinch.Core.Tests;

public class HotKeyTests
{
    [Fact]
    public void ShortcutsMapToWindowsKeys()
    {
        const uint NoRepeat = 0x4000;
        Assert.Equal((1u | 2u | NoRepeat, 0x20u, "Ctrl+Alt+Space"), HotKeys.For(HotKeyChoice.ControlOptionSpace)!.Value);
        Assert.Equal((1u | 2u | NoRepeat, 0x4Au, "Ctrl+Alt+J"), HotKeys.For(HotKeyChoice.ControlOptionJ)!.Value);
        Assert.Equal((2u | 4u | NoRepeat, 0x4Au, "Ctrl+Shift+J"), HotKeys.For(HotKeyChoice.CommandShiftJ)!.Value);
        Assert.Null(HotKeys.For(HotKeyChoice.Off));
    }

    [Fact]
    public void LoginValueQuotesThePath()
    {
        const string exe = @"C:\Users\홍 길동\AppData\Local\Pinch\Pinch.exe";
        Assert.Equal($"\"{exe}\" --login", LoginItemValue.For(exe));
        Assert.True(LoginItemValue.IsOurs(LoginItemValue.For(exe), exe));
        Assert.True(LoginItemValue.IsOurs(LoginItemValue.For(exe.ToUpperInvariant()), exe));
        Assert.False(LoginItemValue.IsOurs(LoginItemValue.For(@"C:\Other\Pinch.exe"), exe));
        Assert.False(LoginItemValue.IsOurs(null, exe));
    }

    /// <summary>A name too wide for the room beside Clawd loses its end ("…"), so the rest of the row ("끝났어요!") still shows (Mac 1.0.3).</summary>
    [Fact]
    public void ANameTooWideForTheBubbleIsCutToFit()
    {
        static double Row(string name) => (new System.Globalization.StringInfo(name).LengthInTextElements + 6) * 10;   // the name plus a 6-character suffix
        Assert.Equal("71-ml-ads · 지금", BubbleText.Fitted("71-ml-ads · 지금", 400, Row));
        Assert.Equal("abcde…", BubbleText.Fitted("abcdefghij", 120, Row));
        Assert.Equal("abcde…", BubbleText.Fitted("abcde fghij", 130, Row));
        Assert.Equal("a…", BubbleText.Fitted("abcdefghij", 10, Row));
    }
}
