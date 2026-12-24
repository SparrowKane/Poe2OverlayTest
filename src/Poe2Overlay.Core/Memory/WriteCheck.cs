namespace Poe2Overlay.Core.Memory;

/// <summary>Outcome of a checked write. Only <see cref="Ok"/> means the whole value was written.</summary>
public enum WriteResult
{
    Ok,
    /// <summary>The game has exited.</summary>
    NotRunning,
    /// <summary>The address resolved to null or outside user space, or nothing was to be written.</summary>
    BadAddress,
    /// <summary>The range is not (entirely) committed memory, for example because it was freed.</summary>
    NotCommitted,
    /// <summary>The range includes a read-only, no-access or guard page.</summary>
    NotWritable,
    /// <summary>The address moved between two fresh reads.</summary>
    AddressChanged,
    /// <summary>The current value could not be read.</summary>
    ReadFailed,
    /// <summary>The current value is not what the caller expected, so this is probably not the intended object.</summary>
    UnexpectedValue,
    /// <summary>Windows refused the write or wrote only part of it.</summary>
    Failed,
    /// <summary>The input limit is used up, or input is not being counted.</summary>
    Limited,
}

/// <summary>One run of pages with the same state and protection (from VirtualQueryEx).</summary>
public readonly record struct MemoryRegion(long Base, long Size, uint State, uint Protect);

public static class WriteCheck
{
    private const uint MemCommit = 0x1000;
    private const uint PageGuard = 0x100;
    private const uint Writable = 0x04 | 0x08 | 0x40 | 0x80; // read/write, write-copy, and their executable forms
    private const long MaxAddress = 0x7FFFFFFEFFFF;

    /// <summary>Checks every region that [address, address + length) touches.</summary>
    public static WriteResult Range(long address, long length, Func<long, MemoryRegion?> query)
    {
        if (address <= 0 || length <= 0 || address > MaxAddress - length) return WriteResult.BadAddress;
        var end = address + length;
        for (var at = address; at < end;)
        {
            if (query(at) is not { } region || region.State != MemCommit) return WriteResult.NotCommitted;
            if ((region.Protect & PageGuard) != 0 || (region.Protect & Writable) == 0) return WriteResult.NotWritable;
            var next = region.Base + region.Size;
            if (next <= at) return WriteResult.NotCommitted;
            at = next;
        }
        return WriteResult.Ok;
    }
}
