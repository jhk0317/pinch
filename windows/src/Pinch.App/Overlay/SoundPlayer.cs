using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Pinch.Core;

namespace Pinch.App.Overlay;

/// <summary>
/// Plays one random rendered variant of a sound (Mac spec §5.6). Every variant of the chosen sound is decoded into
/// memory ahead of time, so an alert never waits on the disk. The output device runs only while something plays
/// (a stream left open would keep the PC from sleeping).
/// </summary>
public sealed class SoundPlayer : IDisposable
{
    static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    readonly string soundsDirectory;
    readonly Dictionary<string, float[]> cache = new(StringComparer.OrdinalIgnoreCase);
    readonly MixingSampleProvider mixer = new(Format) { ReadFully = false };
    readonly Random random = new();
    WaveOutEvent? output;
    string? preparedId;

    public SoundPlayer(string soundsDirectory)
    {
        this.soundsDirectory = soundsDirectory;
    }

    /// <summary>Decodes every variant of a sound (at start, and when the user picks another one).</summary>
    public void Prepare(string soundId)
    {
        if (soundId == preparedId) return;
        preparedId = soundId;
        foreach (var kind in new[] { AlertKind.Done, AlertKind.Waiting })
            foreach (var file in SoundFiles.Variants(soundsDirectory, soundId, kind))
                Load(file);
    }

    public void Play(AlertKind kind, string soundId, double volume)
    {
        var files = SoundFiles.Variants(soundsDirectory, soundId, kind);
        if (files.Count == 0) return;
        if (Load(files[random.Next(files.Count)]) is not { } samples) return;
        try
        {
            mixer.AddMixerInput(new VolumeSampleProvider(new Samples(samples)) { Volume = (float)Math.Clamp(volume, 0, 1) });
            if (output is null)
            {
                output = new WaveOutEvent { DesiredLatency = 80 };
                output.Init(mixer);
            }
            if (output.PlaybackState != PlaybackState.Playing) output.Play();
        }
        catch (Exception e) when (e is NAudio.MmException or InvalidOperationException)
        {
            // No audio device (a remote session, a server): the alert still shows.
            Log.Write("sound failed: " + e.Message);
            output?.Dispose();
            output = null;
        }
    }

    float[]? Load(string file)
    {
        if (cache.TryGetValue(file, out var samples)) return samples;
        try
        {
            using var reader = new WaveFileReader(file);
            var source = reader.ToSampleProvider();
            if (reader.WaveFormat.Channels == 1) source = new MonoToStereoSampleProvider(source);
            if (source.WaveFormat.SampleRate != Format.SampleRate) source = new WdlResamplingSampleProvider(source, Format.SampleRate);
            var all = new List<float>();
            var buffer = new float[Format.SampleRate];
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0) all.AddRange(buffer.AsSpan(0, read));
            samples = [.. all];
            cache[file] = samples;
            return samples;
        }
        catch (Exception e) when (e is System.IO.IOException or FormatException or InvalidOperationException or UnauthorizedAccessException)
        {
            Log.Write($"could not read {file}: {e.Message}");
            return null;
        }
    }

    public void Dispose() => output?.Dispose();

    /// <summary>A decoded sound played from memory.</summary>
    sealed class Samples(float[] data) : ISampleProvider
    {
        int position;
        public WaveFormat WaveFormat => Format;

        public int Read(float[] buffer, int offset, int count)
        {
            var n = Math.Min(count, data.Length - position);
            Array.Copy(data, position, buffer, offset, n);
            position += n;
            return n;
        }
    }
}
