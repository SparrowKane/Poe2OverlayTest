using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;

namespace Poe2Overlay.Core.Plugins;

/// <summary>Snapshot of runtime diagnostics for a loaded plugin.</summary>
public sealed record PluginDiagnostics(
    string Name,
    bool IsDisabled,
    int ConsecutiveFaults,
    long TotalFaults,
    long TickCount,
    long RenderCount,
    double LastTickMs,
    double LastRenderMs,
    double MaxTickMs,
    double MaxRenderMs,
    string? LastError,
    string? LastErrorPhase);

public sealed class PluginLoader
{
    private const int MaxReportedFaults = 200; // stop reporting after this many distinct errors
    private const int MaxConsecutiveFaults = 10; // disable a plugin after this many consecutive throws

    private sealed class PluginRuntimeStats
    {
        public long TickCount;
        public long RenderCount;
        public long TotalFaults;
        public double LastTickMs;
        public double LastRenderMs;
        public double MaxTickMs;
        public double MaxRenderMs;
        public string? LastError;
        public string? LastErrorPhase;
    }

    private readonly object _lifecycleGate = new();
    private volatile List<IPlugin> _plugins = new();
    // Tick and Render hold this for reading; loading and shutdown hold it for writing, so a plugin is never
    // shut down while one of its own callbacks is still running.
    private readonly ReaderWriterLockSlim _runGate = new();
    private readonly List<AssemblyLoadContext> _loadContexts = new();
    // Counted per phase: a Tick that succeeds says nothing about a Render that keeps throwing, and the reverse.
    private readonly ConcurrentDictionary<(IPlugin Plugin, string Phase), int> _consecutiveFaults = new();
    private readonly ConcurrentDictionary<IPlugin, bool> _disabled = new();
    private readonly ConcurrentDictionary<IPlugin, PluginRuntimeStats> _stats = new();
    private readonly HashSet<string> _reportedFaults = new(); // guarded by itself: Tick and Render run on different threads
    private Action<string> _log = _ => { };

    public IReadOnlyList<IPlugin> Plugins => _plugins;

    /// <summary>Called after each Tick and Render with the plugin name, phase, time and garbage collection pause within it.</summary>
    public Action<string, string, double, double>? Timed { get; set; }

    /// <summary>Returns true if the plugin was automatically disabled due to repeated faults.</summary>
    public bool IsDisabled(IPlugin plugin) => _disabled.ContainsKey(plugin);

    /// <summary>Returns a thread-safe snapshot of runtime timings and fault counts for a plugin.</summary>
    public PluginDiagnostics GetDiagnostics(IPlugin plugin)
    {
        _stats.TryGetValue(plugin, out var stats);
        _consecutiveFaults.TryGetValue((plugin, "Tick"), out var tickFaults);
        _consecutiveFaults.TryGetValue((plugin, "Render"), out var renderFaults);
        return new PluginDiagnostics(
            Name: plugin.Name,
            IsDisabled: _disabled.ContainsKey(plugin),
            ConsecutiveFaults: Math.Max(tickFaults, renderFaults),
            TotalFaults: stats is null ? 0 : Volatile.Read(ref stats.TotalFaults),
            TickCount: stats is null ? 0 : Volatile.Read(ref stats.TickCount),
            RenderCount: stats is null ? 0 : Volatile.Read(ref stats.RenderCount),
            LastTickMs: stats is null ? 0 : Volatile.Read(ref stats.LastTickMs),
            LastRenderMs: stats is null ? 0 : Volatile.Read(ref stats.LastRenderMs),
            MaxTickMs: stats is null ? 0 : Volatile.Read(ref stats.MaxTickMs),
            MaxRenderMs: stats is null ? 0 : Volatile.Read(ref stats.MaxRenderMs),
            LastError: stats is null ? null : Volatile.Read(ref stats.LastError),
            LastErrorPhase: stats is null ? null : Volatile.Read(ref stats.LastErrorPhase));
    }

    /// <summary>Clears recorded peak (max) tick and render timings for all loaded plugins.</summary>
    public void ResetTimings()
    {
        foreach (var stats in _stats.Values)
        {
            Volatile.Write(ref stats.MaxTickMs, 0);
            Volatile.Write(ref stats.MaxRenderMs, 0);
        }
    }

