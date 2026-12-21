using System.Runtime.InteropServices;
using GameOffsets.Objects.FilesStructures;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Offsets;
using Poe2Overlay.Core.Plugins;

var passed = 0;
var failed = 0;

void Check(string name, bool condition, string? detail = null)
{
    if (condition)
    {
        passed++;
        Console.WriteLine($"  [PASS] {name}");
    }
    else
    {
        failed++;
        Console.WriteLine($"  [FAIL] {name}" + (detail is null ? "" : $" — {detail}"));
    }
}

void CheckOffset<T>(string field, int expected) where T : struct
{
    var actual = (int)Marshal.OffsetOf<T>(field);
    Check($"{typeof(T).Name}.{field} == 0x{expected:X3}", actual == expected, $"actual 0x{actual:X3}");
}

Console.WriteLine("=== 1. GameOffsets Schema v7 FieldOffset Checks ===");
CheckOffset<WorldAreaDatOffsets>(nameof(WorldAreaDatOffsets.IdPtr), 0x000);
CheckOffset<WorldAreaDatOffsets>(nameof(WorldAreaDatOffsets.NamePtr), 0x008);
CheckOffset<WorldAreaDatOffsets>(nameof(WorldAreaDatOffsets.Act), 0x010);
CheckOffset<WorldAreaDatOffsets>(nameof(WorldAreaDatOffsets.IsTown), 0x014);
CheckOffset<WorldAreaDatOffsets>(nameof(WorldAreaDatOffsets.HasWaypoint), 0x015);
CheckOffset<WorldAreaDatOffsets>(nameof(WorldAreaDatOffsets.AreaLevel), 0x026);
CheckOffset<WorldAreaDatOffsets>(nameof(WorldAreaDatOffsets.Hash16), 0x02A);
CheckOffset<WorldAreaDatOffsets>(nameof(WorldAreaDatOffsets.IsMapArea), 0x0E4);
CheckOffset<WorldAreaDatOffsets>(nameof(WorldAreaDatOffsets.MaxLevel), 0x12A);

CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.Name), 0x000);
CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.Description), 0x008);
CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.Invisible), 0x010);
CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.Removable), 0x011);
CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.DisplayName), 0x012);
CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.CancelOnDeath), 0x02A);
CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.MergeMode), 0x02B);
CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.ShowCount), 0x02F);
CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.BuffType), 0x067);
CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.BuffCategory), 0x067);
CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.BuffLimit), 0x06F);
CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.IsRecovery), 0x07C);
CheckOffset<BuffDefinitionsOffset>(nameof(BuffDefinitionsOffset.UIStackMode), 0x08F);

CheckOffset<GrantedEffectsDatOffset>(nameof(GrantedEffectsDatOffset.Name), 0x000);
CheckOffset<GrantedEffectsDatOffset>(nameof(GrantedEffectsDatOffset.IsSupport), 0x008);
CheckOffset<GrantedEffectsDatOffset>(nameof(GrantedEffectsDatOffset.SupportGemLetter), 0x019);
CheckOffset<GrantedEffectsDatOffset>(nameof(GrantedEffectsDatOffset.Hash32), 0x043);
CheckOffset<GrantedEffectsDatOffset>(nameof(GrantedEffectsDatOffset.CannotBeSupported), 0x047);
CheckOffset<GrantedEffectsDatOffset>(nameof(GrantedEffectsDatOffset.LifeLeech), 0x048);
CheckOffset<GrantedEffectsDatOffset>(nameof(GrantedEffectsDatOffset.CastTime), 0x04C);
CheckOffset<GrantedEffectsDatOffset>(nameof(GrantedEffectsDatOffset.ActiveSkillRowPtr), 0x050);
CheckOffset<GrantedEffectsDatOffset>(nameof(GrantedEffectsDatOffset.ActiveSkillDatPtr), 0x057);
CheckOffset<GrantedEffectsDatOffset>(nameof(GrantedEffectsDatOffset.SkillId), 0x0A4);

