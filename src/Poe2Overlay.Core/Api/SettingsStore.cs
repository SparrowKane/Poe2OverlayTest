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
    };

    public static IEnumerable<PropertyInfo> Properties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() is null);

    public static SubmenuAttribute? GetSubmenuAttribute(PropertyInfo property) =>
        property.GetCustomAttribute<SubmenuAttribute>() ?? property.PropertyType.GetCustomAttribute<SubmenuAttribute>();

    public static T Load<T>(string path, Action<string>? log = null) where T : new()
    {
        var settings = new T();
        if (!File.Exists(path)) return settings;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return settings;
            ReadObject(settings, doc.RootElement, Path.GetFileName(path), log);
        }
        catch (Exception ex)
        {
            log?.Invoke($"[settings] could not read {path} ({ex.Message}); using defaults.");
        }
        return settings;
    }

    public static void Save(object settings, string path, Action<string>? log = null)
    {
        try
        {
            var values = WriteObject(settings);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(values, Options));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            log?.Invoke($"[settings] could not save {path} ({ex.Message})");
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
