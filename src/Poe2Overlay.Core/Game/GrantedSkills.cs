namespace Poe2Overlay.Core.Game;

/// <summary>Where an item's granted skill comes from.</summary>
public enum GrantedSkillSource { BaseItem, UniqueMod }

/// <summary>The level of a granted skill in one weapon set (1 or 2).</summary>
public readonly record struct GrantedSkillLevel(int WeaponSet, int Level);

/// <summary>One of the character's active skill entries, reduced to what the matching needs.</summary>
public readonly record struct ActiveSkillLevel(string Name, int Level, int WeaponSet);

/// <summary>A skill an item grants. <see cref="Levels"/> is empty when the item is not equipped.</summary>
public sealed record GrantedSkill(string Name, GrantedSkillSource Source, IReadOnlyList<GrantedSkillLevel> Levels)
{
    /// <summary>"Level 8", "Level 8 (set 1), 9 (set 2)", or empty when the level is unknown.</summary>
    public string LevelText =>
        Levels.Count == 0 ? string.Empty
        : Levels.Select(l => l.Level).Distinct().Count() == 1 ? $"Level {Levels[0].Level}"
        : $"Level {string.Join(", ", Levels.Select(l => $"{l.Level} (set {l.WeaponSet})"))}";

    public override string ToString() => Levels.Count == 0 ? Name : $"{LevelText} {Name}";
}

/// <summary>A granted skill together with the gear slot of the item that grants it.</summary>
public sealed record EquippedGrantedSkill(InventoryId Slot, GrantedSkill Skill);

/// <summary>Matches the skills an item grants to the character's active skills by name.</summary>
public static class GrantedSkills
{
    private const string ModPrefix = "UniqueGrants";

    /// <summary>Letters only, lower case: "Candlemaker's Incinerate" and "CandlemakersIncinerate" give the same key.</summary>
    public static string Key(string name) => new(name.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());

    /// <summary>True for the slots whose items grant their skills: armour, jewellery and both weapon sets.</summary>
    public static bool IsGearSlot(InventoryId slot) =>
        slot is >= InventoryId.BodyArmour and <= InventoryId.Belt
            or InventoryId.WeaponSwap or InventoryId.OffhandSwap;

    /// <summary>
    /// The skills granted by an item with these base skills and mod ids. Pass the gear slot it is in, or null when it
    /// is not equipped (no levels then, and unique mod skills cannot be named). A weapon only counts in its own set.
    /// </summary>
    public static IReadOnlyList<GrantedSkill> Resolve(IEnumerable<string> baseSkillNames, IEnumerable<string> modIds,
        IReadOnlyList<ActiveSkillLevel> activeSkills, InventoryId? slot)
    {
        if (slot is { } s && !IsGearSlot(s)) slot = null;
        int? itemSet = slot switch
        {
            InventoryId.Weapon or InventoryId.Offhand => 1,
            InventoryId.WeaponSwap or InventoryId.OffhandSwap => 2,
            _ => null,
        };

        IReadOnlyList<GrantedSkillLevel> Levels(string key) => slot is null
            ? Array.Empty<GrantedSkillLevel>()
            : activeSkills.Where(a => a.Level > 0 && Matches(key, a.Name) && (itemSet is null || a.WeaponSet == itemSet))
                .Select(a => new GrantedSkillLevel(a.WeaponSet, a.Level))
                .Distinct().OrderBy(l => l.WeaponSet).ToArray();

        var result = baseSkillNames
            .Select(name => new GrantedSkill(name, GrantedSkillSource.BaseItem, Levels(Key(name))))
            .ToList();
        if (slot is null) return result;

        foreach (var key in modIds.Select(KeyFromModId))
        {
            if (key is null) continue;
            var match = activeSkills.FirstOrDefault(a => Matches(key, a.Name));
            if (match.Name is not null)
                result.Add(new GrantedSkill(match.Name, GrantedSkillSource.UniqueMod, Levels(key)));
        }
        return result;
    }

    /// <summary>True when an active skill's name belongs to the key. Minion skills carry an extra "Minion".</summary>
    public static bool Matches(string key, string skillName)
    {
        var skill = Key(skillName);
        return skill == key || skill == key + "minion";
    }

    /// <summary>Weapon set (1 or 2) of an active skill entry: the lowest bit of its id-and-equipment value.</summary>
    public static int WeaponSet(uint idAndEquipmentInfo) => (int)(idAndEquipmentInfo & 1) + 1;

    /// <summary>
    /// Key for a unique mod such as "UniqueGrantsRadianceSkill1", or null when the id does not have that form.
    /// Not every such mod grants a skill, so only use a key that matches an active skill.
    /// </summary>
    public static string? KeyFromModId(string modId)
    {
        if (!modId.StartsWith(ModPrefix, StringComparison.Ordinal)) return null;
        var name = modId[ModPrefix.Length..].TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '_');
        if (name.EndsWith("Skill", StringComparison.Ordinal)) name = name[..^"Skill".Length];
        return name.Length > 0 ? Key(name) : null;
    }
}
