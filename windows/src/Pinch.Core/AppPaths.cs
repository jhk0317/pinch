namespace Pinch.Core;

/// <summary>
/// The data folder shared by the app and the hook helper (spec §6.1): <c>events/</c>, <c>state.json</c>,
/// <c>usage.json</c>, <c>statusline.json</c>, <c>bin/notifier-hook.exe</c>. Mirrors the Mac <c>AppPaths</c>.
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string root) => Root = root;

    public string Root { get; }
}
