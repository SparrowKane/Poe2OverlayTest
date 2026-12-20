using System.Reflection;

namespace Poe2Overlay.Core.Plugins;

public sealed class PluginLoader
{
    private const int MaxReportedFaults = 200; // stop reporting after this many distinct errors

    private readonly List<IPlugin> _plugins = new();
    private readonly HashSet<string> _reportedFaults = new(); // guarded by itself: Tick and Render run on different threads
    private Action<string> _log = _ => { };
    public IReadOnlyList<IPlugin> Plugins => _plugins;

    public void LoadFrom(string directory, PluginContext context)
    {
        _log = context.Log;
        if (!Directory.Exists(directory)) return;
        foreach (var dll in Directory.EnumerateFiles(directory, "*.dll", SearchOption.AllDirectories))
        {
            try
            {
                var asm = Assembly.LoadFrom(dll);
                foreach (var type in asm.GetTypes().Where(t => typeof(IPlugin).IsAssignableFrom(t) && !t.IsAbstract))
                {
                    var plugin = (IPlugin)Activator.CreateInstance(type)!;
                    plugin.Initialize(context);
                    _plugins.Add(plugin);
                    context.Log($"Loaded plugin: {plugin.Name}");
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
    public void Tick()
    {
        foreach (var p in _plugins)
            try { p.Tick(); } catch (Exception ex) { ReportFault(p, "Tick", ex); }
    }

    public void Render(IOverlayCanvas canvas)
    {
        foreach (var p in _plugins)
            try { p.Render(canvas); } catch (Exception ex) { ReportFault(p, "Render", ex); }
    }

    public void ShutdownAll()
    {
        foreach (var p in _plugins)
            try { p.Shutdown(); } catch (Exception ex) { ReportFault(p, "Shutdown", ex); }
        _plugins.Clear();
    }

    private void ReportFault(IPlugin plugin, string phase, Exception ex)
    {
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