    /// <summary>Re-enables a plugin that was disabled after repeated faults and clears its consecutive fault counter.</summary>
    public void ResetFaults(IPlugin plugin)
    {
        _consecutiveFaults.TryRemove((plugin, "Tick"), out _);
        _consecutiveFaults.TryRemove((plugin, "Render"), out _);
        _disabled.TryRemove(plugin, out _);
    }

    /// <summary>Re-enables all disabled plugins and clears their consecutive fault counters.</summary>
    public void ResetAllFaults()
    {
        _consecutiveFaults.Clear();
        _disabled.Clear();
    }

    /// <summary>Returns optional <see cref="IPluginMetadata"/> if the plugin implements it.</summary>
    public static IPluginMetadata? GetMetadata(IPlugin plugin) => plugin as IPluginMetadata;

    /// <summary>Builds a per-plugin context with scoped storage, notifier, and opt-in HTTP helper.</summary>
    public static PluginContext CreatePluginContext(PluginContext baseContext, string pluginName, PluginCapabilities capabilities, string? pluginDirectory = null) => new()
    {
        PluginDirectory = pluginDirectory,
        Memory = baseContext.Memory,
        Offsets = baseContext.Offsets,
        Player = baseContext.Player,
        Game = baseContext.Game,
        DataDirectory = baseContext.DataDirectory,
        Log = baseContext.Log,
        Controller = baseContext.Controller,
        Storage = new PluginStorage(baseContext.DataDirectory, pluginName),
        Notifier = baseContext.Notifier ?? new PluginNotifier(baseContext.Log),
        Http = capabilities.HasFlag(PluginCapabilities.Network) ? (baseContext.Http ?? new PluginHttpClient()) : null,
    };

    public void LoadFrom(string directory, PluginContext context) => LoadInternal(directory, context, collectible: false);

    /// <summary>
    /// Loads plugin assemblies into collectible <see cref="AssemblyLoadContext"/> instances via in-memory streams
    /// so DLLs are not locked on disk and can be unloaded/reloaded via <see cref="ReloadCollectible"/> or <see cref="ShutdownAll"/>.
    /// </summary>
    public void LoadFromCollectible(string directory, PluginContext context) => LoadInternal(directory, context, collectible: true);

    /// <summary>
    /// Atomically shuts down currently loaded plugins, unloads collectible contexts, and reloads all plugins from
    /// <paramref name="directory"/> using in-memory collectible contexts.
    /// </summary>
    public void ReloadCollectible(string directory, PluginContext context, Action? beforeUnload = null, Action? afterUnload = null)
    {
        lock (_lifecycleGate)
        {
            _log = context.Log;
            try { beforeUnload?.Invoke(); }
            catch (Exception ex) { context.Log($"[plugin] pre-reload hook failed: {ex.Message}"); }

            _runGate.EnterWriteLock();
            try
            {
                ShutdownAllUnlocked();
                lock (_reportedFaults) _reportedFaults.Clear();
                try { afterUnload?.Invoke(); }
                catch (Exception ex) { context.Log($"[plugin] post-unload hook failed: {ex.Message}"); }
                LoadInternalUnlocked(directory, context, collectible: true);
            }
            finally { _runGate.ExitWriteLock(); }
        }
    }

    private void LoadInternal(string directory, PluginContext context, bool collectible)
    {
        lock (_lifecycleGate)
        {
            _runGate.EnterWriteLock();
            try { LoadInternalUnlocked(directory, context, collectible); }
            finally { _runGate.ExitWriteLock(); }
        }
    }

    private static Assembly LoadAssemblyFromStream(AssemblyLoadContext alc, string fullPath)
    {
        using var dllStream = new MemoryStream(File.ReadAllBytes(fullPath));
        var pdbPath = Path.ChangeExtension(fullPath, ".pdb");
        if (File.Exists(pdbPath))
        {
            using var pdbStream = new MemoryStream(File.ReadAllBytes(pdbPath));
            return alc.LoadFromStream(dllStream, pdbStream);
        }
        return alc.LoadFromStream(dllStream);
    }

