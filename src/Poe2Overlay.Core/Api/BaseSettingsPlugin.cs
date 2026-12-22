using System.Reflection;
using System.Runtime.ExceptionServices;
using Poe2Overlay.Core.Entities;
using Poe2Overlay.Core.Plugins;

namespace Poe2Overlay.Core.Api;

/// <summary>What the overlay menu needs from a plugin that has settings.</summary>
public interface ISettingsPlugin
{
    string Name { get; }
    void DrawSettings();
    void SaveSettings();
}

/// <summary>
/// ExileCore-style plugin base. Derive from it, give it a settings class, and override what you need:
/// <see cref="Initialise"/>, <see cref="Tick"/> (tick thread, read state), <see cref="Render"/> (UI thread, draw only),
/// <see cref="AreaChange"/>, <see cref="EntityAdded"/>, <see cref="EntityRemoved"/>, <see cref="DrawSettings"/>, <see cref="OnClose"/>. Settings are loaded from
/// data/settings/&lt;PluginName&gt;.json, shown in the overlay menu, and saved when the menu closes and on shutdown.
/// Tick and Render are skipped while <c>Settings.Enable</c> is off.
/// </summary>
public abstract class BaseSettingsPlugin<TSettings> : IPlugin, ISettingsPlugin where TSettings : class, new()
{
    private readonly Graphics _graphics = new();
    private string _settingsPath = "";
    private bool _active;
    private int _lastAreaChange = -1;
    private HashSet<Entity> _known = new();
    private IReadOnlyList<Entity>? _seen;
    private bool _wantsEntityEvents;

    // How "Enable" is found: through ISettings when the class implements it, otherwise a public ToggleNode property called Enable.
    // A settings class without one is simply always on.
    private static readonly Func<TSettings, bool> EnabledOf = BuildEnabledAccessor();

    private static Func<TSettings, bool> BuildEnabledAccessor()
    {
        if (typeof(ISettings).IsAssignableFrom(typeof(TSettings))) return s => ((ISettings)s).Enable.Value;
        var property = typeof(TSettings).GetProperty("Enable", BindingFlags.Public | BindingFlags.Instance);
        if (property is { CanRead: true } && typeof(ToggleNode).IsAssignableFrom(property.PropertyType))
            return s => (property.GetValue(s) as ToggleNode)?.Value ?? true;
        return _ => true;
    }

    private bool IsEnabled => EnabledOf(Settings);

    public GameController GameController { get; private set; } = null!;
    public Graphics Graphics => _graphics;
    public TSettings Settings { get; protected set; } = new();

    /// <summary>Where this plugin's settings are saved (available from Initialise on).</summary>
    protected string SettingsPath => _settingsPath;

    /// <summary>Scoped local file storage under <c>data/plugin-storage/&lt;plugin&gt;/</c> (available from OnLoad on).</summary>
    protected PluginStorage? Storage { get; private set; }

    /// <summary>Rate-limited audio and log notifier (available from OnLoad on).</summary>
    protected PluginNotifier? Notifier { get; private set; }

    /// <summary>Folder the plugin's DLL was loaded from (available from OnLoad on).</summary>
    public string PluginDirectory { get; private set; } = "";

    public virtual string PluginName => GetType().Name;
    public string Name => PluginName;

    /// <summary>Called once after the settings are loaded and <see cref="GameController"/> is set, before <see cref="Initialise"/> (ExileCore2 has the same hook).</summary>
    public virtual void OnLoad() { }

    /// <summary>
    /// Whether the entity list should be read for this plugin. By default that is when it overrides EntityAdded or EntityRemoved;
    /// the ExileCore2 compatibility layer overrides this because its overrides have a different parameter type.
    /// </summary>
    protected virtual bool WantsEntityEvents => Overrides(nameof(EntityAdded)) || Overrides(nameof(EntityRemoved));

    /// <summary>Return false to switch the plugin off (for example when something it needs is missing).</summary>
    public virtual bool Initialise() => true;
    public virtual void Tick() { }
    public virtual void Render() { }
    public virtual void AreaChange(int areaChangeCount) { }
    public virtual void OnClose() { }

    /// <summary>
    /// Called on the tick thread, before <see cref="Tick"/>. After <see cref="AreaChange"/> the new area's entities arrive
    /// here; the old area's are dropped without EntityRemoved, so clear your own collections in AreaChange.
    /// </summary>
    public virtual void EntityAdded(Entity entity) { }
    public virtual void EntityRemoved(Entity entity) { }
    public virtual void DrawSettings() => SettingsUi.Draw(Settings);

    public virtual void SaveSettings()
    {
        Action<string>? log = GameController is null ? null : GameController.Log;
        SettingsStore.Save(Settings, _settingsPath, log);
    }

    void IPlugin.Initialize(PluginContext context)
    {
        GameController = context.Controller
            ?? throw new InvalidOperationException("The Host did not provide a GameController; update the Host.");
        var safeName = string.Concat(PluginName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        _settingsPath = Path.Combine(context.DataDirectory, "settings", safeName + ".json");
        Settings = SettingsStore.Load<TSettings>(_settingsPath, context.Log);
        PluginDirectory = context.PluginDirectory ?? "";
        Storage = context.Storage;
        Notifier = context.Notifier;
        // Only plugins that override a callback cause the entity list to be read.
        _wantsEntityEvents = WantsEntityEvents;
        OnLoad();
        _active = Initialise();
        if (!_active) context.Log($"[plugin] {PluginName} switched itself off in Initialise().");
    }

    void IPlugin.Tick()
    {
        if (!_active || !IsEnabled) return;
        var area = GameController.AreaChangeCount;
        if (area != _lastAreaChange) { _lastAreaChange = area; _known.Clear(); _seen = null; AreaChange(area); }
        if (_wantsEntityEvents) RaiseEntityEvents();
        Tick();
    }

    protected bool Overrides(string method) =>
        GetType().GetMethod(method, new[] { typeof(Entity) })!.DeclaringType != typeof(BaseSettingsPlugin<TSettings>);

    private void RaiseEntityEvents()
    {
        var list = GameController.EntityList;
        if (ReferenceEquals(list, _seen)) return;
        var current = new HashSet<Entity>(list);
        var removed = _known.Where(e => !current.Contains(e)).ToList();
        var added = list.Where(e => !_known.Contains(e)).ToList();
        _known = current;
        _seen = list;

        // One bad entity must not swallow the other events; the first error is still reported.
        ExceptionDispatchInfo? error = null;
        void Raise(Action<Entity> handler, Entity entity)
        {
            try { handler(entity); } catch (Exception ex) { error ??= ExceptionDispatchInfo.Capture(ex); }
        }
        foreach (var e in removed) Raise(EntityRemoved, e);
        foreach (var e in added) Raise(EntityAdded, e);
        error?.Throw();
    }

    void IPlugin.Render(IOverlayCanvas canvas)
    {
        if (!_active || !IsEnabled) return;
        _graphics.Canvas = canvas;
        Render();
    }

    void IPlugin.Shutdown()
    {
        try { OnClose(); } finally { if (_active) SaveSettings(); }
    }
}
