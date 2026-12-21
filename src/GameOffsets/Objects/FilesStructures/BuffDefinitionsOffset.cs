namespace GameOffsets.Objects.FilesStructures
{
    using System;
    using System.Runtime.InteropServices;

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct BuffDefinitionsOffset
    {
        [FieldOffset(0x000)] public IntPtr Name;           // Id (internal string)
        [FieldOffset(0x008)] public IntPtr Description;    // PoE2 schema v7
        [FieldOffset(0x010)] public bool Invisible;        // PoE2 schema v7
        [FieldOffset(0x011)] public bool Removable;        // PoE2 schema v7
        [FieldOffset(0x012)] public IntPtr DisplayName;    // PoE2 schema v7 (Name column)
        [FieldOffset(0x02A)] public bool CancelOnDeath;    // PoE2 schema v7
        [FieldOffset(0x02B)] public int MergeMode;         // BuffMergeModes enumrow
        [FieldOffset(0x02F)] public bool ShowCount;        // PoE2 schema v7
        [FieldOffset(0x067)] public byte BuffType;         // Low byte of BuffCategory (i32)
        [FieldOffset(0x067)] public int BuffCategory;      // PoE2 schema v7
        [FieldOffset(0x06F)] public int BuffLimit;         // PoE2 schema v7
        [FieldOffset(0x07C)] public bool IsRecovery;       // PoE2 schema v7
        [FieldOffset(0x08F)] public int UIStackMode;       // PoE2 schema v7
    }
}
