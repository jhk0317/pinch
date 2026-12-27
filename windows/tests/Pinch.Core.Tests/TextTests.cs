using System.Globalization;
using Pinch.Core.Tests.Vectors;

namespace Pinch.Core.Tests;

public class TextTests
{
    static string Resources => Path.GetFullPath(Path.Combine(VectorFile.Directory, "..", "..", "Resources"));
    static readonly Strings En = Strings.Load(Resources, new CultureInfo("en-US"));
    static readonly Strings Ko = Strings.Load(Resources, new CultureInfo("ko-KR"));
    static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 42, 0, TimeSpan.FromHours(9));

    [Fact]
    public void StringsPickTheUiLanguage()
    {
        Assert.Equal("Done", En.T("state.done"));
        Assert.Equal("끝남", Ko.T("state.done"));
        Assert.Equal("en", Strings.Load(Resources, new CultureInfo("fr-FR")).Language);
    }

    [Fact]
    public void StringsFallBackToEnglishThenKey()
    {
        var parsed = Strings.Parse("\"only.ko\" = \"한국어\";", "\"only.en\" = \"English\";\n\"only.ko\" = \"x\";", "ko");
        Assert.Equal("한국어", parsed.T("only.ko"));
        Assert.Equal("English", parsed.T("only.en"));
        Assert.Equal("no.such.key", parsed.T("no.such.key"));
    }

    [Fact]
    public void StringsParseCommentsAndEscapes()
    {
        var parsed = Strings.Parse("/* a\n comment */\n// line\n\"a\" = \"say \\\"hi\\\"\\nnext\";\n\"b\"=\"x;y\";", "", "ko");
        Assert.Equal("say \"hi\"\nnext", parsed.T("a"));
        Assert.Equal("x;y", parsed.T("b"));
    }

    [Fact]
    public void StringsFormatPositionalArgs()
    {
        var parsed = Strings.Parse("\"p\" = \"%2$@ then %1$d\";\n\"s\" = \"%@ is %d%%\";", "", "en");
        Assert.Equal("b then 3", parsed.F("p", 3, "b"));
        Assert.Equal("Clawd is 42%", parsed.F("s", "Clawd", 42));
    }

    [Fact]
    public void NewWindowsKeysExistInBothLanguages()
    {
        foreach (var key in new[] { "taskbar.session", "taskbar.weekly", "duration.d", "duration.dh", "duration.h", "duration.hm", "duration.m",
                                    "tray.tooltip", "settings.taskbarStyle", "settings.taskbarStyle.detailed", "settings.taskbarStyle.compact",
                                    "settings.sharing.windowsNote", "settings.environments", "settings.environments.windows",
                                    "settings.environments.installed", "settings.taskbarStyle.trayOnly", "codex.trust.step2.windows",
                                    "settings.menuBar.windows", "settings.menuBar.layout.windows", "settings.usage.menuBar.any.windows" })
        {
            Assert.NotEqual(key, En.T(key));
            Assert.NotEqual(key, Ko.T(key));
        }
    }

    [Theory]
    [InlineData("menu.empty")]
    [InlineData("onboarding.title")]
    [InlineData("onboarding.step1.body")]
    [InlineData("onboarding.notConnected")]
    public void WordsFollowTheToolsInUse(string key)
    {
        foreach (var words in new[] { En, Ko })
        {
            Assert.Equal(words.T(key), words.T(key, [Agent.Claude]));
            Assert.Equal(words.T(key + ".codex"), words.T(key, [Agent.Codex]));
            Assert.Equal(words.T(key + ".both"), words.T(key, [Agent.Claude, Agent.Codex]));
            Assert.Equal(3, new[] { words.T(key, [Agent.Claude]), words.T(key, [Agent.Codex]), words.T(key, [Agent.Claude, Agent.Codex]) }.Distinct().Count());
        }
    }

    [Theory]
    [InlineData(80 * 60, "1h 20m", "1시간 20분")]
    [InlineData(30, "1m", "1분")]
    [InlineData(59 * 60 + 59, "59m", "59분")]
    [InlineData(3600, "1h", "1시간")]
    [InlineData(2 * 86400 + 4 * 3600 + 5 * 60, "2d 4h", "2일 4시간")]
    [InlineData(2 * 86400 + 5 * 60, "2d", "2일")]
    public void DurationShowsTwoLargestUnits(int seconds, string en, string ko)
    {
        Assert.Equal(en, UsageText.Duration(TimeSpan.FromSeconds(seconds), En));
        Assert.Equal(ko, UsageText.Duration(TimeSpan.FromSeconds(seconds), Ko));
    }

    [Fact]
    public void DayUsesRegionalFormat()
    {
        var monday = new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.FromHours(9));
        Assert.Equal("월 오전 9:00", UsageText.Day(monday, new CultureInfo("ko-KR"), Seoul));
        Assert.Equal("Mon 9:00 AM", UsageText.Day(monday, new CultureInfo("en-US"), Seoul));
        Assert.Equal("Mon 09:00", UsageText.Day(monday, new CultureInfo("en-GB"), Seoul));
    }

    static readonly TimeZoneInfo Seoul = TimeZoneInfo.CreateCustomTimeZone("Test Seoul", TimeSpan.FromHours(9), "Seoul", "Seoul");

    /// <summary>User report: the weekly reset showed in UTC. Claude's reset times arrive in UTC; the words use the user's clock.</summary>
    [Fact]
    public void WeeklyResetShowsTheUsersClockNotUtc()
    {
        var utcMidnight = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal("월 오전 9:00", UsageText.Day(utcMidnight, new CultureInfo("ko-KR"), Seoul));
        Assert.Equal("Mon 9:00 AM", UsageText.Reset(UsageWindowKind.Weekly, utcMidnight, utcMidnight.AddDays(-2), En, new CultureInfo("en-US"), Seoul));
        Assert.Equal("주간 한도 도달 · 월 오전 9:00에 풀려요",
            UsageText.Notice(new UsageNotice(UsageWindowKind.Weekly, new UsageEvent.Crossed(80, 100), utcMidnight), utcMidnight.AddDays(-2), Ko, new CultureInfo("ko-KR"), Seoul));
    }

    [Fact]
    public void ResetReadsLikeTheMac()
    {
        Assert.Equal("1h 20m", UsageText.Reset(UsageWindowKind.Session, Now.AddMinutes(80), Now, En, new CultureInfo("en-US")).Replace("in ", ""));
        Assert.Equal(En.F("usage.resetsIn", "1h 20m"), UsageText.Reset(UsageWindowKind.Session, Now.AddMinutes(80), Now, En, new CultureInfo("en-US")));
        Assert.Equal(UsageText.Day(Now.AddDays(2), new CultureInfo("en-US"), Seoul), UsageText.Reset(UsageWindowKind.Weekly, Now.AddDays(2), Now, En, new CultureInfo("en-US"), Seoul));
    }

    [Fact]
    public void NoticeTextMatchesMac()
    {
        var ko = new CultureInfo("ko-KR");
        string N(UsageWindowKind kind, UsageEvent e, DateTimeOffset? at) => UsageText.Notice(new UsageNotice(kind, e, at), Now, Ko, ko, Seoul);
        Assert.Equal("세션 사용량 80% · 1시간 20분 뒤 초기화", N(UsageWindowKind.Session, new UsageEvent.Crossed(80, 80), Now.AddMinutes(80)));
        Assert.Equal("주간 사용량 85% · " + UsageText.Day(Now.AddDays(2), ko, Seoul) + " 초기화", N(UsageWindowKind.Weekly, new UsageEvent.Crossed(80, 85), Now.AddDays(2)));
        Assert.Equal("세션 한도 도달 · 1시간 20분 뒤 풀려요", N(UsageWindowKind.Session, new UsageEvent.Crossed(100, 100), Now.AddMinutes(80)));
        Assert.Equal("주간 한도 도달 · ?에 풀려요", N(UsageWindowKind.Weekly, new UsageEvent.Crossed(80, 100), null));
        Assert.Equal("세션 한도가 풀렸어요", N(UsageWindowKind.Session, UsageEvent.LimitBack.Instance, null));
        Assert.Equal("주간 한도가 풀렸어요", N(UsageWindowKind.Weekly, UsageEvent.LimitBack.Instance, null));
    }

    [Fact]
    public void AppLabelPicksTerminal()
    {
        Assert.Equal("WSL · Ubuntu-22.04", AppLabel.For(new Origin { WslDistro = "Ubuntu-22.04", WtSession = "x" }));
        Assert.Equal("Windows Terminal", AppLabel.For(new Origin { WtSession = "x" }));
        Assert.Equal("VS Code", AppLabel.For(new Origin { TermProgram = "vscode" }));
        Assert.Equal("Claude Code", AppLabel.For(new Origin()));
        // Before Codex's transcript says where it runs, the tool is all there is.
        Assert.Equal("Codex", AppLabel.For(new Origin(), Agent.Codex));
    }

    /// <summary>Like the Mac's KnownApp.label: the VS Code extension and the Claude desktop app are known by their entrypoint.</summary>
    [Fact]
    public void AppLabelKnowsAppsByEntrypoint()
    {
        Assert.Equal("VS Code", AppLabel.For(new Origin { Entrypoint = "claude-vscode" }));
        Assert.Equal("VS Code", AppLabel.For(new Origin { TermProgram = "vscode", WtSession = "x" }));
        Assert.Equal("Desktop", AppLabel.For(new Origin { Entrypoint = "claude-desktop" }));
        Assert.Equal("Desktop", AppLabel.For(new Origin { Entrypoint = "claude-desktop-3p", WtSession = "x" }));
    }
}
