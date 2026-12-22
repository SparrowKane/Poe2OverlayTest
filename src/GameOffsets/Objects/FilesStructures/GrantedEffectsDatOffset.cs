namespace GameOffsets.Objects.FilesStructures
{
    using System;
    using System.Runtime.InteropServices;

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct GrantedEffectsDatOffset
    {
        [FieldOffset(0x000)] public IntPtr Name;              // Id
        [FieldOffset(0x008)] public bool IsSupport;           // PoE2 schema v7
        [FieldOffset(0x019)] public IntPtr SupportGemLetter;  // PoE2 schema v7
        [FieldOffset(0x043)] public uint Hash32;              // PoE2 schema v7
        [FieldOffset(0x047)] public bool CannotBeSupported;   // PoE2 schema v7
        [FieldOffset(0x048)] public int LifeLeech;            // PoE2 schema v7
        [FieldOffset(0x04C)] public int CastTime;             // PoE2 schema v7
        [FieldOffset(0x050)] public IntPtr ActiveSkillRowPtr;   // PoE2 schema v7 (foreignrow -> ActiveSkills)
        [FieldOffset(0x057)] public IntPtr ActiveSkillDatPtr;   // Legacy GH2 offset (verify live if used)
        [FieldOffset(0x09C)] public int SkillId;              // PoE2 schema v7
    }
}
