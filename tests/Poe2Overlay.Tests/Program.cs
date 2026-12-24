using System.Runtime.InteropServices;
using GameOffsets.Objects.FilesStructures;
using Poe2Overlay.Core.Api;
using Poe2Overlay.Core.Diagnostics;
using Poe2Overlay.Core.Game;
using Poe2Overlay.Core.Interaction;
using Poe2Overlay.Core.Memory;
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
CheckOffset<WorldAreaDatOffsets>(nameof(WorldAreaDatOffsets.IsMapArea), 0x0DC);
CheckOffset<WorldAreaDatOffsets>(nameof(WorldAreaDatOffsets.MaxLevel), 0x122);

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
CheckOffset<GrantedEffectsDatOffset>(nameof(GrantedEffectsDatOffset.SkillId), 0x09C);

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
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.IsProxied), 0x021);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.Hash32), 0x022);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.CannotGrantToMinion), 0x046);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.IsApplyDamageFunctionStat), 0x047);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.IsScalable), 0x048);
CheckOffset<StatsDatOffset>(nameof(StatsDatOffset.WeaponHandCheck), 0x069);
CheckOffset<GameOffsets.Objects.Components.ActiveSkillDetails>(nameof(GameOffsets.Objects.Components.ActiveSkillDetails.PerLevelRowPtr), 0x58);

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
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.Stat2Value), 0x086);
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.Stat3Value), 0x08E);
CheckOffset<ModsDatOffset>(nameof(ModsDatOffset.Stat4Value), 0x096);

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
    File.WriteAllText(Path.Combine(tempDir, "world_areas.json"), """
        {
          "G1_1": {
            "name": "The Riverbank",
            "act": 1,
            "area_level": 1,
            "is_town": false,
            "has_waypoint": false,
            "tags": ["area_with_water"]
          }
        }
        """);
    File.WriteAllText(Path.Combine(tempDir, "base_items.json"), """
        {
          "Metadata/Items/Currency/CurrencyRerollRare": {
            "name": "Chaos Orb",
            "item_class": "StackableCurrency",
            "inventory_width": 1,
            "inventory_height": 1,
            "drop_level": 12,
            "tags": ["currency"]
          },
          "Metadata/Items/Weapons/TwoHandWeapons/Staves/FourStaff5": {
            "name": "Pyrophyte Staff",
            "skills_granted": ["Metadata/Items/Gem/SkillGemSolarOrb"]
          },
          "Metadata/Items/Gem/SkillGemSolarOrb": { "name": "Solar Orb" }
        }
        """);
    File.WriteAllText(Path.Combine(tempDir, "buffs.json"), """
        {
          "tailwind": {
            "name": "Tailwind",
            "description": "Increased Action Speed",
            "category": "Buff",
            "invisible": false,
            "removable": true,
            "stats": ["action_speed_+%"]
          }
        }
        """);

    RePoEData.LoadFromDirectory(tempDir);
    Check("RePoEData.TryGetMod(\"Strength1\")",
        RePoEData.TryGetMod("Strength1", out var mod) && mod.Name == "of the Brute" && mod.Stats.Count == 1);
    Check("RePoEData.TryGetStat(\"additional_strength\")",
        RePoEData.TryGetStat("additional_strength", out var stat) && stat.Semantic == "value");
    Check("RePoEData.TryGetWorldArea(\"G1_1\")",
        RePoEData.TryGetWorldArea("G1_1", out var area) && area.Name == "The Riverbank" && area.Act == 1);
    Check("RePoEData.TryGetBaseItem(\"Chaos Orb\")",
        RePoEData.TryGetBaseItem("Metadata/Items/Currency/CurrencyRerollRare", out var item) && item.Name == "Chaos Orb");
    Check("RePoEData.GrantedSkillNames resolves inherent skills",
        RePoEData.TryGetBaseItem("Metadata/Items/Weapons/TwoHandWeapons/Staves/FourStaff5", out var staff)
        && RePoEData.GrantedSkillNames(staff) is ["Solar Orb"]);
    Check("GrantedSkills matches unique mod ids to skill names",
        GrantedSkills.KeyFromModId("UniqueGrantsCandlemakersIncinerate1") == GrantedSkills.Key("Candlemaker's Incinerate")
        && GrantedSkills.KeyFromModId("UniqueGrantsRadianceSkill1") == GrantedSkills.Key("Radiance")
        && GrantedSkills.KeyFromModId("UniqueFireResist2") is null);
    Check("GrantedSkills matches minion skill names and reads the weapon set",
        GrantedSkills.Matches(GrantedSkills.Key("Skeletal Warrior"), "Skeletal Warrior Minion")
        && !GrantedSkills.Matches(GrantedSkills.Key("Solar Orb"), "Contagion")
        && GrantedSkills.WeaponSet(0x82C00040) == 1 && GrantedSkills.WeaponSet(0x82C00041) == 2);
    ActiveSkillLevel[] active =
    [
        new("Candlemaker's Incinerate", 8, 1), new("Candlemaker's Incinerate", 9, 2),
        new("Skeletal Warrior Minion", 5, 2),
    ];
    string[] gloveMods = ["UniqueFireResist2", "UniqueGrantsCandlemakersIncinerate1"];
    Check("GrantedSkills.Resolve shows both weapon sets for armour",
        GrantedSkills.Resolve([], gloveMods, active, InventoryId.Gloves) is [var glove]
        && glove.ToString() == "Level 8 (set 1), 9 (set 2) Candlemaker's Incinerate");
    Check("GrantedSkills.Resolve uses a weapon's own set",
        GrantedSkills.Resolve(["Skeletal Warrior"], [], active, InventoryId.OffhandSwap) is [var sceptre]
        && sceptre.ToString() == "Level 5 Skeletal Warrior");
    Check("GrantedSkills.Resolve gives no level for an unequipped item",
        GrantedSkills.Resolve(["Solar Orb"], gloveMods, active, null) is [var loose] && loose.ToString() == "Solar Orb");
    Check("BuffKind covers hex, herald and charm, and a hex counts as a debuff",
        new BuffInfo("curse_vulnerability", 0, 0, 1, false, 5) is { Kind: BuffKind.Hex, IsDebuff: true }
        && new BuffInfo("herald_of_blood", 0, 0, 1, false, 13) is { Kind: BuffKind.Herald, IsDebuff: false }
        && new BuffInfo("utility_charm_fire_resistance", 0, 0, 1, false, 17).Kind == BuffKind.Charm);
    Check("BuffKind covers marks, and a mark counts as a debuff",
        new BuffInfo("freezing_mark", 0, 0, 1, false, 14) is { Kind: BuffKind.Mark, IsDebuff: true });
    Check("RePoEData.TryGetBuff(\"tailwind\")",
        RePoEData.TryGetBuff("tailwind", out var buff) && buff.Name == "Tailwind" && buff.Removable);
    Check("RePoEData.TryFindBaseItemByName hits case-insensitively",
        RePoEData.TryFindBaseItemByName("chaos orb", out var byNameItem) && byNameItem.Id == "Metadata/Items/Currency/CurrencyRerollRare");
    Check("RePoEData.TryFindBaseItemByName returns false on miss",
        !RePoEData.TryFindBaseItemByName("Nonexistent Item", out _));
    Check("RePoEData.TryFindWorldAreaByName hits case-insensitively",
        RePoEData.TryFindWorldAreaByName("the riverbank", out var byNameArea) && byNameArea.Id == "G1_1");
    Check("RePoEData.TryFindWorldAreaByName returns false on miss",
        !RePoEData.TryFindWorldAreaByName("Nonexistent Area", out _));
}
finally
{
    Directory.Delete(tempDir, recursive: true);
}

