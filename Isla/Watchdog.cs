using System;
using System.Diagnostics;

namespace Isla;

internal static class Watchdog
{
    public static void Start()
    {
        if (Debugger.IsAttached) return;
        try
        {
            if (Environment.ProcessPath is { } exe)
                Process.Start(exe, $"--watch {Environment.ProcessId}")?.Dispose();
        }
        catch (Exception error) { Log.Error("Vigilante: arrancar", error); }
    }

    public static void Run(int pid)
    {
        try
        {
            using var isla = Process.GetProcessById(pid);
            _ = isla.SafeHandle;
            DateTime started = isla.StartTime;
            isla.WaitForExit();
            WindowsVolumeFlyout.Restore();

            int code = isla.ExitCode;
            if (code >= -1) return;
            Log.Error("Vigilante: la isla se cayó", new Exception($"Código 0x{code:X8}"));

            if (DateTime.Now - started < TimeSpan.FromMinutes(1)) return;
            if (Environment.ProcessPath is { } exe) Process.Start(exe)?.Dispose();
        }
        catch (Exception error) { Log.Error("Vigilante", error); }
    }
}
