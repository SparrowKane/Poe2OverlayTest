namespace GameOffsets.Objects.FilesStructures
{
    using System;
    using System.Runtime.InteropServices;

    /// <summary>PoE2 schema v7 layout for <c>Stats.dat</c>.</summary>
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct StatsDatOffset
    {
        [FieldOffset(0x000)] public IntPtr IdPtr;
        [FieldOffset(0x008)] public bool IsPublic;
        [FieldOffset(0x009)] public bool IsLocal;
        [FieldOffset(0x00A)] public bool IsWeaponLocal;
        [FieldOffset(0x00B)] public StatSemantic Semantic;
        [FieldOffset(0x00F)] public bool IsParty;
        [FieldOffset(0x010)] public bool IsVirtual;
        [FieldOffset(0x021)] public bool IsProxied;
        [FieldOffset(0x022)] public uint Hash32;
        [FieldOffset(0x046)] public bool CannotGrantToMinion;
        [FieldOffset(0x047)] public bool IsApplyDamageFunctionStat;
        [FieldOffset(0x048)] public bool IsScalable;
        [FieldOffset(0x069)] public bool WeaponHandCheck;
    }
}
