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
/// <see cref="AreaChange"/>, <see cref="DrawSettings"/>, <see cref="OnClose"/>. Settings are loaded from
/// data/settings/&lt;PluginName&gt;.json, shown in the overlay menu, and saved when the menu closes and on shutdown.
/// Tick and Render are skipped while <c>Settings.Enable</c> is off.
/// </summary>
public abstract class BaseSettingsPlugin<TSettings> : IPlugin, ISettingsPlugin where TSettings : ISettings, new()
{
    private readonly Graphics _graphics = new();
    private string _settingsPath = "";
    private bool _active;
    private int _lastAreaChange = -1;

    public GameController GameController { get; private set; } = null!;
    public Graphics Graphics => _graphics;
    public TSettings Settings { get; private set; } = new();

    /// <summary>Where this plugin's settings are saved (available from Initialise on).</summary>
    protected string SettingsPath => _settingsPath;

    public virtual string PluginName => GetType().Name;
    public string Name => PluginName;

    /// <summary>Return false to switch the plugin off (for example when something it needs is missing).</summary>
    public virtual bool Initialise() => true;
    public virtual void Tick() { }
    public virtual void Render() { }
    public virtual void AreaChange(int areaChangeCount) { }
    public virtual void OnClose() { }
    public virtual void DrawSettings() => SettingsUi.Draw(Settings);

    public void SaveSettings()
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
        _active = Initialise();
        if (!_active) context.Log($"[plugin] {PluginName} switched itself off in Initialise().");
    }

    void IPlugin.Tick()
    {
        if (!_active || !Settings.Enable.Value) return;
        var area = GameController.AreaChangeCount;
        if (area != _lastAreaChange) { _lastAreaChange = area; AreaChange(area); }
        Tick();
    }

    void IPlugin.Render(IOverlayCanvas canvas)
    {
        if (!_active || !Settings.Enable.Value) return;
        _graphics.Canvas = canvas;
        Render();
    }

    void IPlugin.Shutdown()
    {
        try { OnClose(); } finally { if (_active) SaveSettings(); }
    }
}
