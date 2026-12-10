namespace Pinch.Core.Tests;

public class SessionTests
{
    static Session At(string cwd) => new() { Id = "s", Cwd = cwd, Origin = new Origin() };

    [Theory]
    [InlineData(@"C:\Users\홍 길동\Desktop\eeg-pipeline", "eeg-pipeline")]
    [InlineData(@"C:\Users\me\proj\", "proj")]
    [InlineData("/home/j/proj", "proj")]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\j\api", "api")]
    [InlineData("/", "/")]
    [InlineData("", "")]
    public void FolderNameWorksForWindowsWslAndMacPaths(string cwd, string name) => Assert.Equal(name, At(cwd).FolderName);

    /// <summary>The menu's names stay short whatever the bubble's length (1.0.2's long names made the Mac menu over 600 pt wide).</summary>
    [Fact]
    public void MenuNamesStayShort()
    {
        var store = new SessionStore();
        foreach (var (id, prompt) in new[] { ("a", "fix login"), ("b", "write docs for the whole public API") })
            store.Apply(new HookEvent { Ts = 1, Event = "UserPromptSubmit", SessionId = id, Cwd = "/x/" + id + "/api", Prompt = prompt, Origin = new Origin() }, 5);
        Assert.Equal(NameLength.Short.Characters(), SessionStore.MenuNameLength);
        Assert.Equal("api · write docs for the w…", store.DisplayName("b"));
        Assert.Equal("api · write docs for the whole publi…", store.DisplayName("b", 30));
    }
}
