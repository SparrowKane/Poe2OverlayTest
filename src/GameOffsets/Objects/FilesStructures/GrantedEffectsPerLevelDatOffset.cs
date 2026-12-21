namespace GameOffsets.Objects.FilesStructures
{
    using System;
    using System.Runtime.InteropServices;

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct GrantedEffectsPerLevelDatOffset
    {
        [FieldOffset(0x000)] public IntPtr GrantedEffectDatPtr;      // GrantedEffectsDatOffset (foreignrow)
        [FieldOffset(0x010)] public int Level;                       // PoE2 schema v7
        [FieldOffset(0x014)] public int CostMultiplier;              // PoE2 schema v7
        [FieldOffset(0x018)] public int StoredUses;                  // PoE2 schema v7
        [FieldOffset(0x01C)] public int Cooldown;                    // PoE2 schema v7
        [FieldOffset(0x020)] public int CooldownBypassType;          // CooldownBypassTypes enumrow
        [FieldOffset(0x024)] public int VaalSouls;                   // PoE2 schema v7
        [FieldOffset(0x028)] public int VaalStoredUses;              // PoE2 schema v7
        [FieldOffset(0x02C)] public int CooldownGroup;               // PoE2 schema v7
        [FieldOffset(0x030)] public int PvPDamageMultiplier;         // PoE2 schema v7
        [FieldOffset(0x034)] public int SoulGainPreventionDuration;  // PoE2 schema v7
        [FieldOffset(0x038)] public int AttackSpeedMultiplier;       // PoE2 schema v7
    }
}
