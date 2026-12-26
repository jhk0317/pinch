using Pinch.Core;
using Xunit;

namespace Pinch.Core.Tests;

/// <summary>Port of MenuRowTextTests.swift, with the Windows menu's geometry: the state ends at 370 px, 16 px gap, 40 px before the name.</summary>
public class MenuRowTextTests
{
    static double TenPerCharacter(string text) => new System.Globalization.StringInfo(text).LengthInTextElements * 10;

    const string Long = "claude-notification · openscience 프롬프트 및 하…";

    [Fact]
    public void MenuNameEndsBeforeTheStateColumn() =>
        // 370 − 16 − 40 − 100 = 214 px: 20 characters at 10 px each, the "…" included (a cut drops the trailing space).
        Assert.Equal("claude-notification…", MenuRowText.FittedName(Long, 370, 40, 100, TenPerCharacter));

    [Fact]
    public void AWiderStateLeavesLessRoomForTheName() =>
        Assert.Equal("claude-not…", MenuRowText.FittedName(Long, 370, 40, 200, TenPerCharacter));

    [Fact]
    public void ANameThatFitsIsKept() =>
        Assert.Equal("jinho · Fix it", MenuRowText.FittedName("jinho · Fix it", 370, 40, 100, TenPerCharacter));
}
