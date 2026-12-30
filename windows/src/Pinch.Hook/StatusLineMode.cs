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
        var fresh = UsageReading.Parse(input, now);
        UsageReading? reading;
        if (ReadSaved(paths.UsageFile, out var saved))
        {
            reading = saved?.Reading;
            if (fresh is not null && StatusLineUsage.Folding(fresh, StatusLineUsage.SessionId(input), saved, now) is { } folded)
            {
                reading = folded.Reading;
                try { AtomicFile.Write(paths.UsageFile, Encoding.UTF8.GetBytes(folded.ToJson())); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // still print the line
            }
        }
        else
        {
            // Another session's helper holds the file: show what Claude Code just sent, and leave the file
            // alone (writing would lose what the other sessions reported).
            reading = fresh;
        }
        var previous = previousArgument is not null && StatusLineInstaller.PreviousCommand(previousArgument) is { } command
            ? ShellRunner.Run(command, input, previousCap, environment)
            : null;
        // Alone, Pinch's line shows unless turned off; under someone else's, only when asked for.
        var wantsOurs = previous is null ? config.ShowInTerminal : config.AppendToPrevious;
        var ours = wantsOurs && reading is not null ? StatusLineText.Render(reading, config, now) : null;
        stdout.Write(StatusLineText.Compose(previous, ours, config.AppendToPrevious));
    }

    /// <summary>
    /// The saved usage (null when there is none yet); false when the file exists but can't be read even
    /// after a few short tries (Windows refuses to open a file another process is replacing).
    /// </summary>
    static bool ReadSaved(string path, out StatusLineUsage? saved)
    {
        saved = null;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return true;
                saved = StatusLineUsage.FromJson(File.ReadAllBytes(path));
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 3) return false;
                Thread.Sleep(15);
            }
        }
    }
}
