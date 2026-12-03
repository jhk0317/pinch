namespace Pinch.Core.Tests;

public class SmokeTests
{
    [Fact]
    public void CoreAssemblyLoads() =>
        Assert.Equal("Pinch.Core", typeof(Pinch.Core.AppPaths).Assembly.GetName().Name);
}
