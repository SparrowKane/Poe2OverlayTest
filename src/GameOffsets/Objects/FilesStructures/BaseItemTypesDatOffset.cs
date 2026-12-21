namespace GameOffsets.Objects.FilesStructures
{
    using System;
    using System.Runtime.InteropServices;

    /// <summary>PoE2 schema v7 layout for <c>BaseItemTypes.dat</c>.</summary>
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct BaseItemTypesDatOffset
    {
        [FieldOffset(0x000)] public IntPtr IdPtr;
        [FieldOffset(0x008)] public IntPtr ItemClassRowPtr;
        [FieldOffset(0x018)] public int Width;
        [FieldOffset(0x01C)] public int Height;
        [FieldOffset(0x020)] public IntPtr NamePtr;
        [FieldOffset(0x028)] public IntPtr InheritsFromPtr;
        [FieldOffset(0x030)] public int DropLevel;
        [FieldOffset(0x054)] public int SizeOnGround;
        [FieldOffset(0x078)] public ModDomain ModDomain;
        [FieldOffset(0x08C)] public uint Hash32;
        [FieldOffset(0x0A0)] public IntPtr InflectionPtr;
        [FieldOffset(0x0B8)] public bool IsCorrupted;
    }
}
