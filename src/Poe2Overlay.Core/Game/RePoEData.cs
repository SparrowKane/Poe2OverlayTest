using System.Text.Json;

namespace Poe2Overlay.Core.Game;

public sealed record RePoEWorldArea(
    string Id,
    string Name,
    int Act,
    int AreaLevel,
    bool IsTown,
    bool HasWaypoint,
    IReadOnlyList<string> Tags);

public sealed record RePoEBaseItem(
    string Id,
    string Name,
    string ItemClass,
    int InventoryWidth,
    int InventoryHeight,
    int DropLevel,
    IReadOnlyList<string> Tags,
    string InheritsFrom = "",
    int StackSize = 0,
    int StackSizeCurrencyTab = 0,
    int ChargesMax = 0,
    int ChargesPerUse = 0,
    int DurationMs = 0,
    IReadOnlyList<string>? SkillsGranted = null,
    int LifePerUse = 0,
    int ManaPerUse = 0);

public sealed record RePoEBuff(
    string Id,
    string Name,
    string Description,
    string Category,
    bool Invisible,
    bool Removable,
    IReadOnlyList<string> Stats,
    string Visuals = "",
    int StackLimit = 0);

public sealed record RePoEMod(
    string Id,
    string Name,
    string Domain,
    string GenerationType,
    int RequiredLevel,
    IReadOnlyList<string> Stats);

public sealed record RePoEStat(
    string Id,
    bool IsLocal,
    bool IsVirtual,
    string Semantic = "");

/// <summary>
/// Offline-first loader for RePoE PoE2 JSON exports placed in <c>data/repoe/</c>
/// (see <c>scripts/update-repoe.ps1</c>). Never makes network requests at runtime.
/// </summary>
public static class RePoEData
{
    private static volatile IReadOnlyDictionary<string, RePoEWorldArea> _worldAreas =
        new Dictionary<string, RePoEWorldArea>(StringComparer.OrdinalIgnoreCase);

    private static volatile IReadOnlyDictionary<string, RePoEWorldArea> _worldAreasByName =
        new Dictionary<string, RePoEWorldArea>(StringComparer.OrdinalIgnoreCase);

    private static volatile IReadOnlyDictionary<string, RePoEBaseItem> _baseItems =
        new Dictionary<string, RePoEBaseItem>(StringComparer.OrdinalIgnoreCase);

    private static volatile IReadOnlyDictionary<string, RePoEBaseItem> _baseItemsByName =
        new Dictionary<string, RePoEBaseItem>(StringComparer.OrdinalIgnoreCase);

    private static volatile IReadOnlyDictionary<string, RePoEBuff> _buffs =
        new Dictionary<string, RePoEBuff>(StringComparer.OrdinalIgnoreCase);

    private static volatile IReadOnlyDictionary<string, RePoEMod> _mods =
        new Dictionary<string, RePoEMod>(StringComparer.OrdinalIgnoreCase);

