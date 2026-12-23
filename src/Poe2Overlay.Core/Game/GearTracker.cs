namespace Poe2Overlay.Core.Game;

/// <summary>A gear slot whose item changed. An address is 0 when the slot was, or now is, empty.</summary>
public readonly record struct GearChange(InventoryId Slot, nint OldItem, nint NewItem);

/// <summary>
/// Finds gear changes between inventory snapshots. The game can give the same items new addresses (for example
/// after an area change), so a new address only counts as a change when the item's fingerprint differs too. A new
/// state is only accepted once two different snapshots agree on it.
/// </summary>
public sealed class GearTracker
{
    private Dictionary<InventoryId, (nint Address, string Print)>? _accepted;
    private Dictionary<InventoryId, nint> _last = new();
    private ServerDataSnapshot? _lastSnapshot;

    public void Reset()
    {
        _accepted = null;
        _last = new();
        _lastSnapshot = null;
    }

    /// <param name="fingerprint">Describes the item at an address independently of the address; null if unreadable.</param>
    public IReadOnlyList<GearChange> Update(ServerDataSnapshot? data, Func<nint, string?> fingerprint)
    {
        if (data is null || ReferenceEquals(data, _lastSnapshot)) return Array.Empty<GearChange>();
        _lastSnapshot = data;

        var current = new Dictionary<InventoryId, nint>();
        foreach (var inventory in data.Inventories)
        {
            var slot = (InventoryId)inventory.InventoryId;
            if (GrantedSkills.IsGearSlot(slot) && inventory.Items.Count > 0)
                current[slot] = inventory.Items[0].ItemEntityAddress;
        }

        var confirmed = Same(current, _last);
        _last = current;
        if (!confirmed) return Array.Empty<GearChange>();

        var baseline = _accepted is null; // the first state is not a change
        var previous = _accepted ?? new();
        var next = new Dictionary<InventoryId, (nint Address, string Print)>();
        var changes = new List<GearChange>();
        foreach (var slot in previous.Keys.Union(current.Keys).Order())
        {
            var had = previous.TryGetValue(slot, out var old);
            if (!current.TryGetValue(slot, out var address))
            {
                changes.Add(new GearChange(slot, old.Address, 0));
                continue;
            }
            if (had && old.Address == address)
            {
                next[slot] = old;
                continue;
            }

            var print = fingerprint(address);
            if (print is null)
            {
                if (baseline) return Array.Empty<GearChange>(); // try again with the next snapshot
                if (had) next[slot] = old;
                continue;
            }
            next[slot] = (address, print);
            if (!baseline && (!had || old.Print != print))
                changes.Add(new GearChange(slot, old.Address, address));
        }

        _accepted = next;
        return changes;
    }

    private static bool Same(Dictionary<InventoryId, nint> a, Dictionary<InventoryId, nint> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var item) && item == pair.Value);
}
