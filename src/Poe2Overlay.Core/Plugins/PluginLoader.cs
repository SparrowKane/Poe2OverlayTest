using System.Reflection;

namespace Poe2Overlay.Core.Plugins;

public sealed class PluginLoader
{
    private readonly List<IPlugin> _plugins = new();
    public IReadOnlyList<IPlugin> Plugins => _plugins;

    public void LoadFrom(string directory, PluginContext context)
    {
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
                context.Log($"Failed to load {Path.GetFileName(dll)}: {ex.Message}");
            }
        }
    }

    public void Tick()
    {
        foreach (var p in _plugins)
            try { p.Tick(); } catch { /* isolate plugin faults */ }
    }

    public void Render(IOverlayCanvas canvas)
    {
        foreach (var p in _plugins)
            try { p.Render(canvas); } catch { }
    }

    public void ShutdownAll()
    {
        foreach (var p in _plugins) try { p.Shutdown(); } catch { }
        _plugins.Clear();
    }
}