    private static volatile IReadOnlyDictionary<string, RePoEStat> _stats =
        new Dictionary<string, RePoEStat>(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyDictionary<string, RePoEWorldArea> WorldAreas => _worldAreas;
    public static IReadOnlyDictionary<string, RePoEBaseItem> BaseItems => _baseItems;
    public static IReadOnlyDictionary<string, RePoEBuff> Buffs => _buffs;
    public static IReadOnlyDictionary<string, RePoEMod> Mods => _mods;
    public static IReadOnlyDictionary<string, RePoEStat> Stats => _stats;

    public static bool TryGetWorldArea(string id, out RePoEWorldArea area) =>
        _worldAreas.TryGetValue(id, out area!);

    public static bool TryGetBaseItem(string metadataId, out RePoEBaseItem item) =>
        _baseItems.TryGetValue(metadataId, out item!);

    /// <summary>
    /// Names of the skills a base item grants by itself (inherent skills, not mods). A skill gem that is not in
    /// the loaded data is returned as its metadata id. The granted level is not part of this data.
    /// </summary>
    public static IReadOnlyList<string> GrantedSkillNames(RePoEBaseItem item) =>
        item.SkillsGranted is not { Count: > 0 } ids
            ? Array.Empty<string>()
            : ids.Select(id => TryGetBaseItem(id, out var gem) && gem.Name.Length > 0 ? gem.Name : id).ToArray();

    public static bool TryGetBuff(string buffId, out RePoEBuff buff) =>
        _buffs.TryGetValue(buffId, out buff!);

    public static bool TryGetMod(string modId, out RePoEMod mod) =>
        _mods.TryGetValue(modId, out mod!);

    public static bool TryGetStat(string statId, out RePoEStat stat) =>
        _stats.TryGetValue(statId, out stat!);

    public static bool TryFindBaseItemByName(string name, out RePoEBaseItem item)
    {
        if (!string.IsNullOrEmpty(name))
            return _baseItemsByName.TryGetValue(name, out item!);
        item = null!;
        return false;
    }

    public static bool TryFindWorldAreaByName(string name, out RePoEWorldArea area)
    {
        if (!string.IsNullOrEmpty(name))
            return _worldAreasByName.TryGetValue(name, out area!);
        area = null!;
        return false;
    }

    /// <summary>
    /// Loads whichever RePoE JSON files exist under <paramref name="repoeDirectory"/>.
    /// Missing files are ignored quietly so the overlay always starts offline.
    /// </summary>
    public static void LoadFromDirectory(string repoeDirectory, Action<string>? log = null)
    {
        if (!Directory.Exists(repoeDirectory)) return;

        var areasPath = Path.Combine(repoeDirectory, "world_areas.json");
        if (File.Exists(areasPath)) LoadWorldAreas(areasPath, log);

        var itemsPath = Path.Combine(repoeDirectory, "base_items.json");
        if (File.Exists(itemsPath)) LoadBaseItems(itemsPath, log);

        var buffsPath = Path.Combine(repoeDirectory, "buffs.json");
        if (File.Exists(buffsPath)) LoadBuffs(buffsPath, log);

        var modsPath = Path.Combine(repoeDirectory, "mods.json");
        if (File.Exists(modsPath)) LoadMods(modsPath, log);

        var statsPath = Path.Combine(repoeDirectory, "stats.json");
        if (File.Exists(statsPath)) LoadStats(statsPath, log);
    }

    private static void LoadWorldAreas(string path, Action<string>? log)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            var dict = new Dictionary<string, RePoEWorldArea>(StringComparer.OrdinalIgnoreCase);
            var byName = new Dictionary<string, RePoEWorldArea>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var el = prop.Value;
                if (el.ValueKind != JsonValueKind.Object) continue;
                var id = GetString(el, "id");
                if (string.IsNullOrEmpty(id)) id = prop.Name;
                var area = new RePoEWorldArea(
                    Id: id,
                    Name: GetString(el, "name"),
                    Act: GetInt(el, "act"),
                    AreaLevel: GetInt(el, "area_level"),
                    IsTown: GetBool(el, "is_town"),
                    HasWaypoint: GetBool(el, "has_waypoint"),
                    Tags: GetStringArray(el, "tags"));
                dict[id] = area;
                if (!string.IsNullOrEmpty(area.Name))
                    byName.TryAdd(area.Name, area);
            }

