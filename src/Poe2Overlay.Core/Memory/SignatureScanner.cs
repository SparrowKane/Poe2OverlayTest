namespace Poe2Overlay.Core.Memory;

/// <summary>
/// Scans the main module for IDA-style patterns, e.g. "48 8B 05 ?? ?? ?? ?? 48 85 C0".
/// </summary>
public sealed class SignatureScanner
{
    private readonly GameProcess _game;
    private byte[]? _image;

    public SignatureScanner(GameProcess game) => _game = game;

    public sealed record Pattern(byte[] Bytes, bool[] Mask)
    {
        public int Length => Bytes.Length;

        public static Pattern Parse(string text)
        {
            var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var bytes = new byte[tokens.Length];
            var mask = new bool[tokens.Length];
            for (var i = 0; i < tokens.Length; i++)
            {
                if (tokens[i] is "?" or "??") continue;
                bytes[i] = Convert.ToByte(tokens[i], 16);
                mask[i] = true;
            }
            return new Pattern(bytes, mask);
        }
    }

    private bool EnsureImage()
    {
        _image ??= _game.ReadBytes(_game.BaseAddress, _game.ModuleSize);
        return _image is not null;
    }

    /// <summary>Returns the module-relative offset of the first match, or null.</summary>
    public int? Find(string pattern)
    {
        if (!EnsureImage()) return null;
        var p = Pattern.Parse(pattern);
        return Search(_image!, p);
    }

    /// <summary>
    /// Finds a pattern, then resolves a RIP-relative operand.
    /// <paramref name="operandOffset"/> is where the 4-byte displacement sits inside the match;
    /// <paramref name="instructionLength"/> is the full instruction length from the match start.
    /// Returns an absolute address in the target process.
    /// </summary>
    public nint? FindRipRelative(string pattern, int operandOffset, int instructionLength)
    {
        var hit = Find(pattern);
        if (hit is null) return null;
        var disp = BitConverter.ToInt32(_image!, hit.Value + operandOffset);
        return _game.BaseAddress + hit.Value + instructionLength + disp;
    }

    private static int? Search(byte[] data, Pattern p)
    {
        var last = data.Length - p.Length;
        for (var i = 0; i <= last; i++)
        {
            var ok = true;
            for (var j = 0; j < p.Length; j++)
            {
                if (p.Mask[j] && data[i + j] != p.Bytes[j]) { ok = false; break; }
            }
            if (ok) return i;
        }
        return null;
    }
}
