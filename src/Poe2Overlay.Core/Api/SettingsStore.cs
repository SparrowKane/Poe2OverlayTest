using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Poe2Overlay.Core.Api;

/// <summary>
/// Loads and saves a settings class as a JSON object (property name -> value). Nested properties marked with
/// <see cref="SubmenuAttribute"/> (on the property or its type) are persisted recursively as nested JSON objects.
/// Loading fills a fresh instance property by property, so defaults and ranges declared in code survive, a missing
/// property keeps its default, and a bad value only affects that one property.
/// </summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Plain settings of ported plugins may be System.Numerics types (Vector2/Vector4 are structs with public fields,
        // which would otherwise be written as {} and lose their value).
        IncludeFields = true,
    };

    public static IEnumerable<PropertyInfo> Properties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() is null);

    public static SubmenuAttribute? GetSubmenuAttribute(PropertyInfo property) =>
        property.GetCustomAttribute<SubmenuAttribute>() ?? property.PropertyType.GetCustomAttribute<SubmenuAttribute>();

    // Save runs from the UI thread (menu closed) and the tick thread (autosave), so file access is serialised.
    private static readonly object FileGate = new();
    private static readonly Dictionary<string, string> Written = new(); // path -> JSON last written
    private static readonly HashSet<string> FailedSaves = new();       // report a failing path once, not on every autosave

    /// <summary>
    /// Loads the file, or its .bak copy (the previous save) when the file is damaged. A damaged file is kept as
    /// .corrupt so that saving afterwards cannot destroy it.
    /// </summary>
    public static T Load<T>(string path, Action<string>? log = null) where T : new()
    {
        lock (FileGate)
        {
            if (!File.Exists(path)) return new T();
            if (TryRead(path, path, out T settings, log)) return settings;

            try { File.Copy(path, path + ".corrupt", overwrite: true); } catch { /* best effort */ }

            var backup = path + ".bak";
            if (File.Exists(backup) && TryRead(backup, path, out settings, log))
            {
                try { File.Copy(backup, path, overwrite: true); } catch { /* the next save rewrites it */ }
                log?.Invoke($"[settings] restored {Path.GetFileName(path)} from its backup.");
                return settings;
            }

            log?.Invoke($"[settings] using defaults for {Path.GetFileName(path)}.");
            return new T();
        }
    }

    private static bool TryRead<T>(string file, string path, out T settings, Action<string>? log) where T : new()
    {
        settings = new T();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            ReadObject(settings!, doc.RootElement, Path.GetFileName(path), log);
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[settings] could not read {file} ({ex.Message}).");
            return false;
        }
    }

    /// <summary>
    /// Writes the settings if they differ from what was last written, so it is cheap to call often. The data goes to
    /// a temporary file, is flushed to disk and then swapped in, keeping the previous version as .bak.
    /// </summary>
    public static void Save(object settings, string path, Action<string>? log = null)
    {
        lock (FileGate)
        {
            try
            {
                var json = JsonSerializer.Serialize(WriteObject(settings), Options);
                if (Written.TryGetValue(path, out var last) && last == json && File.Exists(path)) return;

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temp = path + ".tmp";
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
                {
                    stream.Write(System.Text.Encoding.UTF8.GetBytes(json));
                    stream.Flush(flushToDisk: true);
                }
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                else File.Move(temp, path);

                Written[path] = json;
                FailedSaves.Remove(path);
            }
            catch (Exception ex)
            {
                if (FailedSaves.Add(path)) log?.Invoke($"[settings] could not save {path} ({ex.Message})");
            }
        }
    }

    private static void ReadObject(object target, JsonElement obj, string fileName, Action<string>? log)
    {
        var stored = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in obj.EnumerateObject()) stored[prop.Name] = prop.Value.Clone();

        foreach (var p in Properties(target.GetType()))
        {
            if (!stored.TryGetValue(p.Name, out var element)) continue;
            try
            {
                var current = p.GetValue(target);
                if (current is ISettingNode node)
                {
                    node.ReadJson(element);
                }
                else if (GetSubmenuAttribute(p) is not null && element.ValueKind == JsonValueKind.Object)
                {
                    if (current is null && p.CanWrite && p.PropertyType.GetConstructor(Type.EmptyTypes) is not null)
                    {
                        current = Activator.CreateInstance(p.PropertyType);
                        p.SetValue(target, current);
                    }
                    if (current is not null) ReadObject(current, element, fileName, log);
                }
                else if (p.CanWrite)
                {
                    p.SetValue(target, element.Deserialize(p.PropertyType, Options));
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"[settings] {fileName}: ignoring '{p.Name}' ({ex.Message})");
            }
        }
    }

    private static Dictionary<string, object?> WriteObject(object source)
    {
        var values = new Dictionary<string, object?>();
        foreach (var p in Properties(source.GetType()))
        {
            var value = p.GetValue(source);
            if (value is ISettingNode node)
            {
                if (node.Persist) values[p.Name] = node.ToJsonValue();
            }
            else if (value is not null && GetSubmenuAttribute(p) is not null)
            {
                values[p.Name] = WriteObject(value);
            }
            else if (p.CanWrite)
            {
                values[p.Name] = value;
            }
        }
        return values;
    }
}
