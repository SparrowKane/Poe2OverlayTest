namespace GameOffsets.Objects.FilesStructures
{
    using System;
    using System.Runtime.InteropServices;

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct WorldAreaDatOffsets
    {
        [FieldOffset(0x000)] public IntPtr IdPtr;
        [FieldOffset(0x008)] public IntPtr NamePtr;
        [FieldOffset(0x010)] public int Act;
        [FieldOffset(0x014)] public bool IsTown;
        [FieldOffset(0x015)] public bool HasWaypoint;
        // Additional fields from PoE2 schema v7 (WorldAreas):
        [FieldOffset(0x026)] public int AreaLevel;
        [FieldOffset(0x02A)] public ushort Hash16;
        [FieldOffset(0x0DC)] public bool IsMapArea;
        [FieldOffset(0x122)] public int MaxLevel;
    }
}