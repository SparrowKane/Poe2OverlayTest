using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AreaMap;

/// <summary>
/// Places named in data/targets.json (Radar's format), found by the file names of the area's tiles, so they are known
/// across the whole map from the start. Entries that need room names or entities are skipped.
/// </summary>
internal static class Targets
{
    private const float ClusterRange = 70; // grid cells; about three tiles

    public static (Vector2 Grid, string Name)[] Find(string file, string areaId, IReadOnlyDictionary<string, List<Vector2>> tiles)
    {
        var found = new List<(Vector2, string)>();
        var options = new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
        using var json = JsonDocument.Parse(File.ReadAllText(file), options);
        foreach (var area in json.RootElement.EnumerateObject())
        {
            if (!Like(area.Name).IsMatch(areaId)) continue;
            foreach (var target in area.Value.EnumerateArray())
            {
                if (Text(target, "TargetType") == "Entity") continue;
                var choices = new List<JsonElement> { target };
                if (target.TryGetProperty("Alternatives", out var more) && more.ValueKind == JsonValueKind.Array)
                    choices.AddRange(more.EnumerateArray());

                foreach (var choice in choices)
                {
                    var pattern = Text(choice, "Name");
                    if (pattern.Length == 0 || choice.TryGetProperty("Rooms", out var rooms) && rooms.ValueKind == JsonValueKind.Array) continue;
                    var match = Like(pattern);
                    var cells = tiles.Where(t => match.IsMatch(t.Key) || match.IsMatch(Path.GetFileNameWithoutExtension(t.Key)))
                        .SelectMany(t => t.Value).ToList();
                    if (cells.Count == 0) continue;

                    var expected = choice.TryGetProperty("ExpectedCount", out var n) && n.TryGetInt32(out var count) ? count : 1;
                    var name = Text(target, "DisplayName");
                    if (name.Length == 0) name = Text(target, "Name");
                    foreach (var place in Cluster(cells).OrderByDescending(c => c.Count).Take(Math.Max(1, expected)))
                        found.Add((place.Aggregate(Vector2.Zero, (sum, p) => sum + p) / place.Count, name));
                    break;
                }
            }
        }
        return found.ToArray();
    }

    private static List<List<Vector2>> Cluster(List<Vector2> cells)
    {
        var clusters = new List<List<Vector2>>();
        foreach (var cell in cells)
        {
            var near = clusters.FirstOrDefault(c => c.Any(p => Vector2.Distance(p, cell) <= ClusterRange));
            if (near is null) clusters.Add(new() { cell });
            else near.Add(cell);
        }
        return clusters;
    }

    private static string Text(JsonElement e, string property) =>
        e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static Regex Like(string pattern) =>
        new("^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase);
}
