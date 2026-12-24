namespace Poe2Overlay.Core.Entities;

/// <summary>
/// Entities the owner has confirmed to be friendly, matched by the last part of the metadata path. They stay in the
/// entity list; monster displays leave them out. This is a list of names, not a general friendliness check.
/// </summary>
public static class KnownFriendlies
{
    private static readonly string[] Names =
    {
        "RavenousSwarmPlayerSummoned", // the Ravenous Swarm skill's swarm
    };

    public static bool Contains(string path)
    {
        var name = path.AsSpan(path.LastIndexOf('/') + 1);
        var at = name.IndexOf('@'); // "@3" is the level suffix
        if (at >= 0) name = name[..at];
        foreach (var known in Names)
            if (name.SequenceEqual(known)) return true;
        return false;
    }
}
