using System.Text.Json;
using MusicApp.Core.Playback;

namespace MusicApp.Linux.Platform;

/// <summary>An audio output as <c>pactl -f json list sinks</c> describes it (PulseAudio, or PipeWire's pipewire-pulse).</summary>
public sealed record PulseSink(string Name, string? Description, string? ActivePort, string? ActivePortType, IReadOnlyDictionary<string, string> Properties);

public enum AudioDeviceChangeKind { DefaultChanged, Removed }

/// <summary>Something <see cref="IAudioDeviceMonitor"/> reports: the output in use changed, or it went away.</summary>
public readonly record struct AudioDeviceChange(AudioDeviceChangeKind Change, AudioOutputKind Kind);

/// <summary>The outputs at one moment and which one sounds now.</summary>
public sealed record AudioSnapshot(string? DefaultSink, IReadOnlyList<PulseSink> Sinks)
{
    public static AudioSnapshot Empty { get; } = new(null, []);

    public PulseSink? Default => DefaultSink is null ? null : Sinks.FirstOrDefault(s => s.Name == DefaultSink);

    public AudioOutputKind CurrentKind => Default is { } sink ? PulseAudioDevices.KindOf(sink) : AudioOutputKind.Unknown;

    /// <summary>
    /// What happened to the output in use between two snapshots: it disappeared (unplugged, Bluetooth off) and/or
    /// the default became another sink or the same sink moved to another kind of port (a laptop's jack).
    /// Outputs that are not in use coming and going change nothing.
    /// </summary>
    public static IReadOnlyList<AudioDeviceChange> Changes(AudioSnapshot before, AudioSnapshot after)
    {
        var changes = new List<AudioDeviceChange>(2);
        var old = before.Default;
        if (old is not null && after.Sinks.All(s => s.Name != old.Name))
            changes.Add(new AudioDeviceChange(AudioDeviceChangeKind.Removed, PulseAudioDevices.KindOf(old)));
        var oldKind = before.CurrentKind;
        var newKind = after.CurrentKind;
        if (before.DefaultSink != after.DefaultSink || oldKind != newKind)
            changes.Add(new AudioDeviceChange(AudioDeviceChangeKind.DefaultChanged, newKind));
        return changes;
    }
}

/// <summary>Reads <c>pactl</c>'s JSON and works out what kind of output a sink is.</summary>
public static class PulseAudioDevices
{
    /// <summary>The sinks in <c>pactl -f json list sinks</c>; null when the text is not that (pactl failed), which says nothing about the outputs.</summary>
    public static IReadOnlyList<PulseSink>? ParseSinks(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var sinks = new List<PulseSink>();
            foreach (var s in doc.RootElement.EnumerateArray())
            {
                if (Str(s, "name") is not { } name) continue;
                var props = new Dictionary<string, string>(StringComparer.Ordinal);
                if (s.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in p.EnumerateObject())
                        if (prop.Value.ValueKind == JsonValueKind.String) props[prop.Name] = prop.Value.GetString()!;
                }
                var active = Str(s, "active_port");
                string? activeType = null;
                if (active is not null && s.TryGetProperty("ports", out var ports) && ports.ValueKind == JsonValueKind.Array)
                {
                    foreach (var port in ports.EnumerateArray())
                        if (Str(port, "name") == active) activeType = Str(port, "type");
                }
                sinks.Add(new PulseSink(name, Str(s, "description"), active, activeType, props));
            }
            return sinks;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The default sink in <c>pactl -f json info</c> (null: none); false when the text is not that.</summary>
    public static bool TryParseDefaultSink(string json, out string? defaultSink)
    {
        defaultSink = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            defaultSink = Str(doc.RootElement, "default_sink_name");
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>The default sink in <c>pactl -f json info</c>, or null.</summary>
    public static string? ParseDefaultSink(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? Str(doc.RootElement, "default_sink_name") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Bluetooth by its bus; otherwise the active port (its type, then its name), then the device's form factor.</summary>
    public static AudioOutputKind KindOf(PulseSink sink)
    {
        var props = sink.Properties;
        if (props.GetValueOrDefault("device.bus") == "bluetooth" || props.GetValueOrDefault("device.api") == "bluez5"
            || sink.Name.StartsWith("bluez_", StringComparison.Ordinal))
            return AudioOutputKind.Bluetooth;
        return FromPortType(sink.ActivePortType) ?? FromPortName(sink.ActivePort) ?? FromFormFactor(props.GetValueOrDefault("device.form_factor"));
    }

    private static AudioOutputKind? FromPortType(string? type) => type?.ToLowerInvariant() switch
    {
        null or "" or "unknown" => null,
        "headphones" or "headset" or "handsfree" or "handset" or "earpiece" => AudioOutputKind.Headphones,
        "speaker" => AudioOutputKind.Speakers,
        _ => AudioOutputKind.Other, // HDMI, DisplayPort, SPDIF, Line, USB...
    };

    private static AudioOutputKind? FromPortName(string? port)
    {
        if (string.IsNullOrEmpty(port)) return null;
        var p = port.ToLowerInvariant();
        if (p.Contains("headphone") || p.Contains("headset")) return AudioOutputKind.Headphones;
        if (p.Contains("speaker")) return AudioOutputKind.Speakers;
        if (p.Contains("hdmi") || p.Contains("iec958") || p.Contains("spdif") || p.Contains("lineout") || p.Contains("line-out")) return AudioOutputKind.Other;
        return null;
    }

    private static AudioOutputKind FromFormFactor(string? formFactor) => formFactor switch
    {
        "headphone" or "headset" or "hands-free" or "handset" => AudioOutputKind.Headphones,
        "speaker" or "internal" => AudioOutputKind.Speakers,
        null or "" => AudioOutputKind.Unknown,
        _ => AudioOutputKind.Other,
    };

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
