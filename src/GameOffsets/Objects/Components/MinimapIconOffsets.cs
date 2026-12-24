namespace GameOffsets.Objects.Components
{
    using System;
    using System.Runtime.InteropServices;

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct MinimapIconOffsets
    {
        // MinimapIcons.dat row; its first field points to the icon's name (layout from GameHelper2).
        [FieldOffset(0x20)] public IntPtr IconRowPtr;
    }
}
