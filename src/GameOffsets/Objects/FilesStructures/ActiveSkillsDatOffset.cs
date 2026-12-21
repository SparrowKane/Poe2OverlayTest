namespace GameOffsets.Objects.FilesStructures
{
    using System;
    using System.Runtime.InteropServices;

    /// <summary>PoE2 schema v7 layout for <c>ActiveSkills.dat</c>.</summary>
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct ActiveSkillsDatOffset
    {
        [FieldOffset(0x000)] public IntPtr IdPtr;
        [FieldOffset(0x008)] public IntPtr DisplayedNamePtr;
        [FieldOffset(0x010)] public IntPtr DescriptionPtr;
        [FieldOffset(0x028)] public IntPtr IconDdsFilePtr;
        [FieldOffset(0x061)] public IntPtr GrantedEffectIdPtr;
        [FieldOffset(0x06A)] public int SkillTotemId;
        [FieldOffset(0x06E)] public bool IsManuallyCasted;
        [FieldOffset(0x0A0)] public bool IsGem;
    }
}
