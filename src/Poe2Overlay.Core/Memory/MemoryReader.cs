using System.Runtime.CompilerServices;
using System.Text;

namespace Poe2Overlay.Core.Memory;

/// <summary>Typed helpers on top of <see cref="GameProcess"/>. All reads fail soft (default / null).</summary>
public sealed class MemoryReader
{
    private readonly GameProcess _game;
    public MemoryReader(GameProcess game) => _game = game;

    public T Read<T>(nint address) where T : unmanaged
    {
        Span<byte> buf = stackalloc byte[Unsafe.SizeOf<T>()];
        return _game.TryRead(address, buf) ? Unsafe.ReadUnaligned<T>(ref buf[0]) : default;
    }

    public nint ReadPointer(nint address) => (nint)Read<long>(address);

    /// <summary>Follow a pointer chain: base -> [base+o1] -> [..+o2] ... Returns 0 if any link is null.</summary>
    public nint FollowChain(nint start, params int[] offsets)
    {
        var current = start;
        foreach (var o in offsets)
        {
            current = ReadPointer(current + o);
            if (current == 0) return 0;
        }
        return current;
    }

    public T[] ReadArray<T>(nint address, int count) where T : unmanaged
    {
        if (count <= 0 || count > 1_000_000) return Array.Empty<T>();
        var bytes = _game.ReadBytes(address, count * Unsafe.SizeOf<T>());
        if (bytes is null) return Array.Empty<T>();
        var result = new T[count];
        Buffer.BlockCopy(bytes, 0, result, 0, bytes.Length);
        return result;
    }

    /// <summary>Reads a [begin, end) pointer pair as a contiguous array of fixed-size elements.</summary>
    public T[] ReadStdVector<T>(nint vectorAddress) where T : unmanaged
    {
        var begin = ReadPointer(vectorAddress);
        var end = ReadPointer(vectorAddress + 8);
        var size = Unsafe.SizeOf<T>();
        if (begin == 0 || end <= begin) return Array.Empty<T>();
        return ReadArray<T>(begin, (int)((end - begin) / size));
    }

    public string ReadUtf16(nint address, int maxChars = 256)
    {
        var bytes = _game.ReadBytes(address, maxChars * 2);
        if (bytes is null) return string.Empty;
        var s = Encoding.Unicode.GetString(bytes);
        var nul = s.IndexOf('\0');
        return nul >= 0 ? s[..nul] : s;
    }

    /// <summary>
    /// Reads an MSVC std::wstring at <paramref name="address"/>: a 16-byte buffer that holds either the characters
    /// (short strings) or a pointer to them, then length at +0x10 and capacity at +0x18.
    /// This is compiler layout, not a game offset, so it lives here and not in offsets.json.
    /// </summary>
    public string ReadStdWString(nint address, int maxChars = 512)
    {
        var length = Read<int>(address + 0x10);
        var capacity = Read<int>(address + 0x18);
        if (length <= 0 || length > maxChars || capacity <= 0 || capacity > maxChars * 4) return string.Empty;

        var textAddress = capacity <= 8 ? address : ReadPointer(address);
        var bytes = _game.ReadBytes(textAddress, length * 2);
        return bytes is null ? string.Empty : Encoding.Unicode.GetString(bytes);
    }

    public string ReadUtf8(nint address, int maxBytes = 256)
    {
        var bytes = _game.ReadBytes(address, maxBytes);
        if (bytes is null) return string.Empty;
        var nul = Array.IndexOf(bytes, (byte)0);
        return Encoding.UTF8.GetString(bytes, 0, nul >= 0 ? nul : bytes.Length);
    }
}
