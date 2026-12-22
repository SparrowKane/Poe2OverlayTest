namespace GameOffsets.Objects.FilesStructures
{
    using System;
    using System.Runtime.InteropServices;

    /// <summary>PoE2 schema v7 layout for <c>Mods.dat</c>.</summary>
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct ModsDatOffset
    {
        [FieldOffset(0x000)] public IntPtr IdPtr;
        [FieldOffset(0x008)] public ushort Hash16;
        [FieldOffset(0x00A)] public IntPtr ModTypeRowPtr;
        [FieldOffset(0x01A)] public int Level;
        [FieldOffset(0x05E)] public ModDomain Domain;
        [FieldOffset(0x062)] public IntPtr NamePtr;
        [FieldOffset(0x06A)] public ModGenerationType GenerationType;
        [FieldOffset(0x07E)] public int Stat1Value;
        [FieldOffset(0x086)] public int Stat2Value;
        [FieldOffset(0x08E)] public int Stat3Value;
        [FieldOffset(0x096)] public int Stat4Value;
    }
}
