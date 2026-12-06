using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pinch.Core;

/// <summary>A skin problem: <c>missingFrame:&lt;name&gt;</c>, <c>badFrame:&lt;name&gt;</c>, <c>badColour:&lt;key&gt;</c> or <c>badSize</c> (Swift <c>SkinError</c>).</summary>
public sealed class SkinException(string code) : Exception("Skin: " + code)
{
    public string Code { get; } = code;
}

/// <summary>
/// A character skin: pixel frames as strings, one character per pixel, <c>.</c> transparent. All character
/// art lives in <c>Resources/Skins/&lt;name&gt;/skin.json</c>, so the character can be replaced by swapping one
/// folder (Mac spec §5.8). Port of Skin.swift.
/// </summary>
public sealed class Skin
{
    public static readonly IReadOnlyList<string> RequiredFrames = ["idle", "typeA", "typeB", "sleep"];

    public IReadOnlyList<int> Size { get; }
    public IReadOnlyDictionary<string, string> Palette { get; }
    /// <summary>Body frames (<see cref="Size"/>): the taskbar draws these.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Frames { get; }
    /// <summary>The on-screen Clawd's frames, with room around the body for "?", Zzz, hats and raised arms.</summary>
    public SkinStage? Stage { get; }

    public sealed record SkinStage(IReadOnlyList<int> Size, IReadOnlyList<int> Body, IReadOnlyDictionary<string, IReadOnlyList<string>> Frames);

    Skin(IReadOnlyList<int> size, IReadOnlyDictionary<string, string> palette,
         IReadOnlyDictionary<string, IReadOnlyList<string>> frames, SkinStage? stage)
    {
        Size = size;
        Palette = palette;
        Frames = frames;
        Stage = stage;
    }

    public int Width => Size.Count > 0 ? Size[0] : 0;
    public int Height => Size.Count > 1 ? Size[1] : 0;
    public int StageWidth => Stage is { } s ? (s.Size.Count > 0 ? s.Size[0] : 0) : Width;
    public int StageHeight => Stage is { } s ? (s.Size.Count > 1 ? s.Size[1] : 0) : Height;
    public (int X, int Y) BodyOrigin => Stage is { Body.Count: 2 } s ? (s.Body[0], s.Body[1]) : (0, 0);

    public bool HasStageFrame(string name) => Stage?.Frames.ContainsKey(name) == true;

    /// <summary>
    /// An on-screen frame: the stage frame, else the body frame of that name (else <c>idle</c>) placed at the
    /// body origin. A skin without stage frames therefore still works on screen.
    /// </summary>
    public IReadOnlyList<string> StageRows(string name)
    {
        if (Stage?.Frames.TryGetValue(name, out var rows) == true) return rows;
        var body = Frames.GetValueOrDefault(name) ?? Frames.GetValueOrDefault("idle") ?? [];
        var (ox, oy) = BodyOrigin;
        var grid = Enumerable.Range(0, StageHeight).Select(_ => Enumerable.Repeat('.', StageWidth).ToArray()).ToArray();
        for (var y = 0; y < body.Count; y++)
        {
            var row = body[y];
            for (var x = 0; x < row.Length; x++)
            {
                if (row[x] == '.') continue;
                int gx = x + ox, gy = y + oy;
                if (gy < StageHeight && gx < StageWidth) grid[gy][gx] = row[x];
            }
        }
        return grid.Select(r => new string(r)).ToList();
    }

    public static Skin Load(string path)
    {
        var skin = Parse(File.ReadAllText(path));
        skin.Validate();
        return skin;
    }

    /// <summary>Decodes without validating (Swift's <c>JSONDecoder().decode(Skin.self, …)</c>).</summary>
    public static Skin Parse(string json)
    {
        var root = JsonNode.Parse(json)?.AsObject() ?? throw new JsonException("skin: not an object");
        static IReadOnlyList<int> Ints(JsonNode? n) => n?.AsArray().Select(v => v!.GetValue<int>()).ToList() ?? throw new JsonException("skin: missing size");
        static IReadOnlyDictionary<string, IReadOnlyList<string>> FrameMap(JsonNode? n) =>
            (n ?? throw new JsonException("skin: missing frames")).AsObject().ToDictionary(
                p => p.Key, p => (IReadOnlyList<string>)p.Value!.AsArray().Select(r => r!.GetValue<string>()).ToList(), StringComparer.Ordinal);
        var palette = (root["palette"] ?? throw new JsonException("skin: missing palette")).AsObject()
            .ToDictionary(p => p.Key, p => p.Value!.GetValue<string>(), StringComparer.Ordinal);
        SkinStage? stage = root["stage"] is JsonObject s ? new SkinStage(Ints(s["size"]), Ints(s["body"]), FrameMap(s["frames"])) : null;
        return new Skin(Ints(root["size"]), palette, FrameMap(root["frames"]), stage);
    }

    public void Validate()
    {
        if (Size.Count != 2 || Width <= 0 || Height <= 0) throw new SkinException("badSize");
        foreach (var key in Palette.Keys.Order(StringComparer.Ordinal))
            if (Rgb(Palette[key]) is null || key.Length != 1) throw new SkinException("badColour:" + key);
        bool Valid(IReadOnlyList<string> rows, int w, int h) =>
            rows.Count == h && rows.All(r => r.Length == w && r.All(c => c == '.' || Palette.ContainsKey(c.ToString())));
        foreach (var name in RequiredFrames)
        {
            if (!Frames.TryGetValue(name, out var rows)) throw new SkinException("missingFrame:" + name);
            if (!Valid(rows, Width, Height)) throw new SkinException("badFrame:" + name);
        }
        if (Stage is not { } stage) return;
        var (ox, oy) = BodyOrigin;
        if (stage.Size.Count != 2 || StageWidth <= 0 || StageHeight <= 0 || stage.Body.Count != 2
            || ox < 0 || oy < 0 || ox + Width > StageWidth || oy + Height > StageHeight)
            throw new SkinException("badSize");
        foreach (var name in stage.Frames.Keys.Order(StringComparer.Ordinal))
            if (!Valid(stage.Frames[name], StageWidth, StageHeight)) throw new SkinException("badFrame:stage." + name);
    }

    /// <summary>Row-major RGBA bytes (<c>Width * Height * 4</c>) for one body frame.</summary>
    public byte[] Rgba(string frame) =>
        Frames.TryGetValue(frame, out var rows) ? Rgba(rows, frame) : throw new SkinException("missingFrame:" + frame);

    /// <summary>Row-major RGBA bytes (<c>StageWidth * StageHeight * 4</c>) for one on-screen frame.</summary>
    public byte[] StageRgba(string frame) => Rgba(StageRows(frame), "stage." + frame);

    byte[] Rgba(IReadOnlyList<string> rows, string name)
    {
        var bytes = new List<byte>(rows.Count * (rows.Count > 0 ? rows[0].Length : 0) * 4);
        foreach (var row in rows)
        {
            foreach (var c in row)
            {
                if (c == '.') { bytes.AddRange([0, 0, 0, 0]); continue; }
                if (Palette.GetValueOrDefault(c.ToString()) is not { } hex || Rgb(hex) is not { } rgb) throw new SkinException("badFrame:" + name);
                bytes.AddRange([rgb.R, rgb.G, rgb.B, 0xFF]);
            }
        }
        return [.. bytes];
    }

    static (byte R, byte G, byte B)? Rgb(string hex)
    {
        if (hex.Length != 7 || hex[0] != '#') return null;
        if (!uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var v)) return null;
        return ((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }
}
