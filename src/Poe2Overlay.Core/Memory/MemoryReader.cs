using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Poe2Overlay.Core.Memory;

/// <summary>
/// Typed read and write helpers on top of <see cref="GameProcess"/> (the name predates writing, and is kept so
/// existing plugins still build). Reads fail soft (default / null) and writes return a <see cref="WriteResult"/>.
/// </summary>
public sealed class MemoryReader
{
    private readonly GameProcess _game;
    public MemoryReader(GameProcess game) => _game = game;

    private Func<bool>? _writeGate;

    /// <summary>Makes every write ask first, so it counts towards the input limit. Can be set once.</summary>
    public void SetWriteGate(Func<bool> gate)
    {
        if (_writeGate is not null) throw new InvalidOperationException("The write gate is already set.");
        _writeGate = gate;
    }

    public T Read<T>(nint address) where T : unmanaged
    {
        Span<byte> buf = stackalloc byte[Unsafe.SizeOf<T>()];
        return _game.TryRead(address, buf) ? Unsafe.ReadUnaligned<T>(ref buf[0]) : default;
    }

    /// <summary>
    /// Writes one value. <paramref name="resolve"/> must follow the game's pointers to the address each time it is
    /// called (not return a stored one); it is called twice, just before the write, and both answers must match.
    /// Pass <paramref name="expect"/> to also require a plausible current value. These checks lower the risk of a
    /// crash but cannot remove it: the game keeps running and can change the memory just after they pass, and a
    /// writable address can still be the wrong one.
    /// </summary>
    public WriteResult Write<T>(Func<nint> resolve, T value, Func<T, bool>? expect = null) where T : unmanaged
    {
        var address = resolve();
        if (address == 0) return WriteResult.BadAddress;
        if (expect is not null)
        {
            Span<byte> current = stackalloc byte[Unsafe.SizeOf<T>()];
            if (!_game.TryRead(address, current)) return WriteResult.ReadFailed;
            if (!expect(Unsafe.ReadUnaligned<T>(ref current[0]))) return WriteResult.UnexpectedValue;
        }
        if (resolve() != address) return WriteResult.AddressChanged;
        if (_writeGate?.Invoke() == false) return WriteResult.Limited;
        return _game.TryWrite(address, MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value)));
    }

    /// <summary>Writes a raw block, with the same fresh address lookup and page checks as <see cref="Write{T}"/>.</summary>
    public WriteResult WriteBytes(Func<nint> resolve, ReadOnlySpan<byte> bytes)
    {
        var address = resolve();
        if (address == 0) return WriteResult.BadAddress;
        if (resolve() != address) return WriteResult.AddressChanged;
        if (_writeGate?.Invoke() == false) return WriteResult.Limited;
        return _game.TryWrite(address, bytes);
    }

    /// <summary>Game window size in pixels (see <see cref="GameProcess.GetWindowSize"/>), or null while there is no window.</summary>
    public Vector2? GetWindowSize() => _game.GetWindowSize() is { } size ? new Vector2(size.Width, size.Height) : null;

    /// <summary>True when the address lies inside the game's main module (code and read-only data such as vtables).</summary>
    public bool IsInMainModule(nint address) => address >= _game.BaseAddress && address < _game.BaseAddress + _game.ModuleSize;

    /// <summary>A raw block of any size, or null if it cannot all be read.</summary>
    public byte[]? ReadBytes(nint address, int length) => length > 0 ? _game.ReadBytes(address, length) : null;

    /// <summary>Fills the whole buffer from memory in one call; false if any of it cannot be read.</summary>
    public bool TryReadInto(nint address, Span<byte> destination) => _game.TryRead(address, destination);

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
        return FromBytes<T>(bytes);
    }

    // Not Buffer.BlockCopy: that only accepts primitive element types and throws for structs.
    internal static T[] FromBytes<T>(byte[] bytes) where T : unmanaged =>
        MemoryMarshal.Cast<byte, T>(bytes).ToArray();

    /// <summary>
    /// Reads a [begin, end) pointer pair as a contiguous array of fixed-size elements.
    /// At most <paramref name="maxCount"/> + 1 elements are read, so a stale offset cannot cause a huge read. A result
    /// longer than <paramref name="maxCount"/> therefore means "too many": callers should treat it as implausible.
    /// </summary>
    public T[] ReadStdVector<T>(nint vectorAddress, int maxCount = 1_000_000) where T : unmanaged
    {
        var (begin, end) = Read<PointerPair>(vectorAddress);
        var size = Unsafe.SizeOf<T>();
        if (begin == 0 || end <= begin) return Array.Empty<T>();
        var count = (long)(end - begin) / size;
        var toRead = (int)Math.Min(count, (long)Math.Max(maxCount, 0) + 1);
        return ReadArray<T>(begin, toRead);
    }

    /// <summary>
    /// Reads bytes for a string. If the full-length read fails, the string may sit at the end of a readable page,
    /// so retry with just the bytes up to the next 4 KB boundary. The caller still has to find a terminator in them.
    /// </summary>
    private byte[]? ReadStringBytes(nint address, int maxBytes)
    {
        var bytes = _game.ReadBytes(address, maxBytes);
        if (bytes is not null) return bytes;

        var toPageEnd = 0x1000 - (int)(address & 0xFFF);
        return toPageEnd < maxBytes ? _game.ReadBytes(address, toPageEnd) : null;
    }

    public string ReadUtf16(nint address, int maxChars = 256)
    {
        var bytes = ReadStringBytes(address, maxChars * 2);
        if (bytes is null) return string.Empty;
        var s = Encoding.Unicode.GetString(bytes);
        var nul = s.IndexOf('\0');
        if (nul >= 0) return s[..nul];
        // No terminator: only trust a full-length read. A short (end-of-page) read could be cut off mid-string.
        return bytes.Length == maxChars * 2 ? s : string.Empty;
    }

    /// <summary>
    /// Reads an MSVC std::wstring at <paramref name="address"/>: a 16-byte buffer that holds either the characters
    /// (short strings) or a pointer to them, then length at +0x10 and capacity at +0x18.
    /// This is compiler layout, not a game offset, so it lives here and not in offsets.json.
    /// </summary>
    public string ReadStdWString(nint address, int maxChars = 512)
    {
        var header = Read<WStringHeader>(address); // one call for the pointer, length and capacity
        var length = header.Length;
        var capacity = header.Capacity;
        if (length <= 0 || length > maxChars || capacity <= 0 || capacity > maxChars * 4) return string.Empty;

        var textAddress = capacity <= 8 ? address : (nint)header.Pointer;
        var bytes = _game.ReadBytes(textAddress, length * 2);
        return bytes is null ? string.Empty : Encoding.Unicode.GetString(bytes);
    }

    private readonly record struct PointerPair(nint Begin, nint End);

    [StructLayout(LayoutKind.Explicit, Size = 0x20)]
    private struct WStringHeader
    {
        [FieldOffset(0x00)] public long Pointer;
        [FieldOffset(0x10)] public int Length;
        [FieldOffset(0x18)] public int Capacity;
    }

    public string ReadUtf8(nint address, int maxBytes = 256)
    {
        var bytes = ReadStringBytes(address, maxBytes);
        if (bytes is null) return string.Empty;
        var nul = Array.IndexOf(bytes, (byte)0);
        if (nul >= 0) return Encoding.UTF8.GetString(bytes, 0, nul);
        // No terminator: only trust a full-length read (see ReadUtf16).
        return bytes.Length == maxBytes ? Encoding.UTF8.GetString(bytes) : string.Empty;
    }
}