            _worldAreas = dict;
            _worldAreasByName = byName;
            log?.Invoke($"[repoe] loaded {dict.Count} world areas from {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            log?.Invoke($"[repoe] could not read {path}: {ex.Message}");
        }
    }

    private static void LoadBaseItems(string path, Action<string>? log)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            var dict = new Dictionary<string, RePoEBaseItem>(StringComparer.OrdinalIgnoreCase);
            var byName = new Dictionary<string, RePoEBaseItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var el = prop.Value;
                if (el.ValueKind != JsonValueKind.Object) continue;
                var id = prop.Name;
                int stackSize = 0, stackTab = 0, chargesMax = 0, chargesPerUse = 0, durationMs = 0, life = 0, mana = 0;
                if (el.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
                {
                    stackSize = GetInt(props, "stack_size");
                    stackTab = GetInt(props, "stack_size_currency_tab");
                    chargesMax = GetInt(props, "charges_max");
                    chargesPerUse = GetInt(props, "charges_per_use");
                    durationMs = GetInt(props, "duration"); // flasks: tenths of a second, despite the name
                    life = GetInt(props, "life_per_use");
                    mana = GetInt(props, "mana_per_use");
                }
                var item = new RePoEBaseItem(
                    Id: id,
                    Name: GetString(el, "name"),
                    ItemClass: GetString(el, "item_class"),
                    InventoryWidth: GetInt(el, "inventory_width"),
                    InventoryHeight: GetInt(el, "inventory_height"),
                    DropLevel: GetInt(el, "drop_level"),
                    Tags: GetStringArray(el, "tags"),
                    InheritsFrom: GetString(el, "inherits_from"),
                    StackSize: stackSize,
                    StackSizeCurrencyTab: stackTab,
                    ChargesMax: chargesMax,
                    ChargesPerUse: chargesPerUse,
                    DurationMs: durationMs,
                    SkillsGranted: GetStringArray(el, "skills_granted"),
                    LifePerUse: life,
                    ManaPerUse: mana);
                dict[id] = item;
                if (!string.IsNullOrEmpty(item.Name))
                    byName.TryAdd(item.Name, item);
            }

            _baseItems = dict;
            _baseItemsByName = byName;
            log?.Invoke($"[repoe] loaded {dict.Count} base items from {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            log?.Invoke($"[repoe] could not read {path}: {ex.Message}");
        }
    }

    private static void LoadBuffs(string path, Action<string>? log)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            var dict = new Dictionary<string, RePoEBuff>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var el = prop.Value;
                if (el.ValueKind != JsonValueKind.Object) continue;
                dict[prop.Name] = new RePoEBuff(
                    Id: prop.Name,
                    Name: GetString(el, "name"),
                    Description: GetString(el, "description"),
                    Category: GetString(el, "category"),
                    Invisible: GetBool(el, "invisible"),
                    Removable: GetBool(el, "removable"),
                    Stats: GetStringArray(el, "stats"),
                    Visuals: GetString(el, "visuals"),
                    StackLimit: GetInt(el, "stack_limit"));
            }

            _buffs = dict;
            log?.Invoke($"[repoe] loaded {dict.Count} buffs from {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            log?.Invoke($"[repoe] could not read {path}: {ex.Message}");
        }
    }

    private static void LoadMods(string path, Action<string>? log)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            var dict = new Dictionary<string, RePoEMod>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var el = prop.Value;
                if (el.ValueKind != JsonValueKind.Object) continue;
                var statIds = new List<string>();
                if (el.TryGetProperty("stats", out var statsArr) && statsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var s in statsArr.EnumerateArray())
                    {
                        if (s.ValueKind == JsonValueKind.Object)
                        {
                            var sid = GetString(s, "id");
                            if (sid.Length > 0) statIds.Add(sid);
                        }
                        else if (s.ValueKind == JsonValueKind.String && s.GetString() is { Length: > 0 } str)
                        {
                            statIds.Add(str);
                        }
                    }
                }

                dict[prop.Name] = new RePoEMod(
                    Id: prop.Name,
                    Name: GetString(el, "name"),
                    Domain: GetString(el, "domain"),
                    GenerationType: GetString(el, "generation_type"),
                    RequiredLevel: GetInt(el, "required_level"),
                    Stats: statIds);
            }

            _mods = dict;
            log?.Invoke($"[repoe] loaded {dict.Count} mods from {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            log?.Invoke($"[repoe] could not read {path}: {ex.Message}");
        }
    }

    private static void LoadStats(string path, Action<string>? log)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            var dict = new Dictionary<string, RePoEStat>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var el = prop.Value;
                if (el.ValueKind != JsonValueKind.Object) continue;
                dict[prop.Name] = new RePoEStat(
                    Id: prop.Name,
                    IsLocal: GetBool(el, "is_local"),
                    IsVirtual: GetBool(el, "is_virtual"),
                    Semantic: GetString(el, "semantic"));
            }

            _stats = dict;
            log?.Invoke($"[repoe] loaded {dict.Count} stats from {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            log?.Invoke($"[repoe] could not read {path}: {ex.Message}");
        }
    }

    private static string GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static int GetInt(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;

    private static bool GetBool(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False && v.GetBoolean();

    private static IReadOnlyList<string> GetStringArray(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();
        var list = new List<string>(v.GetArrayLength());
        foreach (var item in v.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } s)
                list.Add(s);
        return list;
    }
}
