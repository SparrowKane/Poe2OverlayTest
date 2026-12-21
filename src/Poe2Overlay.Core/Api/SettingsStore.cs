using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Poe2Overlay.Core.Api;

/// <summary>
/// Loads and saves a settings class as a flat JSON object (property name -> value). Loading fills a fresh
/// instance property by property, so the defaults and the ranges declared in code survive, a missing property
/// keeps its default, and a bad value only affects that one property.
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

    public static T Load<T>(string path, Action<string>? log = null) where T : new()
    {
        var settings = new T();
        if (!File.Exists(path)) return settings;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return settings;

            var stored = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in doc.RootElement.EnumerateObject()) stored[prop.Name] = prop.Value.Clone();

            foreach (var p in Properties(typeof(T)))
            {
                if (!stored.TryGetValue(p.Name, out var element)) continue;
                try
                {
                    if (p.GetValue(settings) is ISettingNode node) node.ReadJson(element);
                    else if (p.CanWrite) p.SetValue(settings, element.Deserialize(p.PropertyType, Options));
                }
                catch (Exception ex)
                {
                    log?.Invoke($"[settings] {Path.GetFileName(path)}: ignoring '{p.Name}' ({ex.Message})");
                }
            }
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
            var values = new Dictionary<string, object?>();
            foreach (var p in Properties(settings.GetType()))
            {
                var value = p.GetValue(settings);
                if (value is ISettingNode node) { if (node.Persist) values[p.Name] = node.ToJsonValue(); }
                else if (p.CanWrite) values[p.Name] = value;
            }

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
}
