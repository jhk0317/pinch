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
}
