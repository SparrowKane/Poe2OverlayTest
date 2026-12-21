using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;

namespace Poe2Overlay.Core.Plugins;

public sealed class PluginLoader
{
    private const int MaxReportedFaults = 200; // stop reporting after this many distinct errors
    private const int MaxConsecutiveFaults = 10; // disable a plugin after this many consecutive throws

    private readonly List<IPlugin> _plugins = new();
    private readonly List<AssemblyLoadContext> _loadContexts = new();
    private readonly ConcurrentDictionary<IPlugin, int> _consecutiveFaults = new();
    private readonly ConcurrentDictionary<IPlugin, bool> _disabled = new();
    private readonly HashSet<string> _reportedFaults = new(); // guarded by itself: Tick and Render run on different threads
    private Action<string> _log = _ => { };

    public IReadOnlyList<IPlugin> Plugins => _plugins;

    /// <summary>Returns true if the plugin was automatically disabled due to repeated faults.</summary>
    public bool IsDisabled(IPlugin plugin) => _disabled.ContainsKey(plugin);

    /// <summary>Re-enables a plugin that was disabled after repeated faults and clears its fault counter.</summary>
    public void ResetFaults(IPlugin plugin)
    {
        _consecutiveFaults.TryRemove(plugin, out _);
        _disabled.TryRemove(plugin, out _);
    }

    /// <summary>Returns optional <see cref="IPluginMetadata"/> if the plugin implements it.</summary>
    public static IPluginMetadata? GetMetadata(IPlugin plugin) => plugin as IPluginMetadata;

    /// <summary>Builds a per-plugin context with scoped storage, notifier, and opt-in HTTP helper.</summary>
    public static PluginContext CreatePluginContext(PluginContext baseContext, string pluginName, PluginCapabilities capabilities) => new()
    {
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
    /// Loads plugin assemblies into collectible <see cref="AssemblyLoadContext"/> instances so they can be
    /// unloaded cleanly via <see cref="ShutdownAll"/> for future hot-reload workflows.
    /// </summary>
    public void LoadFromCollectible(string directory, PluginContext context) => LoadInternal(directory, context, collectible: true);

    private void LoadInternal(string directory, PluginContext context, bool collectible)
    {
        _log = context.Log;
        if (!Directory.Exists(directory)) return;
        foreach (var dll in Directory.EnumerateFiles(directory, "*.dll", SearchOption.AllDirectories))
        {
            try
            {
                Assembly asm;
                if (collectible)
                {
                    var alc = new AssemblyLoadContext($"Plugin_{Path.GetFileNameWithoutExtension(dll)}", isCollectible: true);
                    _loadContexts.Add(alc);
                    asm = alc.LoadFromAssemblyPath(Path.GetFullPath(dll));
                }
                else
                {
                    asm = Assembly.LoadFrom(dll);
                }

                foreach (var type in asm.GetTypes().Where(t => typeof(IPlugin).IsAssignableFrom(t) && !t.IsAbstract))
                {
                    var plugin = (IPlugin)Activator.CreateInstance(type)!;
                    var caps = (plugin as IPluginMetadata)?.Capabilities ?? PluginCapabilities.None;
                    var pluginContext = CreatePluginContext(context, plugin.Name, caps);
                    plugin.Initialize(pluginContext);
                    _plugins.Add(plugin);
                    var meta = plugin is IPluginMetadata m ? $" v{m.Version} [{m.ApiKind}] caps={m.Capabilities}" : "";
                    context.Log($"Loaded plugin: {plugin.Name}{meta}");
                }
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
    }

    // A faulty plugin is skipped for that call and the others keep running, but the fault is no longer silent:
    // it is logged once per plugin, phase and message (Tick and Render run many times a second).
    // After MaxConsecutiveFaults throws in a row, the plugin is disabled until ResetFaults is called.
    public void Tick()
    {
        foreach (var p in _plugins)
        {
            if (_disabled.ContainsKey(p)) continue;
            try
            {
                p.Tick();
                _consecutiveFaults.TryRemove(p, out _);
            }
            catch (Exception ex) { ReportFault(p, "Tick", ex); }
        }
    }

    public void Render(IOverlayCanvas canvas)
    {
        foreach (var p in _plugins)
        {
            if (_disabled.ContainsKey(p)) continue;
            try
            {
                p.Render(canvas);
                _consecutiveFaults.TryRemove(p, out _);
            }
            catch (Exception ex) { ReportFault(p, "Render", ex); }
        }
    }

    public void ShutdownAll()
    {
        foreach (var p in _plugins)
            try { p.Shutdown(); } catch (Exception ex) { ReportFault(p, "Shutdown", ex); }
        _plugins.Clear();
        _consecutiveFaults.Clear();
        _disabled.Clear();
        foreach (var alc in _loadContexts)
        {
            try { alc.Unload(); } catch { /* ignore unload errors */ }
        }
        _loadContexts.Clear();
    }

    private void ReportFault(IPlugin plugin, string phase, Exception ex)
    {
        var count = _consecutiveFaults.AddOrUpdate(plugin, 1, static (_, c) => c + 1);
        if (count >= MaxConsecutiveFaults && _disabled.TryAdd(plugin, true))
            _log($"[plugin] {plugin.Name} disabled after {count} consecutive faults (last in {phase}).");

        var message = $"{ex.GetType().Name}: {ex.Message}";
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