Console.WriteLine("\n=== 3. PluginLoader Fault Isolation, Diagnostics & Capabilities Tests ===");
var loader = new PluginLoader();
var faulty = new FaultyPlugin();
var field = typeof(PluginLoader).GetField("_plugins", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
((List<IPlugin>)field.GetValue(loader)!).Add(faulty);

for (var i = 0; i < 12; i++) loader.Tick();
var diag = loader.GetDiagnostics(faulty);
Check("FaultyPlugin auto-disabled after 10 consecutive faults", loader.IsDisabled(faulty) && diag.IsDisabled);
Check("FaultyPlugin stopped ticking after disable", faulty.TickCalls == 10, $"TickCalls={faulty.TickCalls}");
Check("GetDiagnostics tracks TotalFaults and ConsecutiveFaults", diag.TotalFaults == 10 && diag.ConsecutiveFaults == 10);
Check("GetDiagnostics tracks TickCount, LastTickMs, and MaxTickMs",
    diag.TickCount == 10 && diag.LastTickMs >= 0 && diag.MaxTickMs >= diag.LastTickMs);
Check("GetDiagnostics records LastError and LastErrorPhase",
    diag.LastErrorPhase == "Tick" && diag.LastError?.Contains("InvalidOperationException: boom") == true);

loader.ResetTimings();
var afterTimingReset = loader.GetDiagnostics(faulty);
Check("ResetTimings clears MaxTickMs and MaxRenderMs",
    afterTimingReset.MaxTickMs == 0 && afterTimingReset.MaxRenderMs == 0);

loader.ResetFaults(faulty);
var afterReset = loader.GetDiagnostics(faulty);
Check("ResetFaults re-enables plugin and clears consecutive faults", !afterReset.IsDisabled && afterReset.ConsecutiveFaults == 0);
Check("ResetFaults preserves historical TotalFaults", afterReset.TotalFaults == 10);

loader.Render(new NullCanvas());
var afterRender = loader.GetDiagnostics(faulty);
Check("Render fault recorded in diagnostics", afterRender.RenderCount == 1 && afterRender.LastErrorPhase == "Render");

for (var i = 0; i < 10; i++) loader.Tick();
Check("FaultyPlugin disabled again after consecutive faults", loader.IsDisabled(faulty));
loader.ResetAllFaults();
Check("ResetAllFaults re-enables disabled plugins", !loader.IsDisabled(faulty));
Check("GetMetadata returns IPluginMetadata", PluginLoader.GetMetadata(faulty)?.ApiKind == PluginApiKind.Core);

var loadRoot = Path.Combine(Path.GetTempPath(), $"poe2overlay_load_{Guid.NewGuid():N}");
var loadPlugins = Path.Combine(loadRoot, "plugins");
Directory.CreateDirectory(loadPlugins);
try
{
    var ownDll = typeof(FailingInitPlugin).Assembly.Location;
    File.Copy(ownDll, Path.Combine(loadPlugins, Path.GetFileName(ownDll)));
    var partialLoader = new PluginLoader();
    partialLoader.LoadFromCollectible(loadPlugins, new PluginContext
    {
        Memory = null!,
        Offsets = null!,
        Player = null!,
        Game = null!,
        DataDirectory = loadRoot,
        Log = _ => { },
    });
    var names = partialLoader.Plugins.Select(p => p.Name).ToList();
    Check("A plugin that fails to start does not stop the others in its DLL",
        names.Contains("FaultyTestPlugin") && !names.Contains("FailingInitTestPlugin"));
    Check("A plugin that fails to start is closed", File.Exists(Path.Combine(loadRoot, "failed-init-closed.txt")));
    partialLoader.ShutdownAll();
}
finally
{
    Directory.Delete(loadRoot, recursive: true);
}

var renderLoader = new PluginLoader();
var renderFaulty = new RenderFaultPlugin();
((List<IPlugin>)field.GetValue(renderLoader)!).Add(renderFaulty);
for (var i = 0; i < 10; i++) { renderLoader.Tick(); renderLoader.Render(new NullCanvas()); }
Check("Render faults disable a plugin even while its Tick succeeds", renderLoader.IsDisabled(renderFaulty));

var baseCtx = new PluginContext
{
    Memory = null!,
    Offsets = null!,
    Player = null!,
    Game = null!,
    DataDirectory = Path.GetTempPath(),
    Log = _ => { },
    Controller = null!,
};
var localCtx = PluginLoader.CreatePluginContext(baseCtx, "LocalOnly", PluginCapabilities.LocalStorage);
var netCtx = PluginLoader.CreatePluginContext(baseCtx, "WithNet", PluginCapabilities.Network);
Check("CreatePluginContext omits Http without Network capability", localCtx.Http is null);
Check("CreatePluginContext provides Http with Network capability", netCtx.Http is not null);
Check("CreatePluginContext provides scoped Storage", localCtx.Storage is not null && netCtx.Storage is not null);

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
    Check("OffsetStore.TryOffset returns null for missing field", store.TryOffset("Sample", "DoesNotExist") is null);
    var missingThrew = false;
    try { _ = store.Value("Sample", "DoesNotExist"); }
    catch (KeyNotFoundException) { missingThrew = true; }
    Check("OffsetStore.Value throws KeyNotFoundException for missing field", missingThrew);

    var settingsPath = Path.Combine(storeTemp, "SamplePlugin.json");
    var settings = new SampleSettings();
    settings.Enable.Value = false;
    settings.MaxRange.Value = 42;
    settings.Scale.Value = 1.75f;
    settings.Label.Value = "CustomLabel";
    settings.Mode.Value = "Beta";
    SettingsStore.Save(settings, settingsPath);

    var reloaded = SettingsStore.Load<SampleSettings>(settingsPath);
    Check("SettingsStore round-trips ToggleNode", !reloaded.Enable.Value);
    Check("SettingsStore round-trips RangeNode<int>", reloaded.MaxRange.Value == 42);
    Check("SettingsStore round-trips RangeNode<float>", MathF.Abs(reloaded.Scale.Value - 1.75f) < 0.001f);
    Check("SettingsStore round-trips TextNode", reloaded.Label.Value == "CustomLabel");
    Check("SettingsStore round-trips ListNode", reloaded.Mode.Value == "Beta");

    SettingsStore.Flush();
    var onDisk = File.ReadAllText(settingsPath);
    using (new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
        SettingsStore.Load<SampleSettings>(settingsPath);
    SettingsStore.Save(new SampleSettings(), settingsPath);
    SettingsStore.Flush();
    Check("SettingsStore does not overwrite a file it could not open", File.ReadAllText(settingsPath) == onDisk);
    Check("SettingsStore reads the file again once it is free", SettingsStore.Load<SampleSettings>(settingsPath).MaxRange.Value == 42);

    var corruptPath = Path.Combine(storeTemp, "CorruptPlugin.json");
    File.WriteAllText(corruptPath, "{ invalid json !!!");
    var fallback = SettingsStore.Load<SampleSettings>(corruptPath);
    Check("SettingsStore falls back to defaults on corrupt JSON", fallback.Enable.Value && fallback.MaxRange.Value == 10);
    Check("SettingsStore preserves corrupt file as .corrupt", File.Exists(corruptPath + ".corrupt"));

    var bakPath = Path.Combine(storeTemp, "BackupRecovery.json");
    var bakSettings = new SampleSettings();
    bakSettings.MaxRange.Value = 77;
    SettingsStore.Save(bakSettings, bakPath);
    Check("SettingsStore Flush waits for the file", SettingsStore.Flush() && File.Exists(bakPath));
    bakSettings.MaxRange.Value = 99;
    SettingsStore.Save(bakSettings, bakPath); // creates .bak with MaxRange = 77
    SettingsStore.Flush();
    File.WriteAllText(bakPath, "{ broken !");
    var restored = SettingsStore.Load<SampleSettings>(bakPath);
    Check("SettingsStore restores from .bak on corrupt JSON", restored.MaxRange.Value == 77);

    var heldPath = Path.Combine(storeTemp, "HeldDuringSave.json");
    var held = new SampleSettings();
    SettingsStore.Save(held, heldPath);
    SettingsStore.Flush();
    var holder = new FileStream(heldPath, FileMode.Open, FileAccess.Read, FileShare.None);
    var release = Task.Run(() => { Thread.Sleep(200); holder.Dispose(); });
    held.MaxRange.Value = 55;
    SettingsStore.Save(held, heldPath);
    SettingsStore.Flush();
    release.Wait();
    Check("SettingsStore retries a save while the file is briefly held",
        SettingsStore.Load<SampleSettings>(heldPath).MaxRange.Value == 55);

    var interruptedPath = Path.Combine(storeTemp, "Interrupted.json");
    File.WriteAllText(interruptedPath + ".bak", "{ \"MaxRange\": 21 }");
    File.WriteAllText(interruptedPath + ".tmp", "{ \"MaxRange\": 22 }");
    Check("SettingsStore recovers the newest copy after an interrupted save",
        SettingsStore.Load<SampleSettings>(interruptedPath).MaxRange.Value == 22);
    File.WriteAllText(interruptedPath + ".tmp", "{ cut off");
    Check("SettingsStore falls back to .bak when the newest copy is cut off",
        SettingsStore.Load<SampleSettings>(interruptedPath).MaxRange.Value == 21);
    File.Delete(interruptedPath + ".tmp");
    Check("SettingsStore does not bring back a deleted settings file from .bak",
        SettingsStore.Load<SampleSettings>(interruptedPath).MaxRange.Value == 10);

    var combined = Poe2Overlay.Core.Entities.Components.Stats.Combine(
        new Dictionary<int, int> { [1] = 583, [2] = 7 }, new Dictionary<int, int> { [1] = 583, [3] = 4 });
    Check("Stats in both lists are not added twice", combined.Count == 3 && combined[1] == 583 && combined[2] == 7 && combined[3] == 4);

    var logBuf = new LogBuffer(capacity: 3);
    logBuf.Add("one");
    logBuf.Add("two");
    logBuf.Add("three");
    logBuf.Add("four");
    var snap = logBuf.Snapshot();
    Check("LogBuffer keeps most recent N entries in order",
        snap.Length == 3 && snap[0].EndsWith("two") && snap[2].EndsWith("four"));
    logBuf.Clear();
    Check("LogBuffer.Clear empties buffer", logBuf.Snapshot().Length == 0);

    var badCapThrew = false;
    try { _ = new LogBuffer(0); }
    catch (ArgumentOutOfRangeException) { badCapThrew = true; }
    Check("LogBuffer rejects non-positive capacity", badCapThrew);

    Console.WriteLine("\n=== 5. PluginServices (Storage & Notifier) Tests ===");
    var storage = new PluginStorage(storeTemp, "My:Test/Plugin");
    storage.WriteJson("sub/state.json", new Dictionary<string, int> { ["drops"] = 7 });
    var loaded = storage.ReadJson<Dictionary<string, int>>("sub/state.json");
    Check("PluginStorage round-trips JSON", loaded is not null && loaded["drops"] == 7);
    storage.AppendLine("events.log", "line1");
    Check("PluginStorage.AppendLine writes file", storage.ReadText("events.log")?.Contains("line1") == true);
    Check("PluginStorage.ListFiles enumerates files", storage.ListFiles().Count == 2);

    var concurrencyErrors = 0;
    Parallel.For(0, 40, i =>
    {
        try
        {
            storage.WriteText("concurrent.txt", $"val-{i}");
            storage.AppendLine("concurrent.log", $"entry-{i}");
        }
        catch { Interlocked.Increment(ref concurrencyErrors); }
    });
    Check("PluginStorage handles concurrent WriteText and AppendLine", concurrencyErrors == 0);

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

Console.WriteLine("\n=== 6. PluginLoader Collectible Dependency Resolution Tests ===");
var hostPluginsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Poe2Overlay.Host", "bin", "Release", "net10.0-windows", "plugins"));
if (Directory.Exists(hostPluginsDir) &&
    File.Exists(Path.Combine(hostPluginsDir, "ExileCore2Demo.dll")) &&
    File.Exists(Path.Combine(hostPluginsDir, "Poe2Overlay.Compat.ExileCore2.dll")) &&
    File.Exists(Path.Combine(hostPluginsDir, "GameHelper2Demo.dll")) &&
    File.Exists(Path.Combine(hostPluginsDir, "Poe2Overlay.Compat.GameHelper2.dll")))
{
    var loadLogs = new List<string>();
    var loadCtx = new PluginContext
    {
        Memory = null!,
        Offsets = null!,
        Player = null!,
        Game = null!,
        DataDirectory = Path.GetTempPath(),
        Log = loadLogs.Add,
        Controller = null!,
    };
    var collectLoader = new PluginLoader();
    collectLoader.LoadFromCollectible(hostPluginsDir, loadCtx);
    var missingAsm = loadLogs.Where(l =>
        l.Contains("Could not load file or assembly", StringComparison.OrdinalIgnoreCase) ||
        l.Contains("Unable to load one or more of the requested types", StringComparison.OrdinalIgnoreCase)).ToList();
    Check("LoadFromCollectible resolves sibling compat assemblies", missingAsm.Count == 0, string.Join(" | ", missingAsm));

    loadLogs.Clear();
    collectLoader.ReloadCollectible(hostPluginsDir, loadCtx);
    var missingAsmReload = loadLogs.Where(l =>
        l.Contains("Could not load file or assembly", StringComparison.OrdinalIgnoreCase) ||
        l.Contains("Unable to load one or more of the requested types", StringComparison.OrdinalIgnoreCase)).ToList();
    Check("ReloadCollectible resolves sibling compat assemblies", missingAsmReload.Count == 0, string.Join(" | ", missingAsmReload));
    collectLoader.ShutdownAll();
}
else
{
    Console.WriteLine("  [SKIP] Host Release plugins directory not found for compat resolution check.");
}

Check("A known friendly is matched with and without a level suffix",
    Poe2Overlay.Core.Entities.KnownFriendlies.Contains("Metadata/Monsters/X/RavenousSwarmPlayerSummoned") &&
    Poe2Overlay.Core.Entities.KnownFriendlies.Contains("Metadata/Monsters/X/RavenousSwarmPlayerSummoned@12"));
Check("Other monsters are not known friendlies", !Poe2Overlay.Core.Entities.KnownFriendlies.Contains("Metadata/Monsters/X/RavenousSwarm@12"));

var watch = new AreaWatch();
Check("AreaWatch waits while no area can be read", !watch.Update(5, 0, 0));
Check("AreaWatch reports the first readable area once", watch.Update(5, 0x1000, 7) && !watch.Update(5, 0x1000, 7));
Check("AreaWatch waits between characters even if the counter moves", !watch.Update(6, 0, 0));
Check("AreaWatch reports the area that arrives after the counter moved", watch.Update(6, 0x2000, 8));
Check("AreaWatch reports a different area under the same counter", watch.Update(6, 0x3000, 9));

Check("CrashLog recognises an access violation", CrashLog.DescribeCrashCode(0xC0000005)?.StartsWith("access violation") == true);
Check("CrashLog does not call a normal or forced exit a crash",
    CrashLog.DescribeCrashCode(0) is null && CrashLog.DescribeCrashCode(1) is null && CrashLog.DescribeCrashCode(0xC000013A) is null);
var crashDir = Path.Combine(Path.GetTempPath(), "poe2-crash-" + Guid.NewGuid().ToString("N"));
var lines = new List<string>();
var firstRun = new CrashLog(crashDir);
firstRun.Start(lines.Add);
firstRun.Record("The game crashed: test");
firstRun.CleanExit();
new CrashLog(crashDir).Start(lines.Add);
Check("CrashLog reports a recorded crash on the next start", lines.Any(l => l.Contains("The game crashed: test")));
lines.Clear();
new CrashLog(crashDir).Start(lines.Add); // the run above never closed cleanly
Check("CrashLog reports a run that did not close", lines.Any(l => l.Contains("cause was not recorded")));
Directory.Delete(crashDir, recursive: true);

var timing = new TimingStat();
timing.Add(4);
timing.Add(2);
Check("TimingStat shows last, average and peak", timing.ToString() == "2.00 ms (avg 3.00, max 4.00)", timing.ToString());
timing.Reset();
Check("TimingStat reset clears the average and peak", timing.ToString() == "2.00 ms (avg 0.00, max 0.00)  previous max 4.00", timing.ToString());
timing.Reset();
Check("TimingStat keeps the previous peak over an empty reset", timing.ToString().EndsWith("previous max 4.00"), timing.ToString());
Check("TimingStat expires at 999:59:59", !TimingStat.Expired(new TimeSpan(999, 59, 58)) && TimingStat.Expired(TimingStat.Limit)
    && TimingStat.Elapsed(TimingStat.Limit) == "999:59:59");
Check("TimingStat formats elapsed time past a day", TimingStat.Elapsed(new TimeSpan(1, 2, 3, 4)) == "26:03:04");

Console.WriteLine("\n=== 7. Write page checks ===");
{
    // Pages: 0x1000 read/write, 0x2000 read-only, 0x3000 guard, 0x4000 free.
    MemoryRegion? Fake(long at) => (at & ~0xFFFL) switch
    {
        0x1000 => new(0x1000, 0x1000, 0x1000, 0x04),
        0x2000 => new(0x2000, 0x1000, 0x1000, 0x02),
        0x3000 => new(0x3000, 0x1000, 0x1000, 0x104),
        0x4000 => new(0x4000, 0x1000, 0x10000, 0x01),
        _ => null,
    };
    Check("WriteCheck accepts a writable range", WriteCheck.Range(0x1000, 8, Fake) == WriteResult.Ok);
    Check("WriteCheck rejects a range crossing into read-only", WriteCheck.Range(0x1FFC, 8, Fake) == WriteResult.NotWritable);
    Check("WriteCheck rejects a guard page", WriteCheck.Range(0x3000, 4, Fake) == WriteResult.NotWritable);
    Check("WriteCheck rejects free memory", WriteCheck.Range(0x4000, 4, Fake) == WriteResult.NotCommitted);
    Check("WriteCheck rejects null", WriteCheck.Range(0, 4, Fake) == WriteResult.BadAddress);
}

Console.WriteLine("\n=== 8. Memory write round-trip (Windows, on this process) ===");
using (var self = OperatingSystem.IsWindows() ? GameProcess.Attach(System.Diagnostics.Process.GetCurrentProcess().ProcessName) : null)
{
    if (self is null || self.Process.Id != Environment.ProcessId)
    {
        Console.WriteLine("  [SKIP] Could not attach to the test process itself.");
    }
    else
    {
        var memory = new MemoryReader(self);
        var block = Marshal.AllocHGlobal(16);
        try
        {
            Check("Write<int> succeeds", memory.Write(() => block, 1234567) == WriteResult.Ok);
            Check("Write<int> reads back", Marshal.ReadInt32(block) == 1234567);
            Check("Write refuses an unexpected value", memory.Write(() => block, 1, v => v == 0) == WriteResult.UnexpectedValue);
            var calls = 0;
            Check("Write refuses a moving address", memory.Write(() => block + 4 * calls++, 1) == WriteResult.AddressChanged);
            Check("WriteBytes succeeds", memory.WriteBytes(() => block, new byte[] { 1, 2, 3, 4 }) == WriteResult.Ok);
            Check("WriteBytes reads back", memory.Read<int>(block) == 0x04030201);
            Check("Write to null is refused", memory.Write(() => (nint)0, 1) == WriteResult.BadAddress);
        }
        finally { Marshal.FreeHGlobal(block); }
    }
}

Console.WriteLine("=== Input limiter ===");
{
    var limiter = new ActionLimiter();
    var plugins = Enumerable.Range(0, 20).Count(_ => limiter.TryPluginAction(1000));
    Check("Plugins leave the reserve free", plugins == 8);
    Check("The owner is not refused", Enumerable.Range(0, 5).All(_ => limiter.TryOwnerAction(1000)));
    Check("The limit frees up after a second", limiter.TryPluginAction(2000));
    Check("Plugins are blamed for their burst", limiter.Diagnose(2000).Cause == KickCause.Plugins);

    var clicks = new ActionLimiter();
    for (var i = 0; i < 12; i++) clicks.TryOwnerAction(1000 + i * 50);
    Check("The owner is blamed for fast clicking", clicks.Diagnose(2000) == new KickDiagnosis(KickCause.Owner, 12, 0));
    Check("Old actions blame nobody", clicks.Diagnose(20_000).Cause == KickCause.Unknown);
    clicks.StartTemporaryLimit(3000, 30_000);
    Check("The temporary limit holds the owner back", Enumerable.Range(0, 9).Count(_ => clicks.TryOwnerAction(3000)) == 5);
    Check("The temporary limit ends", Enumerable.Range(0, 9).All(_ => clicks.TryOwnerAction(34_000)));

    var path = Path.Combine(Path.GetTempPath(), "poe2overlay-client-" + Guid.NewGuid().ToString("N") + ".txt");
    const string kick = "2026/12/24 10:00:00 1 a [INFO Client 1] Abnormal disconnect: You have been kicked for performing too many actions too fast.\n";
    File.WriteAllText(path, kick);
    var watcher = new KickLogWatcher(path);
    Check("An old kick is ignored", !watcher.Poll());
    File.AppendAllText(path, "2026/12/24 10:00:01 1 a [INFO Client 1] #Someone: Abnormal disconnect: You have been kicked for performing too many actions too fast.\n");
    Check("The words in chat are ignored", !watcher.Poll());
    File.AppendAllText(path, kick);
    Check("A new kick is seen once", watcher.Poll() && !watcher.Poll());
    File.Delete(path);
}

Console.WriteLine("=== Gear change tracking ===");
{
    static ServerDataSnapshot Gear(nint weapon) => new(0, 0, new[]
    {
        new InventoryInfo((int)InventoryId.Weapon, 0, 2, 4, 0,
            new[] { new InventoryItemInfo(0, weapon, 0, 0, 1, 4, "", "", 0, 0, 0, null) })
    });
    // Addresses 1 and 3 hold the same item, 2 holds another.
    static string? Print(nint address) => address == 2 ? "wand" : "staff";
    var gearTracker = new GearTracker();
    gearTracker.Update(Gear(1), Print);
    Check("First gear state is silent", gearTracker.Update(Gear(1), Print).Count == 0);
    gearTracker.Update(Gear(3), Print);
    Check("Same item at a new address is silent", gearTracker.Update(Gear(3), Print).Count == 0);
    Check("A single new read is not reported", gearTracker.Update(Gear(2), Print).Count == 0);
    var gearChanges = gearTracker.Update(Gear(2), Print);
    Check("A confirmed swap is reported", gearChanges.Count == 1 && gearChanges[0] == new GearChange(InventoryId.Weapon, 3, 2));
}

Console.WriteLine("=== Update checks ===");
{
    var updateDir = Path.Combine(Path.GetTempPath(), "poe2overlay-updates-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Path.Combine(updateDir, "schema"));
    File.WriteAllText(Path.Combine(updateDir, "schema", "_Core.gql"), "old\r\n");
    var online = new FakeSources { Body = "old\n", Commit = "a" };
    var updateLog = new List<string>();
    var checker = new Poe2Overlay.Core.Updates.UpdateChecker(updateDir, updateLog.Add, online);
    checker.CheckAsync().GetAwaiter().GetResult();
    Check("Line endings alone are not an update", !updateLog.Any(l => l.Contains("_Core.gql differs")));
    online.Body = "new\n";
    online.Commit = "b";
    updateLog.Clear();
    checker.CheckAsync().GetAwaiter().GetResult();
    Check("A changed source is reported", updateLog.Any(l => l.Contains("_Core.gql differs")));
    Check("New upstream commits are reported", updateLog.Any(l => l.Contains("new GameOffsets commits")));
    checker.MarkUpstreamSeen();
    updateLog.Clear();
    checker.CheckAsync().GetAwaiter().GetResult();
    Check("Seen commits are not reported again", !updateLog.Any(l => l.Contains("new GameOffsets commits")));
    Directory.Delete(updateDir, true);
}

Console.WriteLine("=== Panel scale ===");
{
    Poe2Overlay.Core.Api.HudScale.Reference = new System.Numerics.Vector2(1920, 1080);
    Check("Reference size is unscaled", Poe2Overlay.Core.Api.HudScale.Ratio(new(1920, 1080)) == System.Numerics.Vector2.One);
    Check("Half size halves", Poe2Overlay.Core.Api.HudScale.Ratio(new(960, 540)) == new System.Numerics.Vector2(0.5f, 0.5f));
    Poe2Overlay.Core.Api.HudScale.Reference = default;
    Check("Unknown reference is unscaled", Poe2Overlay.Core.Api.HudScale.Ratio(new(960, 540)) == System.Numerics.Vector2.One);
}

Console.WriteLine("=== Plugin gate ===");
{
    var gatePath = Path.Combine(Path.GetTempPath(), "poe2overlay-gate-" + Guid.NewGuid().ToString("N"), "verified.txt");
    static string Print(string offsets) => Poe2Overlay.Core.Updates.PluginGate.Fingerprint(1, 2, offsets, new byte[] { 3 });
    var first = Print("a\n\"gameVersion\": \"x\"");
    Check("Stamping keeps the fingerprint", first == Print("a\r\n\"gameVersion\": \"y\""));
    var newGate = new Poe2Overlay.Core.Updates.PluginGate(true, gatePath, first);
    Check("Unverified build is locked", !newGate.IsOpen);
    newGate.MarkVerified();
    Check("Verification is remembered", new Poe2Overlay.Core.Updates.PluginGate(true, gatePath, first).IsOpen);
    Check("Changed offsets lock again", !new Poe2Overlay.Core.Updates.PluginGate(true, gatePath, Print("b")).IsOpen);
    newGate.Use(Print("b"));
    Check("Reloaded offsets lock the running gate", !newGate.IsOpen);
    newGate.Use(first);
    Check("Restored offsets open it again", newGate.IsOpen);
    Check("Disabled gate is open", new Poe2Overlay.Core.Updates.PluginGate(false, gatePath, Print("b")).IsOpen);
    Directory.Delete(Path.GetDirectoryName(gatePath)!, true);
}

Console.WriteLine($"\nRESULTS: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

sealed class SampleSettings
{
    public ToggleNode Enable { get; set; } = new(true);
    public RangeNode<int> MaxRange { get; set; } = new(10, 0, 100);
    public RangeNode<float> Scale { get; set; } = new(1.0f, 0.5f, 3.0f);
    public TextNode Label { get; set; } = new("Default");
    public ListNode Mode { get; set; } = new("Alpha") { Values = new() { "Alpha", "Beta", "Gamma" } };
}

sealed class NullCanvas : IOverlayCanvas
{
    public System.Numerics.Vector2 ScreenSize => new(1920, 1080);
    public bool SupportsImGui => false;
    public void Text(float x, float y, string text, uint colorArgb = 0xFFFFFFFF) { }
    public void Rect(float x, float y, float w, float h, uint colorArgb, bool filled = false) { }
    public void Line(float x1, float y1, float x2, float y2, uint colorArgb, float thickness = 1f) { }
    public System.Numerics.Vector2 MeasureText(string text) => System.Numerics.Vector2.Zero;
}

// Declared before the other test plugins, so loading them shows that its failure does not stop them.
sealed class FailingInitPlugin : IPlugin
{
    private string? _data;
    public string Name => "FailingInitTestPlugin";
    public void Initialize(PluginContext context) { _data = context.DataDirectory; throw new InvalidOperationException("init-boom"); }
    public void Tick() { }
    public void Render(IOverlayCanvas canvas) { }
    public void Shutdown() { if (_data is not null) File.WriteAllText(Path.Combine(_data, "failed-init-closed.txt"), ""); }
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
    public void Render(IOverlayCanvas canvas) { throw new InvalidOperationException("render-boom"); }
    public void Shutdown() { }
}

sealed class RenderFaultPlugin : IPlugin
{
    public string Name => "RenderFaultTestPlugin";
    public void Initialize(PluginContext context) { }
    public void Tick() { }
    public void Render(IOverlayCanvas canvas) { throw new InvalidOperationException("render-boom"); }
    public void Shutdown() { }
}

sealed class FakeSources : HttpMessageHandler
{
    public string Body { get; set; } = "";
    public string Commit { get; set; } = "";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
        Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(request.RequestUri!.Host == "api.github.com" ? $"[{{\"sha\":\"{Commit}\"}}]" : Body),
        });
}