CheckOffset<GrantedEffectsPerLevelDatOffset>(nameof(GrantedEffectsPerLevelDatOffset.GrantedEffectDatPtr), 0x000);
CheckOffset<GrantedEffectsPerLevelDatOffset>(nameof(GrantedEffectsPerLevelDatOffset.Level), 0x010);
CheckOffset<GrantedEffectsPerLevelDatOffset>(nameof(GrantedEffectsPerLevelDatOffset.CostMultiplier), 0x014);
CheckOffset<GrantedEffectsPerLevelDatOffset>(nameof(GrantedEffectsPerLevelDatOffset.StoredUses), 0x018);
CheckOffset<GrantedEffectsPerLevelDatOffset>(nameof(GrantedEffectsPerLevelDatOffset.Cooldown), 0x01C);
CheckOffset<GrantedEffectsPerLevelDatOffset>(nameof(GrantedEffectsPerLevelDatOffset.CooldownBypassType), 0x020);
CheckOffset<GrantedEffectsPerLevelDatOffset>(nameof(GrantedEffectsPerLevelDatOffset.VaalSouls), 0x024);
CheckOffset<GrantedEffectsPerLevelDatOffset>(nameof(GrantedEffectsPerLevelDatOffset.VaalStoredUses), 0x028);
CheckOffset<GrantedEffectsPerLevelDatOffset>(nameof(GrantedEffectsPerLevelDatOffset.CooldownGroup), 0x02C);
CheckOffset<GrantedEffectsPerLevelDatOffset>(nameof(GrantedEffectsPerLevelDatOffset.PvPDamageMultiplier), 0x030);
CheckOffset<GrantedEffectsPerLevelDatOffset>(nameof(GrantedEffectsPerLevelDatOffset.SoulGainPreventionDuration), 0x034);
CheckOffset<GrantedEffectsPerLevelDatOffset>(nameof(GrantedEffectsPerLevelDatOffset.AttackSpeedMultiplier), 0x038);

CheckOffset<ActiveSkillsDatOffset>(nameof(ActiveSkillsDatOffset.IdPtr), 0x000);
CheckOffset<ActiveSkillsDatOffset>(nameof(ActiveSkillsDatOffset.DisplayedNamePtr), 0x008);
CheckOffset<ActiveSkillsDatOffset>(nameof(ActiveSkillsDatOffset.DescriptionPtr), 0x010);
CheckOffset<ActiveSkillsDatOffset>(nameof(ActiveSkillsDatOffset.IconDdsFilePtr), 0x028);
CheckOffset<ActiveSkillsDatOffset>(nameof(ActiveSkillsDatOffset.GrantedEffectIdPtr), 0x061);
CheckOffset<ActiveSkillsDatOffset>(nameof(ActiveSkillsDatOffset.SkillTotemId), 0x06A);
CheckOffset<ActiveSkillsDatOffset>(nameof(ActiveSkillsDatOffset.IsManuallyCasted), 0x06E);
CheckOffset<ActiveSkillsDatOffset>(nameof(ActiveSkillsDatOffset.IsGem), 0x0A0);

CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.IdPtr), 0x000);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.IsPublic), 0x008);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.IsLocal), 0x009);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.IsWeaponLocal), 0x00A);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.Semantic), 0x00B);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.IsParty), 0x00F);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.IsVirtual), 0x010);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.IsProxied), 0x031);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.Hash32), 0x032);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.CannotGrantToMinion), 0x056);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.IsApplyDamageFunctionStat), 0x057);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.IsScalable), 0x058);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.WeaponHandCheck), 0x079);

