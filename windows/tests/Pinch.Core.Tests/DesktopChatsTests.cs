namespace Pinch.Core.Tests;

/// <summary>
/// The Claude desktop app's window title is "chat — Claude" (seen in 20.3155.1.0, 2026-12-28), "Claude" with no chat
/// on screen, and always "Claude" in versions that don't name chats.
/// </summary>
public class DesktopChatsTests
{
    [Theory]
    [InlineData("hello.txt file creation — Claude", "hello.txt file creation")]
    [InlineData("맥 — 윈도우 이식 — Claude", "맥 — 윈도우 이식")]
    [InlineData("Claude — Claude", "Claude")]
    [InlineData("Claude", null)]
    [InlineData(" — Claude", null)]
    [InlineData("Approve Claude", null)]
    public void TheTitleNamesTheChatOnScreen(string title, string? chat) => Assert.Equal(chat, DesktopChats.OnScreen(title));

    [Fact]
    public void OnlyTheChatOnScreenWasSeen()
    {
        const string title = "Red or blue question — Claude";
        Assert.True(DesktopChats.Shows(title, ["Red or blue question"], appNamesChats: true));
        Assert.False(DesktopChats.Shows(title, ["hello.txt file creation"], appNamesChats: true));
        Assert.False(DesktopChats.Shows(title, ["Red or blue"], appNamesChats: true));   // part of a name is another chat's
        Assert.True(DesktopChats.Shows(title, ["api", "Red or blue question"], appNamesChats: true));
    }

    [Fact]
    public void WithNoChatOnScreenNoneWasSeen() =>
        Assert.False(DesktopChats.Shows("Claude", ["Red or blue question"], appNamesChats: true));

    /// <summary>A version that never names a chat: using its window has to do, or only a click would clear the alert.</summary>
    [Fact]
    public void AnAppThatDoesNotNameChatsCountsForAll() =>
        Assert.True(DesktopChats.Shows("Claude", ["Red or blue question"], appNamesChats: false));

    /// <summary>The app cuts the name at 80 characters, the last one "…".</summary>
    [Fact]
    public void ALongNameIsCutInTheTitle()
    {
        var name = string.Concat(Enumerable.Repeat("0123456789", 9));
        Assert.True(DesktopChats.Shows(name[..79] + "… — Claude", [name], appNamesChats: true));
        Assert.False(DesktopChats.Shows(name[..79] + "… — Claude", ["x" + name], appNamesChats: true));
        Assert.True(DesktopChats.Shows(new string('가', 78) + "… — Claude", [new string('가', 78) + " " + new string('나', 9)], appNamesChats: true));
        Assert.False(DesktopChats.Shows("Wait… — Claude", ["Wait for the build"], appNamesChats: true));   // its own "…", not a cut
        Assert.True(DesktopChats.Shows("Wait… — Claude", ["Wait…"], appNamesChats: true));
    }

    /// <summary>The app drops invisible characters and joins runs of spaces.</summary>
    [Theory]
    [InlineData("a b", "a  b")]
    [InlineData("a b", "a\u200Bb")]
    [InlineData("done ✔", "done ✔\uFE0F")]
    [InlineData("👩\u200D💻 pair", "👩\u200D💻 pair")]
    public void TheAppsTidyingOfTheNameDoesNotMatter(string shown, string name) =>
        Assert.True(DesktopChats.Shows(shown + " — Claude", [name], appNamesChats: true));

    [Theory]
    [InlineData("312ba6fe-76f6-4750-923a-df6730603a48", "claude://resume?session=312ba6fe-76f6-4750-923a-df6730603a48")]
    [InlineData("not-a-session", null)]
    [InlineData("312ba6fe-76f6-4750-923a-df6730603a48&x=1", null)]
    [InlineData("", null)]
    public void OnlyASessionIdMakesALink(string id, string? link) => Assert.Equal(link, DesktopChats.Link(id));
}
