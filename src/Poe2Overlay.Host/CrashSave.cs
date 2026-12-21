using System.Runtime.InteropServices;

namespace Poe2Overlay.Host;

/// <summary>
/// Last-chance settings save. Runs the given save action when the process is about to die: an unhandled exception on any
/// thread, a normal exit, or the console window being closed / Ctrl+C / logoff / shutdown. The once-a-second autosave in
/// the tick loop is still the main protection (it also covers a hard kill from Task Manager); this narrows the window.
/// </summary>
internal static class CrashSave
{
    private delegate bool ConsoleCtrlHandler(uint ctrlType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCtrlHandler(ConsoleCtrlHandler handler, bool add);

    // Held in a static so the delegate is not garbage collected while Windows still holds a pointer to it.
    private static ConsoleCtrlHandler? _consoleHandler;
    private static Action? _save;

    public static void Install(Action save)
    {
        _save = save;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Console.WriteLine($"[crash] unhandled exception, saving settings first: {e.ExceptionObject}");
            SaveNow();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => SaveNow();

        _consoleHandler = _ => { SaveNow(); return false; }; // false: let Windows carry on with its normal handling
        try { SetConsoleCtrlHandler(_consoleHandler, true); }
        catch (Exception ex) { Console.WriteLine($"[crash] could not hook console close ({ex.Message}); autosave still runs."); }
    }

    private static void SaveNow()
    {
        var save = _save;
        if (save is null) return;
        // Run on a pool thread and give up after two seconds, so a stuck save can never keep a dying process alive.
        try { Task.Run(save).Wait(2000); }
        catch { /* nothing more can be done at this point */ }
    }
}
