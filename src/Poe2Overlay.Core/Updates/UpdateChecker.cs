using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace Poe2Overlay.Core.Updates;

/// <summary>
/// Reports when a downloaded reference file differs from its online source, or when a GameHelper repository has new
/// GameOffsets commits. It only notifies: nothing is downloaded into the project or changed, apart from its own cache.
/// </summary>
public sealed class UpdateChecker
{
    private const string RePoE = "https://repoe-fork.github.io/poe2/";
    private static readonly (string File, string Url, string Script, bool Required)[] Sources =
    {
        ("repoe/world_areas.json", RePoE + "world_areas.json", "update-repoe.ps1", true),
        ("repoe/base_items.json", RePoE + "base_items.json", "update-repoe.ps1", true),
        ("repoe/buffs.json", RePoE + "buffs.json", "update-repoe.ps1", true),
        ("repoe/mods.json", RePoE + "mods.json", "update-repoe.ps1", false),
        ("repoe/stats.json", RePoE + "stats.json", "update-repoe.ps1", false),
        ("schema/_Core.gql", "https://raw.githubusercontent.com/poe-tool-dev/dat-schema/refs/heads/main/dat-schema/poe2/_Core.gql", "update-dat-schema.ps1", true),
    };
    private static readonly string[] Repositories = { "Gordin/GameHelper2", "MordWraith/Gamehelper" };

    private sealed record Entry(string? ETag, string? LocalHash, bool Outdated);
    private sealed class Cache
    {
        public Dictionary<string, Entry> Files { get; set; } = new();
        public Dictionary<string, string> SeenCommits { get; set; } = new();
    }

    private readonly string _dataDirectory;
    private readonly string _cachePath;
    private readonly Action<string> _log;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, string> _latestCommits = new();
    private volatile int _pending;

    public UpdateChecker(string dataDirectory, Action<string> log, HttpMessageHandler? handler = null)
    {
        _dataDirectory = dataDirectory;
        _cachePath = Path.Combine(dataDirectory, "update-check.json");
        _log = log;
        _http = new HttpClient(handler ?? new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Poe2Overlay");
    }

    /// <summary>How many things the last check found to act on.</summary>
    public int PendingCount => _pending;

    public async Task CheckAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var cache = Load();
            var scripts = new SortedSet<string>();
            var failed = 0;
            var pending = 0;

            foreach (var source in Sources)
            {
                var path = Path.Combine(_dataDirectory, source.File);
                if (!File.Exists(path))
                {
                    if (source.Required) { _log($"[updates] data/{source.File} has not been downloaded."); scripts.Add(source.Script); }
                    continue;
                }
                try
                {
                    if (await IsOutdatedAsync(source.File, source.Url, path, cache).ConfigureAwait(false))
                    {
                        _log($"[updates] data/{source.File} differs from the online copy.");
                        scripts.Add(source.Script);
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { failed++; }
            }
            foreach (var script in scripts) { _log($"[updates] Run scripts/{script}, then restart the Host."); pending++; }

            foreach (var repo in Repositories)
            {
                try
                {
                    var latest = await LatestCommitAsync(repo).ConfigureAwait(false);
                    if (latest is null) { failed++; continue; }
                    _latestCommits[repo] = latest;
                    if (!cache.SeenCommits.TryGetValue(repo, out var seen)) cache.SeenCommits[repo] = latest;
                    else if (seen != latest)
                    {
                        _log($"[updates] {repo} has new GameOffsets commits. Run scripts/compare-offsets.ps1, then type 'updates seen'.");
                        pending++;
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { failed++; }
            }

            _pending = pending;
            Save(cache);
            if (failed > 0) _log($"[updates] {failed} online check(s) could not be completed.");
            else if (pending == 0) _log("[updates] Everything checked is up to date.");
        }
        finally { _gate.Release(); }
    }

    /// <summary>Accepts the newest GameOffsets commits found, so they are no longer reported.</summary>
    public void MarkUpstreamSeen()
    {
        _gate.Wait();
        try
        {
            var cache = Load();
            foreach (var (repo, sha) in _latestCommits) cache.SeenCommits[repo] = sha;
            Save(cache);
        }
        finally { _gate.Release(); }
    }

    private async Task<bool> IsOutdatedAsync(string key, string url, string path, Cache cache)
    {
        var localHash = Hash(await File.ReadAllBytesAsync(path).ConfigureAwait(false));
        cache.Files.TryGetValue(key, out var entry);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        // The stored ETag only says something about the local file it was compared with.
        if (entry?.ETag is { } etag && entry.LocalHash == localHash) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using var response = await _http.SendAsync(request).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotModified && entry is not null) return entry.Outdated;
        response.EnsureSuccessStatusCode();
        var outdated = Hash(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false)) != localHash;
        cache.Files[key] = new Entry(response.Headers.ETag?.ToString(), localHash, outdated);
        return outdated;
    }

    private async Task<string?> LatestCommitAsync(string repo)
    {
        var json = await _http.GetStringAsync($"https://api.github.com/repos/{repo}/commits?path=GameOffsets&per_page=1").ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0 ? root[0].GetProperty("sha").GetString() : null;
    }

    // Carriage returns are ignored so a line-ending conversion (for example by git) is not reported as an update.
    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data.Where(b => b != '\r').ToArray()));

    private Cache Load()
    {
        try { return File.Exists(_cachePath) ? JsonSerializer.Deserialize<Cache>(File.ReadAllText(_cachePath)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException) { return new(); }
    }

    private void Save(Cache cache)
    {
        try
        {
            Directory.CreateDirectory(_dataDirectory);
            File.WriteAllText(_cachePath, JsonSerializer.Serialize(cache));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log($"[updates] could not save the cache: {ex.Message}"); }
    }
}