    private void LoadInternalUnlocked(string directory, PluginContext context, bool collectible)
    {
        _log = context.Log;
        if (!Directory.Exists(directory)) return;
        var nextPlugins = new List<IPlugin>(_plugins);
        var dllFiles = Directory.EnumerateFiles(directory, "*.dll", SearchOption.AllDirectories).ToList();

        AssemblyLoadContext? batchAlc = null;
        Dictionary<string, Assembly>? loadedInBatch = null;
        if (collectible)
        {
            var dllByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in dllFiles)
                dllByName.TryAdd(Path.GetFileNameWithoutExtension(path), Path.GetFullPath(path));

            loadedInBatch = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
            var alc = new AssemblyLoadContext($"Plugins_{Guid.NewGuid():N}", isCollectible: true);
            alc.Resolving += (loadContext, asmName) =>
            {
                if (asmName.Name is null) return null;
                if (loadedInBatch.TryGetValue(asmName.Name, out var existing))
                    return existing;
                if (!dllByName.TryGetValue(asmName.Name, out var depPath))
                    return null;
                var loaded = LoadAssemblyFromStream(loadContext, depPath);
                loadedInBatch[asmName.Name] = loaded;
                return loaded;
            };
            _loadContexts.Add(alc);
            batchAlc = alc;
        }

