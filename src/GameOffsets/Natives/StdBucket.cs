namespace GameOffsets.Natives
{
    using System;
    using System.Runtime.InteropServices;

    /// <summary>
    ///     Hash-bucket container layout used by the game for lookup tables (e.g. file roots and component arrays).
    ///     Layout: <see cref="Data"/> (<c>0x00</c>), <see cref="Index"/> (<c>0x18</c>),
    ///     <see cref="Capacity"/> (<c>0x30</c>), and <see cref="MaxLoadFactor"/> (<c>0x38</c>). Total size: <c>0x40</c>.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct StdBucket
    {
        public StdVector Data; // ComponentArrayStructure
        // The second vector occupies 0x18..0x2F. Reading its Last pointer as
        // capacity drops valid buckets and misaligns subsequent file roots.
        public StdVector Index;
        public int Capacity;
        public int PAD_0x34;
        public float MaxLoadFactor;
        public int PAD_0x3C;
    }
}
