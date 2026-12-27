using System.Diagnostics;
using System.IO;
using System.Text;
using Pinch.Core;

namespace Pinch.App;

public enum HelperSelfTestState { Idle, Running, Passed, Failed }

/// <summary>
/// Runs the installed helper the way Claude Code (or Codex) would, with an event the app recognises but the session store ignores
/// (non-interactive entry point). Passes when that event comes back through the spool within 4 s (Mac
/// <c>HealthMonitor.runSelfTest</c>, inventory §8).
/// </summary>
public sealed class HelperSelfTest
{
    public const string SessionId = "__selftest__";
    public const string Payload = """{"session_id":"__selftest__","hook_event_name":"SessionStart","source":"selftest"}""";
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(4);

    DateTimeOffset startedAt;

    public HelperSelfTestState State { get; private set; } = HelperSelfTestState.Idle;

    /// <summary>The line Settings and the first run show, or null before a run.</summary>
    public static string? Text(HelperSelfTestState state, Strings s) => state switch
    {
        HelperSelfTestState.Running => "⏳ " + s.T("onboarding.selfTest.running"),
        HelperSelfTestState.Passed => "✓ " + s.T("onboarding.selfTest.passed"),
        HelperSelfTestState.Failed => "⚠ " + s.T("onboarding.selfTest.failed"),
        _ => null,
    };

    /// <summary>Starts the helper in <paramref name="paths"/>. Fails at once when it can't start.</summary>
    public void Run(AppPaths paths, Agent agent = Agent.Claude)
    {
        startedAt = DateTimeOffset.Now;
        State = Start(paths.HelperExecutable, agent) ? HelperSelfTestState.Running : HelperSelfTestState.Failed;
        Log.Write($"helper self-test ({agent}): {State}");
    }

    /// <summary>Drained events: the self-test's own passes it.</summary>
    public void Record(IEnumerable<HookEvent> events)
    {
        if (State == HelperSelfTestState.Running && events.Any(e => e.SessionId == SessionId))
        {
            State = HelperSelfTestState.Passed;
            Log.Write("helper self-test: passed");
        }
    }

    /// <summary>Fails a run that saw nothing in time (called on the tick). True when the state changed.</summary>
    public bool Expire(DateTimeOffset now)
    {
        if (State != HelperSelfTestState.Running || now - startedAt < Limit) return false;
        State = HelperSelfTestState.Failed;
        Log.Write("helper self-test: failed (no event within 4 s)");
        return true;
    }

    static bool Start(string helper, Agent agent)
    {
        if (!File.Exists(helper)) return false;
        try
        {
            var info = new ProcessStartInfo(helper)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = false, RedirectStandardError = false,
            };
            if (agent == Agent.Codex) info.ArgumentList.Add("codex");
            info.Environment["CLAUDE_CODE_ENTRYPOINT"] = "sdk-selftest";
            using var process = Process.Start(info);
            if (process is null) return false;
            using (var stdin = new StreamWriter(process.StandardInput.BaseStream, new UTF8Encoding(false)))
                stdin.Write(Payload);
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            Log.Write("helper self-test: could not start the helper: " + e.Message);
            return false;
        }
    }
}
