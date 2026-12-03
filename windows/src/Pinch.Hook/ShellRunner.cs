using System.Diagnostics;
using System.Text;

namespace Pinch.Hook;

/// <summary>
/// Runs the status line Pinch replaced, the way Claude Code would have: through Git Bash when it is
/// installed, else PowerShell (Windows spec §5.7); <c>/bin/sh</c> elsewhere. Same input on stdin. After
/// <c>cap</c> the whole process tree is killed (a script's background children included) and whatever it
/// printed so far is used.
/// </summary>
public static class ShellRunner
{
    public static string Run(string command, byte[] input, TimeSpan cap, IReadOnlyDictionary<string, string> environment)
    {
        var start = StartInfo(command, environment);
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.StandardOutputEncoding = new UTF8Encoding(false);

        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return ""; }

        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        var output = new StringBuilder();
        var reading = Task.Run(() =>
        {
            var buffer = new char[4096];
            int count;
            while ((count = process.StandardOutput.Read(buffer, 0, buffer.Length)) > 0)
                lock (output) output.Append(buffer, 0, count);
        });
        try
        {
            process.StandardInput.BaseStream.Write(input);
            process.StandardInput.Close();
        }
        catch (IOException) { }   // a command that exits before reading its input

        // Wait for the output to end (every holder of stdout gone), not just the shell: a background child
        // still printing keeps it open. Past the cap the whole tree goes.
        if (!reading.Wait(cap))
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            reading.Wait(TimeSpan.FromSeconds(1));
        }
        try { process.WaitForExit(1000); } catch (InvalidOperationException) { }
        lock (output) return output.ToString();
    }

    static ProcessStartInfo StartInfo(string command, IReadOnlyDictionary<string, string> environment)
    {
        if (!OperatingSystem.IsWindows()) return new ProcessStartInfo("/bin/sh") { ArgumentList = { "-c", command } };
        if (GitBash(environment) is { } bash) return new ProcessStartInfo(bash) { ArgumentList = { "-c", command } };
        return new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", command } };
    }

    /// <summary><c>CLAUDE_CODE_GIT_BASH_PATH</c> (what Claude Code itself honours), else Git for Windows' usual place.</summary>
    static string? GitBash(IReadOnlyDictionary<string, string> environment)
    {
        if (environment.TryGetValue("CLAUDE_CODE_GIT_BASH_PATH", out var configured) && File.Exists(configured)) return configured;
        foreach (var root in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramW6432") })
        {
            if (string.IsNullOrEmpty(root)) continue;
            var candidate = Path.Combine(root, "Git", "bin", "bash.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