        foreach (var dll in dllFiles)
        {
            try
            {
                Assembly asm;
                if (collectible && batchAlc is not null && loadedInBatch is not null)
                {
                    var fullPath = Path.GetFullPath(dll);
                    var simpleName = Path.GetFileNameWithoutExtension(fullPath);
                    if (!loadedInBatch.TryGetValue(simpleName, out asm!))
                    {
                        asm = LoadAssemblyFromStream(batchAlc, fullPath);
                        loadedInBatch[simpleName] = asm;
                    }
                }
                else
                {
                    asm = Assembly.LoadFrom(dll);
                }

                foreach (var type in asm.GetTypes().Where(t => typeof(IPlugin).IsAssignableFrom(t) && !t.IsAbstract))
                    LoadPlugin(type, dll, context, nextPlugins);
            }
            catch (Exception ex)
            {
                // A type that could not be loaded hides its real cause in LoaderExceptions.
                var detail = ex is ReflectionTypeLoadException { LoaderExceptions: { Length: > 0 } inner } && inner[0] is not null
                    ? $"{ex.Message} ({inner[0]!.Message})"
                    : ex.Message;
                context.Log($"Failed to load {Path.GetFileName(dll)}: {detail}");
            }
        }
        _plugins = nextPlugins;
    }

    // Each type has its own error handling, so one plugin that fails does not hide the others in the same DLL.
    private static void LoadPlugin(Type type, string dll, PluginContext context, List<IPlugin> loaded)
    {
        IPlugin? plugin = null;
        try
        {
            plugin = (IPlugin)Activator.CreateInstance(type)!;
            var caps = (plugin as IPluginMetadata)?.Capabilities ?? PluginCapabilities.None;
            var pluginContext = CreatePluginContext(context, plugin.Name, caps,
                Path.GetDirectoryName(Path.GetFullPath(dll)));
            plugin.Initialize(pluginContext);
            loaded.Add(plugin);
            var meta = plugin is IPluginMetadata m ? $" v{m.Version} [{m.ApiKind}] caps={m.Capabilities}" : "";
            context.Log($"Loaded plugin: {plugin.Name}{meta}");
        }
        catch (Exception ex)
        {
            var cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
            context.Log($"Failed to load {type.Name} from {Path.GetFileName(dll)}: {cause.Message}");
            // It may have subscribed to events or started work before it failed.
            try { plugin?.Shutdown(); }
            catch (Exception closing) { context.Log($"[plugin] {type.Name} also failed to close: {closing.Message}"); }
        }
    }

    // A faulty plugin is skipped for that call and the others keep running, but the fault is no longer silent:
    // it is logged once per plugin, phase and message (Tick and Render run many times a second).
    // After MaxConsecutiveFaults throws in a row from Tick or from Render, the plugin is disabled until ResetFaults is called.
    public void Tick()
    {
        _runGate.EnterReadLock();
        try
        {
            foreach (var p in _plugins)
            {
                if (_disabled.ContainsKey(p)) continue;
                var stats = _stats.GetOrAdd(p, static _ => new PluginRuntimeStats());
                var gcStart = GC.GetTotalPauseDuration();
                var start = Stopwatch.GetTimestamp();
                try
                {
                    p.Tick();
                    _consecutiveFaults.TryRemove((p, "Tick"), out _);
                }
                catch (Exception ex) { ReportFault(p, "Tick", ex); }
                finally
                {
                    var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    Interlocked.Increment(ref stats.TickCount);
                    Volatile.Write(ref stats.LastTickMs, elapsed);
                    UpdateMax(ref stats.MaxTickMs, elapsed);
                    Timed?.Invoke(p.Name, "Tick", elapsed, (GC.GetTotalPauseDuration() - gcStart).TotalMilliseconds);
                }
            }
        }
        finally { _runGate.ExitReadLock(); }
    }

    public void Render(IOverlayCanvas canvas)
    {
        _runGate.EnterReadLock();
        try
        {
            foreach (var p in _plugins)
            {
                if (_disabled.ContainsKey(p)) continue;
                var stats = _stats.GetOrAdd(p, static _ => new PluginRuntimeStats());
                var gcStart = GC.GetTotalPauseDuration();
                var start = Stopwatch.GetTimestamp();
                try
                {
                    p.Render(canvas);
                    _consecutiveFaults.TryRemove((p, "Render"), out _);
                }
                catch (Exception ex) { ReportFault(p, "Render", ex); }
                finally
                {
                    var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    Interlocked.Increment(ref stats.RenderCount);
                    Volatile.Write(ref stats.LastRenderMs, elapsed);
                    UpdateMax(ref stats.MaxRenderMs, elapsed);
                    Timed?.Invoke(p.Name, "Render", elapsed, (GC.GetTotalPauseDuration() - gcStart).TotalMilliseconds);
                }
            }
        }
        finally { _runGate.ExitReadLock(); }
    }

    private static void UpdateMax(ref double target, double value)
    {
        double current;
        do
        {
            current = Volatile.Read(ref target);
            if (value <= current) return;
        }
        while (Interlocked.CompareExchange(ref target, value, current) != current);
    }

    public void ShutdownAll()
    {
        lock (_lifecycleGate)
        {
            _runGate.EnterWriteLock();
            try { ShutdownAllUnlocked(); }
            finally { _runGate.ExitWriteLock(); }
        }
    }

    private void ShutdownAllUnlocked()
    {
        var current = _plugins;
        _plugins = new List<IPlugin>();
        foreach (var p in current)
            try { p.Shutdown(); } catch (Exception ex) { ReportFault(p, "Shutdown", ex); }
        _consecutiveFaults.Clear();
        _disabled.Clear();
        _stats.Clear();
        foreach (var alc in _loadContexts)
        {
            try { alc.Unload(); } catch { /* ignore unload errors */ }
        }
        _loadContexts.Clear();
    }

    private void ReportFault(IPlugin plugin, string phase, Exception ex)
    {
        var message = $"{ex.GetType().Name}: {ex.Message}";
        var stats = _stats.GetOrAdd(plugin, static _ => new PluginRuntimeStats());
        Interlocked.Increment(ref stats.TotalFaults);
        Volatile.Write(ref stats.LastError, message);
        Volatile.Write(ref stats.LastErrorPhase, phase);

        var count = _consecutiveFaults.AddOrUpdate((plugin, phase), 1, static (_, c) => c + 1);
        if (count >= MaxConsecutiveFaults && _disabled.TryAdd(plugin, true))
            _log($"[plugin] {plugin.Name} disabled after {count} consecutive faults (last in {phase}).");

        var frame = ex.StackTrace?.Split('\n', 2)[0].Trim();
        var key = $"{plugin.Name}|{phase}|{message}|{frame}";

        bool report, last;
        lock (_reportedFaults)
        {
            if (_reportedFaults.Count >= MaxReportedFaults) return;
            report = _reportedFaults.Add(key);
            last = report && _reportedFaults.Count == MaxReportedFaults;
        }
        if (!report) return;

        _log($"[plugin] {plugin.Name} threw in {phase}: {message}" + (string.IsNullOrEmpty(frame) ? "" : $"  ({frame})"));
        if (last) _log("[plugin] too many distinct plugin errors; no further ones will be reported.");
    }
}
