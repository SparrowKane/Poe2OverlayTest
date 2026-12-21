using GameHelper.RemoteObjects;

namespace GameHelper.Plugin;

/// <summary>
/// Marker interface for GameHelper2 plugin settings. Implement this on your settings class;
/// add a public <c>ToggleNode Enable</c> property if you want a built-in enable toggle in the menu.
/// </summary>
public interface IPSettings
{
}

/// <summary>
/// GameHelper2-shaped plugin base class backed by <see cref="Poe2Overlay.Core.Api.BaseSettingsPlugin{TSettings}"/>.
/// Override <see cref="OnEnable"/>, <see cref="OnDisable"/>, <see cref="DrawUI"/>, and <see cref="DrawSettings"/>.
/// </summary>
public abstract class PCore<TSettings> : Poe2Overlay.Core.Api.BaseSettingsPlugin<TSettings>
    where TSettings : class, IPSettings, new()
{
    private GameHelperCore? _core;

    /// <summary>GH2-shaped access to States / InGameStateObject / AreaInstance / WorldData.</summary>
    public GameHelperCore Core => _core ??= new GameHelperCore(GameController);

    /// <summary>Directory containing the plugin DLL.</summary>
    public string DllDirectory => Path.GetDirectoryName(GetType().Assembly.Location) ?? "";

    public override bool Initialise()
    {
        OnEnable(GameController.IsInGame);
        return true;
    }

    public override void Render() => DrawUI();

    public override void OnClose() => OnDisable();

    /// <summary>Called once when the plugin is loaded and initialized.</summary>
    public virtual void OnEnable(bool isGameOpened) { }

    /// <summary>Called on shutdown before settings are saved.</summary>
    public virtual void OnDisable() { }

    /// <summary>Called every frame on the UI thread to draw overlay elements.</summary>
    public virtual void DrawUI() { }
}
