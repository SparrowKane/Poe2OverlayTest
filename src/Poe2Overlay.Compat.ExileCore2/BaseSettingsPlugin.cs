using ExileCore2.PoEMemory.MemoryObjects;
using ExileCore2.Shared.Interfaces;
using Poe2Overlay.Core.Game;
using CoreEntity = Poe2Overlay.Core.Entities.Entity;

namespace ExileCore2;

/// <summary>
/// The ExileCore2 plugin base class on top of Poe2Overlay.Core's. Same overrides as in ExileCore2: <c>OnLoad</c>, <c>Initialise</c>,
/// <c>AreaChange(AreaInstance)</c>, <c>EntityAdded(Entity)</c>, <c>EntityRemoved(Entity)</c>, <c>Tick</c>, <c>Render</c>, <c>DrawSettings</c>, <c>OnClose</c>.
/// Settings load from data/settings/&lt;PluginName&gt;.json and the plugin appears in the overlay menu, like every other plugin.
/// </summary>
public abstract class BaseSettingsPlugin<TSettings> : Poe2Overlay.Core.Api.BaseSettingsPlugin<TSettings>
    where TSettings : class, ISettings, new()
{
    private GameController? _compatController;
    private Graphics? _compatGraphics;

    /// <summary>ExileCore2-shaped GameController facade (wraps Poe2Overlay.Core's GameController).</summary>
    public new GameController GameController => _compatController ??= new GameController(base.GameController);

    /// <summary>ExileCore2-shaped Graphics shim (wraps Poe2Overlay.Core's Graphics).</summary>
    public new Graphics Graphics => _compatGraphics ??= new Graphics(base.Graphics);

    /// <summary>Folder the plugin was loaded from.</summary>
    public string DirectoryFullName => Path.GetDirectoryName(GetType().Assembly.Location) ?? "";
    public string DirectoryName => Path.GetFileName(DirectoryFullName);

    /// <summary>Per-plugin data folder (under the project's data folder). Not created automatically.</summary>
    public string ConfigDirectory => Path.Combine(base.GameController.DataDirectory, "plugins", PluginName);

    /// <summary>The local player wrapped as an ExileCore2 Entity, or null when not in game.</summary>
    protected Entity? LocalPlayer => GameController.Player;

    /// <summary>Accepted for compatibility. Tick always runs on the single tick thread.</summary>
    public bool CanUseMultiThreading { get; set; }

    public void LogMessage(string message, float displayTimeSeconds = 6f) => base.GameController.Log($"[{PluginName}] {message}");
    public void LogError(string message, float displayTimeSeconds = 6f) => base.GameController.Log($"[{PluginName}] ERROR: {message}");

    // ---- Area change: Core reports a counter, ExileCore2 plugins expect the area itself. ----
    public sealed override void AreaChange(int areaChangeCount)
    {
        AreaSummary? summary = null;
        WorldAreaInfo? worldArea = null;
        try
        {
            summary = base.GameController.Reader.ReadAreaSummary(); // read now: the controller's cached area can still be the old one
            worldArea = WorldAreaReader.Read(base.GameController.Memory, base.GameController.Reader);
        }
        catch { /* mid-load; the plugin still gets an (invalid) area and its AreaChange runs */ }
        AreaChange(new AreaInstance(summary, areaChangeCount, worldArea));
    }

    public virtual void AreaChange(AreaInstance area) { }

    // ---- Entity events: same idea, the parameter is ExileCore2's Entity. ----
    public sealed override void EntityAdded(CoreEntity entity) => EntityAdded(Entity.From(entity));
    public sealed override void EntityRemoved(CoreEntity entity) => EntityRemoved(Entity.From(entity));

    public virtual void EntityAdded(Entity entity) { }
    public virtual void EntityRemoved(Entity entity) { }

    // Core only reads the entity list for plugins that override its own EntityAdded/EntityRemoved, which this class always does,
    // so ask the question about the ExileCore2-typed overrides instead.
    protected override bool WantsEntityEvents => OverridesCompat(nameof(EntityAdded)) || OverridesCompat(nameof(EntityRemoved));

    private bool OverridesCompat(string method) =>
        GetType().GetMethod(method, new[] { typeof(Entity) }) is { } m && m.DeclaringType != typeof(BaseSettingsPlugin<TSettings>);
}
