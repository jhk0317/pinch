// Claude Code runs this for every hooked event (event JSON on stdin), Codex as `codex`, and, as `statusline [previous]`, Claude Code
// for its status line (Windows spec §6.1). It must never fail a session, so every path exits 0.
using System.Text;
using Pinch.Core;
using Pinch.Hook;

try
{
    var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (System.Collections.DictionaryEntry pair in Environment.GetEnvironmentVariables())
        if (pair.Key is string key && pair.Value is string value) environment[key] = value;
    using var stdin = Console.OpenStandardInput();
    using var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
    Helper.Run(args, stdin, stdout, environment, Environment.ProcessPath, DateTimeOffset.Now, TimeSpan.FromSeconds(10));
}
catch
{
    // Nothing a hook helper prints or throws may reach Claude Code as a failure.
}
return 0;
