using System.Globalization;
using System.Text;

namespace Pinch.Core;

/// <summary>Nobody is draining (app quit or removed with hooks installed): the event is dropped.</summary>
public sealed class SpoolFullException() : IOException("The event spool is full.");

/// <summary>
/// A folder of one-event-per-file JSON. Writers are hook processes; the single reader is the app. File
/// names sort in write order: <c>&lt;ts ns, 20&gt;-&lt;pid, 10&gt;-&lt;seq, 6&gt;.json</c>. A file is written
/// as <c>.tmp-&lt;name&gt;</c> and renamed, so the reader never sees half an event. Port of <c>EventSpool.swift</c>.
/// </summary>
public sealed class EventSpool(string directory, int capacity = 2000)
{
    public string Directory { get; } = directory;

    /// <summary>Most unread events kept; beyond this, writes are refused so the folder can't grow forever.</summary>
    public int Capacity { get; } = capacity;

    static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    static int sequence = Random.Shared.Next(0, 500_000);

    static bool IsEvent(string name) => !name.StartsWith('.') && name.EndsWith(".json", StringComparison.Ordinal);

    static IEnumerable<string> Names(string dir) => System.IO.Directory.EnumerateFiles(dir).Select(Path.GetFileName).OfType<string>();

    public void Write(HookEvent e)
    {
        int pending;
        try { pending = Names(Directory).Count(IsEvent); }
        catch (DirectoryNotFoundException) { pending = 0; }
        if (pending >= Capacity) throw new SpoolFullException();
        var name = FileName(e);
        var temporary = Path.Combine(Directory, ".tmp-" + name);
        File.WriteAllText(temporary, e.ToJson(), Utf8);
        try { File.Move(temporary, Path.Combine(Directory, name)); }
        catch
        {
            try { File.Delete(temporary); } catch (IOException) { }
            throw;
        }
    }

    /// <summary>Reads every complete event in order and deletes it. Undecodable files are deleted and skipped.</summary>
    public IReadOnlyList<HookEvent> Drain()
    {
        var events = new List<HookEvent>();
        foreach (var name in Names(Directory).Where(IsEvent).Order(StringComparer.Ordinal))
        {
            var path = Path.Combine(Directory, name);
            try
            {
                if (HookEvent.FromJson(File.ReadAllBytes(path)) is { } e) events.Add(e);
            }
            catch (IOException) { }
            finally
            {
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        return events;
    }

    public static string FileName(HookEvent e)
    {
        var nanos = (long)Math.Round(e.Ts * 1_000_000_000);
        var seq = (Interlocked.Increment(ref sequence) & int.MaxValue) % 1_000_000;
        return string.Create(CultureInfo.InvariantCulture, $"{nanos:D20}-{Environment.ProcessId:D10}-{seq:D6}.json");
    }
}
