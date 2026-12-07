using System.Globalization;
using Pinch.Core.Tests.Vectors;

namespace Pinch.Core.Tests;

public class UsageMenuRowsTests
{
    static string Resources => Path.GetFullPath(Path.Combine(VectorFile.Directory, "..", "..", "Resources"));
    static readonly CultureInfo KoCulture = new("ko-KR");
    static readonly Strings Ko = Strings.Load(Resources, KoCulture);
    static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 42, 0, TimeSpan.FromHours(9));

    static UsageReading Reading(UsageWindow? session, UsageWindow? weekly = null) => new(session, weekly, Now);

    [Fact]
    public void RowsFollowTheMac()
    {
        // 2 h into the 5 h window (3 h left): the marker sits at 40%, the help says so.
        var rows = UsageMenuRows.For(Reading(new UsageWindow(42, Now.AddHours(3))), Now, Ko, KoCulture);
        Assert.Equal(2, rows.Count);
        var row = rows[0];
        Assert.Equal(UsageWindowKind.Session, row.Kind);
        Assert.Equal(Ko.T("usage.session"), row.Label);
        Assert.Equal(0.42, row.Fill, 6);
        Assert.Equal(0.4, row.PaceMarker!.Value, 6);
        Assert.Equal(UsagePaceStatus.Over, row.Pace);
        Assert.Equal("42%", row.Percent);
        Assert.Equal("3시간 뒤", row.Reset);
        Assert.Equal("지금 페이스 40% · 2시간 지남", row.PaceHelp);

        var soon = UsageMenuRows.For(Reading(new UsageWindow(42, Now.AddMinutes(80))), Now, Ko, KoCulture)[0];
        Assert.Equal("1시간 20분 뒤", soon.Reset);
        Assert.Equal(UsagePaceStatus.Comfortable, soon.Pace);   // 42% against a 73% pace: 0.57
    }

    [Fact]
    public void ResetWindowShowsDash()
    {
        var row = UsageMenuRows.For(Reading(new UsageWindow(42, Now)), Now, Ko, KoCulture)[0];
        Assert.Equal("—", row.Percent);
        Assert.Equal("초기화됨", row.Reset);
        Assert.Equal(0, row.Fill);
        Assert.Null(row.PaceMarker);
        Assert.Null(row.Pace);
        Assert.Null(row.PaceHelp);
    }

    [Fact]
    public void MissingWindowIsBlank()
    {
        var row = UsageMenuRows.For(Reading(new UsageWindow(10, Now.AddHours(1))), Now, Ko, KoCulture)[1];
        Assert.Equal(UsageWindowKind.Weekly, row.Kind);
        Assert.Equal("—", row.Percent);
        Assert.Equal("", row.Reset);
        Assert.Equal(0, row.Fill);
        Assert.Null(row.PaceMarker);
    }

    [Fact]
    public void FillCapsAtOne()
    {
        var row = UsageMenuRows.For(Reading(new UsageWindow(130, Now.AddHours(1))), Now, Ko, KoCulture)[0];
        Assert.Equal(1.0, row.Fill);
        Assert.Equal("130%", row.Percent);
    }

    [Fact]
    public void AgoUnits()
    {
        Assert.Equal("방금", UsageText.Ago(Now.AddSeconds(-30), Now, Ko));
        Assert.Equal("3분 전", UsageText.Ago(Now.AddMinutes(-3), Now, Ko));
        Assert.Equal("2시간 전", UsageText.Ago(Now.AddHours(-2), Now, Ko));
        Assert.Equal("3일 전", UsageText.Ago(Now.AddDays(-3), Now, Ko));
        Assert.Equal("3분 전 기준", UsageMenuRows.Footer(new UsageReading(null, null, Now.AddMinutes(-3)), Now, Ko));
    }
}
