using System.Text;
using Pinch.Core;

namespace Pinch.Hook;

/// <summary>
/// Pinch as Claude Code's status line (Mac spec §5.11): folds the usage Claude Code passes in into the saved
/// reading, runs the status line it replaced (carried in the argument) on the same input, and prints that
/// output and/or Pinch's usage line. Port of <c>runStatusLine</c> in the Mac helper.
/// </summary>
static class StatusLineMode
{
    public static void Run(AppPaths paths, byte[] input, string? previousArgument, TextWriter stdout,
        IReadOnlyDictionary<string, string> environment, DateTimeOffset now, TimeSpan previousCap)
    {
        var config = StatusLineConfig.Load(paths.StatusLineConfig) ?? new StatusLineConfig();
        var saved = File.Exists(paths.UsageFile) ? UsageReading.FromJson(File.ReadAllBytes(paths.UsageFile)) : null;
        var reading = saved;
        if (UsageReading.Parse(input, now) is { } fresh && fresh.MergedInto(saved, now) is { } merged)
        {
            reading = merged;
            try { AtomicFile.Write(paths.UsageFile, Encoding.UTF8.GetBytes(merged.ToJson())); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // still print the line
        }
        var previous = previousArgument is not null && StatusLineInstaller.PreviousCommand(previousArgument) is { } command
            ? ShellRunner.Run(command, input, previousCap, environment)
            : null;
        // Alone, Pinch's line shows unless turned off; under someone else's, only when asked for.
        var wantsOurs = previous is null ? config.ShowInTerminal : config.AppendToPrevious;
        var ours = wantsOurs && reading is not null ? StatusLineText.Render(reading, config, now) : null;
        stdout.Write(StatusLineText.Compose(previous, ours, config.AppendToPrevious));
    }
}
