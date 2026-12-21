using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace Poe2Overlay.Core.Offsets;

public sealed class SignatureEntry
{
    [JsonPropertyName("pattern")] public string Pattern { get; set; } = "";
    [JsonPropertyName("operandOffset")] public int OperandOffset { get; set; }
    [JsonPropertyName("instructionLength")] public int InstructionLength { get; set; }
    [JsonPropertyName("notes")] public string? Notes { get; set; }
}

public sealed class OffsetFile
{
    [JsonPropertyName("gameVersion")] public string GameVersion { get; set; } = "unknown";
    // Size of the game's main module when these offsets were verified (number or hex string such as "0x2F4A000").
    // Only used to warn that the game has probably been patched; it never blocks anything.
    [JsonPropertyName("moduleSize")] public JsonElement? ModuleSize { get; set; }
    [JsonPropertyName("processName")] public string ProcessName { get; set; } = "PathOfExile";
    // Executable names (without .exe) to try, in order. Falls back to processName when absent.
    [JsonPropertyName("processNames")] public List<string>? ProcessNames { get; set; }
    [JsonPropertyName("signatures")] public Dictionary<string, SignatureEntry> Signatures { get; set; } = new();
    // Values may be JSON numbers or hex strings such as "0x34".
    [JsonPropertyName("structs")] public Dictionary<string, Dictionary<string, JsonElement>> Structs { get; set; } = new();
}

/// <summary>
/// Every game-specific number lives in offsets.json, never in code. After a game patch you
/// update the JSON, not the source.
/// </summary>
public sealed class OffsetStore
{
    private volatile OffsetFile _file;
    private OffsetStore(OffsetFile file) => _file = file;

    public string ProcessName => _file.ProcessName;
    public IReadOnlyList<string> ProcessNames =>
        _file.ProcessNames is { Count: > 0 } list ? list : new List<string> { _file.ProcessName };
    public string GameVersion => _file.GameVersion;

    /// <summary>The module size the offsets were verified against, or null when it is missing or not a number yet.</summary>
    public long? ExpectedModuleSize
    {
        get
        {
            if (_file.ModuleSize is not { } el) return null;
            try
            {
                if (el.ValueKind == JsonValueKind.Number) return el.GetInt64();
                if (el.ValueKind == JsonValueKind.String)
                {
                    var s = el.GetString()!.Trim();
                    return s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToInt64(s[2..], 16) : long.Parse(s);
                }
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or InvalidOperationException) { }
            return null; // for example the placeholder "UNSET"
        }
    }

    public static OffsetStore Load(string path)
    {
        var json = File.ReadAllText(path);
        var file = JsonSerializer.Deserialize<OffsetFile>(json, new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip })
                   ?? throw new InvalidDataException("offsets.json is empty or invalid.");
        return new OffsetStore(file);
    }

    /// <summary>Reloads <paramref name="path"/> atomically into this store without restarting the Host.</summary>
    public void Reload(string path)
    {
        var json = File.ReadAllText(path);
        var file = JsonSerializer.Deserialize<OffsetFile>(json, new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip })
                   ?? throw new InvalidDataException("offsets.json is empty or invalid.");
        _file = file;
    }

    /// <summary>
    /// Records which game build the offsets were verified against by editing the "gameVersion" and "moduleSize" values in place.
    /// The rest of the file (layout, notes, comments) is left exactly as it was, which re-serialising would not do.
    /// </summary>
    public static void Stamp(string path, string gameVersion, long moduleSize)
    {
        var text = File.ReadAllText(path);
        var versionJson = JsonSerializer.Serialize(gameVersion);
        var sizeJson = $"\"0x{moduleSize:X}\"";
        text = ReplaceValue(text, "gameVersion", versionJson);
        text = ReplaceValue(text, "moduleSize", sizeJson);
        File.WriteAllText(path, text);
    }

    private static string ReplaceValue(string text, string key, string valueJson)
    {
        var regex = new Regex("(\"" + key + "\"\\s*:\\s*)(\"(?:[^\"\\\\]|\\\\.)*\"|-?\\d+)");
        if (!regex.IsMatch(text)) throw new InvalidDataException($"No \"{key}\" entry to update in offsets.json.");
        return regex.Replace(text, m => m.Groups[1].Value + valueJson, 1);
    }

    public SignatureEntry? Signature(string name) => _file.Signatures.GetValueOrDefault(name);

    /// <summary>Returns a value such as Value("Life", "Max"). Accepts numbers or "0x.." hex strings.</summary>
    public long Value(string structName, string field)
    {
        if (_file.Structs.TryGetValue(structName, out var fields) && fields.TryGetValue(field, out var el))
        {
            if (el.ValueKind == JsonValueKind.Number) return el.GetInt64();
            if (el.ValueKind == JsonValueKind.String)
            {
                var s = el.GetString()!.Trim();
                return s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    ? Convert.ToInt64(s[2..], 16)
                    : long.Parse(s);
            }
        }
        throw new KeyNotFoundException($"Value '{structName}.{field}' is not defined in offsets.json.");
    }

    public int Offset(string structName, string field) => (int)Value(structName, field);

    /// <summary>Like <see cref="Offset"/>, but returns null when the field is not in offsets.json (for optional features).</summary>
    public int? TryOffset(string structName, string field)
    {
        try { return Offset(structName, field); }
        catch (KeyNotFoundException) { return null; }
    }
}