CheckOffset<BaseItemTypesDatOffset>(nameof(BaseItemTypesDatOffset.IdPtr), 0x000);
CheckOffset<BaseItemTypesDatOffset>(nameof(BaseItemTypesDatOffset.ItemClassRowPtr), 0x008);
CheckOffset<BaseItemTypesDatOffset>(nameof(BaseItemTypesDatOffset.Width), 0x018);
CheckOffset<BaseItemTypesDatOffset>(nameof(BaseItemTypesDatOffset.Height), 0x01C);
CheckOffset<BaseItemTypesDatOffset>(nameof(BaseItemTypesDatOffset.NamePtr), 0x020);
CheckOffset<BaseItemTypesDatOffset>(nameof(BaseItemTypesDatOffset.InheritsFromPtr), 0x028);
CheckOffset<BaseItemTypesDatOffset>(nameof(BaseItemTypesDatOffset.DropLevel), 0x030);
CheckOffset<BaseItemTypesDatOffset>(nameof(BaseItemTypesDatOffset.SizeOnGround), 0x054);
CheckOffset<BaseItemTypesDatOffset>(nameof(BaseItemTypesDatOffset.ModDomain), 0x078);
CheckOffset<BaseItemTypesDatOffset>(nameof(BaseItemTypesDatOffset.Hash32), 0x08C);
CheckOffset<BaseItemTypesDatOffset>(nameof(BaseItemTypesDatOffset.InflectionPtr), 0x0A0);
CheckOffset<BaseItemTypesDatOffset>(nameof(BaseItemTypesDatOffset.IsCorrupted), 0x0B8);

CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.IdPtr), 0x000);
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.Hash16), 0x008);
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.ModTypeRowPtr), 0x00A);
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.Level), 0x01A);
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.Domain), 0x05E);
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.NamePtr), 0x062);
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.GenerationType), 0x06A);
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.Stat1Value), 0x07E);
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.Stat2Value), 0x082);
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.Stat3Value), 0x086);
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.Stat4Value), 0x08A);

Console.WriteLine("\n=== 2. RePoEData Offline Loading Tests ===");
var tempDir = Path.Combine(Path.GetTempPath(), $"poe2overlay_test_{Guid.NewGuid():N}");
Directory.CreateDirectory(tempDir);
try
{
    File.WriteAllText(Path.Combine(tempDir, "mods.json"), """
        {
          "Strength1": {
            "name": "of the Brute",
            "domain": "item",
            "generation_type": "suffix",
            "required_level": 1,
            "stats": [{ "id": "additional_strength" }]
          }
        }
        """);
    File.WriteAllText(Path.Combine(tempDir, "stats.json"), """
        {
          "additional_strength": {
            "is_local": false,
            "is_virtual": false,
            "semantic": "value"
          }
        }
        """);

    RePoEData.LoadFromDirectory(tempDir);
    Check("RePoEData.TryGetMod(\"Strength1\")",
        RePoEData.TryGetMod("Strength1", out var mod) && mod.Name == "of the Brute" && mod.Stats.Count == 1);
    Check("RePoEData.TryGetStat(\"additional_strength\")",
        RePoEData.TryGetStat("additional_strength", out var stat) && stat.Semantic == "value");
}
finally
{
    Directory.Delete(tempDir, recursive: true);
}

