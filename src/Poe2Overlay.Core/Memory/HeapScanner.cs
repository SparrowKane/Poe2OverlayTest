using System.Runtime.InteropServices;

namespace Poe2Overlay.Core.Memory;

/// <summary>Read-only search of the game's heap for 8-byte values (for example a type tag).</summary>
public static class HeapScanner
{
    public static List<nint> FindQword(GameProcess game, ulong value, int maxHits = 100_000)
    {
        var hits = new List<nint>();
        var buffer = new byte[4 * 1024 * 1024];

        foreach (var (regionBase, regionSize) in game.ReadableRegions(privateOnly: true))
        {
            long offset = 0;
            while (offset < regionSize)
            {
                var chunk = (int)Math.Min(buffer.Length, regionSize - offset);
                var span = buffer.AsSpan(0, chunk);
                if (!game.TryRead(regionBase + (nint)offset, span)) { offset += chunk; continue; }

                var qwords = MemoryMarshal.Cast<byte, ulong>(buffer.AsSpan(0, chunk & ~7));
                for (var i = 0; i < qwords.Length; i++)
                {
                    if (qwords[i] != value) continue;
                    hits.Add(regionBase + (nint)(offset + i * 8L));
                    if (hits.Count >= maxHits) return hits;
                }
                offset += chunk;
            }
        }
        return hits;
    }
}
