using System.Text;
using System.Text.Json;

namespace Pinch.Core;

/// <summary>state.json as written: the Mac app's format.</summary>
public sealed record SnapshotFile(SessionStore Store, AttentionState Attention, DateTimeOffset? LastEventAt, UsageMonitor? Usage);

/// <summary>What survives an app restart: known sessions, unacknowledged lines, usage alerts already given.</summary>
public sealed class Snapshot(SessionStore store, AttentionCenter attention, DateTimeOffset? lastEventAt = null, UsageMonitor? usage = null)
{
    public SessionStore Store { get; } = store;
    public AttentionCenter Attention { get; } = attention;
    /// <summary>When the last hook event of any kind arrived: proof that the hooks work.</summary>
    public DateTimeOffset? LastEventAt { get; set; } = lastEventAt;
    /// <summary>Which usage thresholds already alerted. Absent in files from before 0.3.0.</summary>
    public UsageMonitor Usage { get; } = usage ?? new UsageMonitor();

    /// <summary>null for a missing or unreadable file; the app then starts fresh.</summary>
    public static Snapshot? Load(string path)
    {
        try
        {
            var file = JsonSerializer.Deserialize(File.ReadAllBytes(path), PinchJsonContext.Default.SnapshotFile);
            return file is null ? null : new Snapshot(file.Store, new AttentionCenter(file.Attention), file.LastEventAt, file.Usage);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public void Save(string path)
    {
        var json = JsonSerializer.Serialize(new SnapshotFile(Store, Attention.State, LastEventAt, Usage), PinchJsonContext.Default.SnapshotFile);
        AtomicFile.Write(path, Encoding.UTF8.GetBytes(json));
    }
}
