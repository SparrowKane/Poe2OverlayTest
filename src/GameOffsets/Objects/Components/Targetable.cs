namespace GameOffsets.Objects.Components
{
    using System.Runtime.InteropServices;

    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    public struct TargetableOffsets
    {
        // Offsets are resolved from checking accesses to IsHighlightable (0x6A).
        // First check in the game routine is Entity -> IsValid (> 0).
        // Re-verify these field offsets against a live client after major patches.
        [FieldOffset(0x00)] public ComponentHeader Header;
        [FieldOffset(0x69)] public bool IsTargetable; // 1 -> True
        [FieldOffset(0x6A)] public bool IsHighlightable; // Non-Highlightable things can be targetted.
        [FieldOffset(0x6B)] public bool IsTargettedByPlayer;
        [FieldOffset(0x6E)] public bool MeetsQuestState; // 4 -> true
        [FieldOffset(0x6F)] public bool AdditionalTargetingCondition;
        [FieldOffset(0x72)] public bool NeedsTrue; // 3 -> True
        [FieldOffset(0x73)] public bool HiddenfromPlayer; // 2 -> False
        [FieldOffset(0x74)] public bool NeedsFalse; // 5 -> False
    }
}
