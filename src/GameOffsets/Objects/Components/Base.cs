namespace GameOffsets.Objects.Components
{
    using System;
    using System.Runtime.InteropServices;

    /// <summary>
    ///     Native layout of the <c>Base</c> component (present on item entities).
    ///     It carries the item's BASE TYPE, including the rendered, localized display
    ///     name (e.g. "Greater Orb of Augmentation") and the internal BaseItemTypes row.
    /// </summary>
    /// <remarks>
    ///     Recovered from the POE2Radar project and validated live on 2026-06-20 against a
    ///     dropped Greater Orb of Augmentation:
    ///     <list type="bullet">
    ///         <item><c>+0x10</c> → a row whose <c>+0x30</c> is a pointer to the UTF-16 display name.</item>
    ///         <item>The name row's <c>+0x50</c> → the BaseItemTypes row (see <see cref="BaseItemTypesLinkOffset" />).</item>
    ///     </list>
    ///     The display name is the price-lookup key for NON-unique items (currency / runes /
    ///     essences / …) whose shared .dds art can't disambiguate across tiers.
    /// </remarks>
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct BaseOffsets
    {
        [FieldOffset(0x0000)] public ComponentHeader Header;

        // → name row; (name row + DisplayNameOffset) is a pointer to the UTF-16 display name.
        [FieldOffset(0x0010)] public IntPtr DisplayNameRowPtr;

        // Not the BaseItemTypes row (see BaseItemTypesLinkOffset): it has a short id. Nothing reads it now.
        [FieldOffset(0x0018)] public IntPtr BaseItemTypesRowPtr;

        /// <summary>Offset within <see cref="DisplayNameRowPtr" />'s row of the UTF-16 display-name pointer.</summary>
        public const int DisplayNameOffset = 0x30;

        /// <summary>
        ///     Offset within <see cref="DisplayNameRowPtr" />'s row of the pointer to the BaseItemTypes.dat row.
        ///     Found with the <c>baseprobe</c> console command on 2026-12-22 (a staff and a body armour). The row
        ///     behind <see cref="BaseItemTypesRowPtr" /> has a short id and is not BaseItemTypes, despite its name.
        /// </summary>
        public const int BaseItemTypesLinkOffset = 0x50;
    }
}
