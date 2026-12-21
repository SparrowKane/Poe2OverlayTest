using CoreInput = Poe2Overlay.Core.Api.Input;
using CoreKeys = Poe2Overlay.Core.Api.Keys;

namespace ExileCore2;

/// <summary>
/// Read-only ExileCore2-shaped Input shim forwarding to <see cref="CoreInput"/>.
/// Nothing here sends input to the game.
/// </summary>
public static class Input
{
    public static bool IsKeyDown(CoreKeys key) => CoreInput.IsKeyDown(key);
    public static bool IsKeyPressed(CoreKeys key) => CoreInput.IsKeyPressed(key);
    public static CoreKeys FirstPressedKey() => CoreInput.FirstPressedKey();
}
