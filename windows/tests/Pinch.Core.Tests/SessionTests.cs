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

    /// <summary>No desktop build sends the "still waiting" notification the CLI does, so its request alerts after the grace.</summary>
    [Theory]
    [InlineData("claude-desktop")]
    [InlineData("claude-desktop-3p")]
    public void ADesktopPermissionRequestAlertsAfterTheGrace(string entrypoint)
    {
        var effects = new SessionStore().Apply(new HookEvent { Ts = 100, Event = "PermissionRequest", SessionId = "s", ToolName = "Bash", Origin = new Origin { Entrypoint = entrypoint } }, 5);
        Assert.Contains(new StoreEffect.Raise("s", AlertKind.Waiting, DateTimeOffset.FromUnixTimeSeconds(105)), effects);
    }

    static SessionStore OnePrompt()
    {
        var store = new SessionStore();
        store.Apply(new HookEvent { Ts = 1, Event = "UserPromptSubmit", SessionId = "s1", Cwd = "/a/api", Prompt = "fix login", Origin = new Origin() }, 5);
        return store;
    }

    /// <summary>Port of setAITitleReportsAChange (SessionStoreTests.swift).</summary>
    [Fact]
    public void SetAiTitleReportsAChange()
    {
        var store = OnePrompt();
        var first = store.SetAiTitle("Login bug", "s1");
        var same = store.SetAiTitle(" Login  bug ", "s1");   // same once flattened
        var blank = store.SetAiTitle("  ", "s1");
        var unknown = store.SetAiTitle("Login bug", "nobody");
        Assert.True(first && !same && !blank && !unknown);
        Assert.Equal("api · Login bug", store.DisplayName("s1"));
    }

    /// <summary>Claude Code titles the tab with its own title, so the tab is found by it as well as by the whole name.</summary>
    [Fact]
    public void TabNamesAreTheWholeNameAndTheAiTitle()
    {
        var store = OnePrompt();
        Assert.Equal(["api"], store.TabNames("s1"));
        store.SetAiTitle("Fix the login redirect after a session expires", "s1");
        Assert.Equal(["api · Fix the login redirect after a session expires", "Fix the login redirect after a session expires"], store.TabNames("s1"));
        store.SetTitle("Login", "s1");
        Assert.Equal(["Login", "Fix the login redirect after a session expires"], store.TabNames("s1"));
    }

    [Fact]
    public void TheAiTitleSurvivesSavingTheState()
    {
        var store = OnePrompt();
        store.SetAiTitle("Login bug", "s1");
        var loaded = System.Text.Json.JsonSerializer.Deserialize(store.ToJson(), PinchJsonContext.Default.SessionStore)!;
        Assert.Equal("Login bug", loaded.Sessions["s1"].AiTitle);
        Assert.Contains("\"aiTitle\":\"Login bug\"", store.ToJson());
    }
}