Console.WriteLine("\n=== 3. PluginLoader Fault Isolation & Metadata Tests ===");
var loader = new PluginLoader();
var faulty = new FaultyPlugin();
var field = typeof(PluginLoader).GetField("_plugins", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
((List<IPlugin>)field.GetValue(loader)!).Add(faulty);

for (var i = 0; i < 12; i++) loader.Tick();
Check("FaultyPlugin auto-disabled after 10 consecutive faults", loader.IsDisabled(faulty));
Check("FaultyPlugin stopped ticking after disable", faulty.TickCalls == 10, $"TickCalls={faulty.TickCalls}");
loader.ResetFaults(faulty);
Check("ResetFaults re-enables plugin", !loader.IsDisabled(faulty));
Check("GetMetadata returns IPluginMetadata", PluginLoader.GetMetadata(faulty)?.ApiKind == PluginApiKind.Core);

Console.WriteLine("\n=== 4. OffsetStore & SettingsStore Round-Trip Tests ===");
var storeTemp = Path.Combine(Path.GetTempPath(), $"poe2overlay_store_{Guid.NewGuid():N}");
Directory.CreateDirectory(storeTemp);
try
{
    var offsetsPath = Path.Combine(storeTemp, "offsets.json");
    File.WriteAllText(offsetsPath, """
        {
          "gameVersion": "v1",
          "moduleSize": "0x1000",
          "processNames": ["PathOfExile"],
          "structs": {
            "Sample": { "FieldA": "0x24", "FieldB": 40 }
          }
        }
        """);
    var store = OffsetStore.Load(offsetsPath);
    Check("OffsetStore.Load parses version", store.GameVersion == "v1");
    Check("OffsetStore.Load parses hex offset", store.Offset("Sample", "FieldA") == 0x24);
    Check("OffsetStore.Load parses expected module size", store.ExpectedModuleSize == 0x1000);

    OffsetStore.Stamp(offsetsPath, "v2", 0x2000);
    store.Reload(offsetsPath);
    Check("OffsetStore.Reload updates version", store.GameVersion == "v2");
    Check("OffsetStore.Reload updates module size", store.ExpectedModuleSize == 0x2000);

    var settingsPath = Path.Combine(storeTemp, "SamplePlugin.json");
    var settings = new SampleSettings();
    settings.Enable.Value = false;
    settings.MaxRange.Value = 42;
    SettingsStore.Save(settings, settingsPath);

    var reloaded = SettingsStore.Load<SampleSettings>(settingsPath);
    Check("SettingsStore round-trips ToggleNode", !reloaded.Enable.Value);
    Check("SettingsStore round-trips RangeNode<int>", reloaded.MaxRange.Value == 42);

    Console.WriteLine("\n=== 5. PluginServices (Storage & Notifier) Tests ===");
    var storage = new PluginStorage(storeTemp, "My:Test/Plugin");
    storage.WriteJson("sub/state.json", new Dictionary<string, int> { ["drops"] = 7 });
    var loaded = storage.ReadJson<Dictionary<string, int>>("sub/state.json");
    Check("PluginStorage round-trips JSON", loaded is not null && loaded["drops"] == 7);
    storage.AppendLine("events.log", "line1");
    Check("PluginStorage.AppendLine writes file", storage.ReadText("events.log")?.Contains("line1") == true);
    Check("PluginStorage.ListFiles enumerates files", storage.ListFiles().Count == 2);

    var blocked = false;
    try { storage.ResolvePath("../escape.txt"); }
    catch (UnauthorizedAccessException) { blocked = true; }
    Check("PluginStorage blocks path traversal", blocked);

    var alerts = new List<string>();
    var notifier = new PluginNotifier(alerts.Add);
    notifier.Log("TestPlugin", "hello");
    Check("PluginNotifier.Log prefixes alert", alerts.Count == 1 && alerts[0] == "[alert:TestPlugin] hello");
}
finally
{
    Directory.Delete(storeTemp, recursive: true);
}

Console.WriteLine($"\nRESULTS: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

sealed class SampleSettings
{
    public ToggleNode Enable { get; set; } = new(true);
    public RangeNode<int> MaxRange { get; set; } = new(10, 0, 100);
}

sealed class FaultyPlugin : IPlugin, IPluginMetadata
{
    public int TickCalls { get; private set; }
    public string Name => "FaultyTestPlugin";
    public string Version => "1.0.0";
    public string Author => "Tests";
    public string Description => "Always throws in Tick.";
    public PluginApiKind ApiKind => PluginApiKind.Core;
    public PluginCapabilities Capabilities => PluginCapabilities.LocalStorage;
    public void Initialize(PluginContext context) { }
    public void Tick() { TickCalls++; throw new InvalidOperationException("boom"); }
    public void Render(IOverlayCanvas canvas) { }
    public void Shutdown() { }
}
