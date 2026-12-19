using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Isla;

internal static class WindowsVolumeFlyout
{
    private const int SW_SHOWNOACTIVATE = 4, SW_SHOWMINNOACTIVE = 7;

    public static bool IsSupported => Environment.OSVersion.Version.Build < 22000;

    private static IntPtr _hidden;
    private static long _lastScan;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);

    public static void Hide(bool forceScan = false)
    {
        if (!IsSupported) return;
        if (_hidden != IntPtr.Zero && IsWindow(_hidden) && Native.IsIconic(_hidden)) return;
        long now = Environment.TickCount64;
        if (!forceScan && now - _lastScan < 5000) return;
        _lastScan = now;
        var window = Find();
        if (window == IntPtr.Zero) return;
        Native.ShowWindow(window, SW_SHOWMINNOACTIVE);
        _hidden = window;
    }

    /// <summary>
    /// Devuelve el panel aunque lo ocultara otro proceso de Isla que ya no existe
    /// (se cayó, lo cerró el instalador o se terminó desde el Administrador de tareas).
    /// </summary>
    public static void Restore()
    {
        if (!IsSupported) return;
        _hidden = IntPtr.Zero;
        var window = Find();
        if (window != IntPtr.Zero && Native.IsIconic(window)) Native.ShowWindow(window, SW_SHOWNOACTIVATE);
    }

    private static IntPtr Find()
    {
        var window = IntPtr.Zero;
        while ((window = FindWindowEx(IntPtr.Zero, window, "NativeHWNDHost", "")) != IntPtr.Zero)
        {
            if (FindWindowEx(window, IntPtr.Zero, "DirectUIHWND", null) == IntPtr.Zero) continue;
            Native.GetWindowThreadProcessId(window, out uint id);
            try
            {
                using var owner = Process.GetProcessById((int)id);
                if (owner.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return window;
            }
            catch (ArgumentException) { }
        }
        return IntPtr.Zero;
    }
}
