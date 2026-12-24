using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Poe2Overlay.Core.Api;

/// <summary>
/// Loads and saves a settings class as a JSON object (property name -> value). Nested properties marked with
/// <see cref="SubmenuAttribute"/> (on the property or its type) are persisted recursively as nested JSON objects.
/// Loading fills a fresh instance property by property, so defaults and ranges declared in code survive, a missing
/// property keeps its default, and a bad value only affects that one property.
/// </summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Plain settings of ported plugins may be System.Numerics types (Vector2/Vector4 are structs with public fields,
        // which would otherwise be written as {} and lose their value).
        IncludeFields = true,
    };

    public static IEnumerable<PropertyInfo> Properties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() is null);

    public static SubmenuAttribute? GetSubmenuAttribute(PropertyInfo property) =>
        property.GetCustomAttribute<SubmenuAttribute>() ?? property.PropertyType.GetCustomAttribute<SubmenuAttribute>();

    // Files are written by one background thread, so a slow disk never holds up the tick or UI thread.
    private sealed record Pending(string Path, string Json, Action<string>? Log);
    private static readonly object FileGate = new();  // held while a file is read or written
    private static readonly object QueueGate = new(); // guards the fields below; never held during file access
    private static readonly Dictionary<string, Pending> Queue = new();  // path -> newest save not yet started
    private static readonly Dictionary<string, string> Written = new(); // path -> JSON last written
    private static readonly HashSet<string> FailedSaves = new();        // report a failing path once, not on every autosave
    private static readonly HashSet<string> Blocked = new();            // could not be read: must not be overwritten
    private static Pending? _writing;
    private static Thread? _writer;

    /// <summary>
    /// Called on the writer thread after a file was written: file name, time in milliseconds, and which top-level
    /// settings differ from the previous contents.
    /// </summary>
    public static Action<string, double, string>? Saved { get; set; }

    /// <summary>
    /// Loads the file, or its .bak copy (the previous save) when the file is damaged. A damaged file is kept as
    /// .corrupt so that saving afterwards cannot destroy it. A file that is locked or cannot be opened is not damaged:
    /// defaults are returned and the file is not saved over until a later load reads it.
    /// </summary>
    public static T Load<T>(string path, Action<string>? log = null) where T : new()
    {
        Flush(); // a save of this file may still be waiting
        lock (FileGate)
        {
            lock (QueueGate) Blocked.Remove(path);
            if (!File.Exists(path))
            {
                // A replace that failed part way can leave no file under its own name, only the new and previous copies.
                // Without the .tmp file the settings were deleted on purpose, so the backup is not brought back.
                if (File.Exists(path + ".tmp"))
                    foreach (var copy in new[] { path + ".tmp", path + ".bak" })
                    {
                        if (!File.Exists(copy) || !TryRead(copy, path, out T recovered, log)) continue;
                        log?.Invoke($"[settings] recovered {Path.GetFileName(path)} from {Path.GetFileName(copy)} after an interrupted save.");
                        return recovered;
                    }
                return new T();
            }
            if (!CanOpen(path, out var problem))
            {
                lock (QueueGate) Blocked.Add(path);
                log?.Invoke($"[settings] {Path.GetFileName(path)} cannot be opened ({problem}); using defaults and leaving the file as it is.");
                return new T();
            }
            if (TryRead(path, path, out T settings, log)) return settings;

            try { File.Copy(path, path + ".corrupt", overwrite: true); } catch { /* best effort */ }

            var backup = path + ".bak";
            if (File.Exists(backup) && TryRead(backup, path, out settings, log))
            {
                try { File.Copy(backup, path, overwrite: true); } catch { /* the next save rewrites it */ }
                log?.Invoke($"[settings] restored {Path.GetFileName(path)} from its backup.");
                return settings;
            }

            log?.Invoke($"[settings] using defaults for {Path.GetFileName(path)}.");
            return new T();
        }
    }

    // Another program (an editor, antivirus, backup) can hold a file for a moment, so a few tries are made.
    private static bool CanOpen(string path, out string problem)
    {
        problem = "";
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                using var stream = File.OpenRead(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problem = ex.Message;
                Thread.Sleep(100);
            }
        }
        return false;
    }

    private static bool TryRead<T>(string file, string path, out T settings, Action<string>? log) where T : new()
    {
        settings = new T();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            ReadObject(settings!, doc.RootElement, Path.GetFileName(path), log);
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[settings] could not read {file} ({ex.Message}).");
            return false;
        }
    }

    /// <summary>
    /// Queues the settings for writing if they differ from what was last written, so it is cheap to call often.
    /// Only the conversion to JSON happens on the calling thread. Call <see cref="Flush"/> to wait for the file.
    /// </summary>
    public static void Save(object settings, string path, Action<string>? log = null)
    {
        string json;
        try { json = JsonSerializer.Serialize(WriteObject(settings), Options); }
        catch (Exception ex) { ReportFailure(path, ex, log); return; }

        lock (QueueGate)
        {
            if (Blocked.Contains(path)) return;
            var queued = Queue.TryGetValue(path, out var next) ? next.Json : _writing?.Path == path ? _writing.Json : null;
            if (queued == json) return;
            if (queued is null && Written.TryGetValue(path, out var last) && last == json && File.Exists(path)) return;

            Queue[path] = new Pending(path, json, log);
            if (_writer is null)
            {
                _writer = new Thread(WriteLoop) { IsBackground = true, Name = "Settings writer" };
                _writer.Start();
            }
            Monitor.PulseAll(QueueGate);
        }
    }

    /// <summary>Waits until every queued save has been written (or has failed). False when the time ran out.</summary>
    public static bool Flush(int timeoutMs = Timeout.Infinite)
    {
        var deadline = timeoutMs == Timeout.Infinite ? long.MaxValue : Environment.TickCount64 + timeoutMs;
        lock (QueueGate)
        {
            while (Queue.Count > 0 || _writing is not null)
            {
                var left = deadline - Environment.TickCount64;
                if (left <= 0) return false;
                Monitor.Wait(QueueGate, (int)Math.Min(left, 1000));
            }
            return true;
        }
    }

    private static void WriteLoop()
    {
        while (true)
        {
            Pending item;
            lock (QueueGate)
            {
                while (Queue.Count == 0) Monitor.Wait(QueueGate);
                item = Queue.Values.First();
                Queue.Remove(item.Path);
                _writing = item;
            }
            try { WriteWithRetry(item); }
            catch (Exception ex) { ReportFailure(item.Path, ex, item.Log); }
            finally
            {
                lock (QueueGate) { _writing = null; Monitor.PulseAll(QueueGate); }
            }
        }
    }

    // Another program can hold the file for a moment. Without a retry, the last save before exit would be lost.
    private static void WriteWithRetry(Pending item)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { Write(item); return; }
            catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    // The data goes to a temporary file, is flushed to disk and then swapped in, keeping the previous version as .bak.
    private static void Write(Pending item)
    {
        var (path, json, _) = item;
        var start = Stopwatch.GetTimestamp();
        string? previous = null;
        lock (FileGate)
        {
            if (File.Exists(path))
            {
                lock (QueueGate) Written.TryGetValue(path, out previous);
                previous ??= File.ReadAllText(path);
            }
            if (previous != json)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temp = path + ".tmp";
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
                {
                    stream.Write(System.Text.Encoding.UTF8.GetBytes(json));
                    stream.Flush(flushToDisk: true);
                }
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                else File.Move(temp, path);
            }
        }
        lock (QueueGate)
        {
            Written[path] = json;
            FailedSaves.Remove(path);
        }
        if (previous != json)
            Saved?.Invoke(Path.GetFileName(path), Stopwatch.GetElapsedTime(start).TotalMilliseconds, Changes(previous, json));
    }

    private static void ReportFailure(string path, Exception ex, Action<string>? log)
    {
        bool first;
        lock (QueueGate) first = FailedSaves.Add(path);
        if (first) log?.Invoke($"[settings] could not save {path} ({ex.Message})");
    }

    // Names only, never values.
    private static string Changes(string? before, string after)
    {
        if (before is null) return "new file";
        try
        {
            static Dictionary<string, string> Values(string json)
            {
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetRawText());
            }
            var old = Values(before);
            var now = Values(after);
            var names = old.Keys.Union(now.Keys).Where(k => old.GetValueOrDefault(k) != now.GetValueOrDefault(k)).ToList();
            return names.Count > 0 ? "changed: " + string.Join(", ", names) : "formatting only";
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return "previous file unreadable";
        }
    }

    private static void ReadObject(object target, JsonElement obj, string fileName, Action<string>? log)
    {
        var stored = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in obj.EnumerateObject()) stored[prop.Name] = prop.Value.Clone();

        foreach (var p in Properties(target.GetType()))
        {
            if (!stored.TryGetValue(p.Name, out var element)) continue;
            try
            {
                var current = p.GetValue(target);
                if (current is ISettingNode node)
                {
                    node.ReadJson(element);
                }
                else if (GetSubmenuAttribute(p) is not null && element.ValueKind == JsonValueKind.Object)
                {
                    if (current is null && p.CanWrite && p.PropertyType.GetConstructor(Type.EmptyTypes) is not null)
                    {
                        current = Activator.CreateInstance(p.PropertyType);
                        p.SetValue(target, current);
                    }
                    if (current is not null) ReadObject(current, element, fileName, log);
                }
                else if (p.CanWrite)
                {
                    p.SetValue(target, element.Deserialize(p.PropertyType, Options));
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"[settings] {fileName}: ignoring '{p.Name}' ({ex.Message})");
            }
        }
    }

    private static Dictionary<string, object?> WriteObject(object source)
    {
        var values = new Dictionary<string, object?>();
        foreach (var p in Properties(source.GetType()))
        {
            var value = p.GetValue(source);
            if (value is ISettingNode node)
            {
                if (node.Persist) values[p.Name] = node.ToJsonValue();
            }
            else if (value is not null && GetSubmenuAttribute(p) is not null)
            {
                values[p.Name] = WriteObject(value);
            }
            else if (p.CanWrite)
            {
                values[p.Name] = value;
            }
        }
        return values;
    }
}
