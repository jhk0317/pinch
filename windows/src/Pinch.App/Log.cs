using System.Diagnostics;
using System.IO;

namespace Pinch.App;

/// <summary>A small debug log: <c>&lt;root&gt;\pinch.log</c> (cut back to the last 256 KB at start) and the debugger output.</summary>
public static class Log
{
    static string? file;
    static readonly object Gate = new();

    public static void Open(string root)
    {
        try
        {
            Directory.CreateDirectory(root);
            file = Path.Combine(root, "pinch.log");
            if (File.Exists(file) && new FileInfo(file).Length > 256 * 1024)
            {
                var text = File.ReadAllText(file);
                File.WriteAllText(file, text[^(128 * 1024)..]);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            file = null;
        }
    }

    /// <summary>Stops writing the file (uninstall, before the data folder goes); lines still reach the debugger.</summary>
    public static void Close()
    {
        lock (Gate) file = null;
    }

    public static void Write(string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}";
        Debug.WriteLine(line);
        if (file is null) return;
        lock (Gate)
        {
            try { File.AppendAllText(file, line + Environment.NewLine); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
