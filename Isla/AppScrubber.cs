using System;
using System.Diagnostics;
using System.Windows.Automation;

namespace Isla;

/// <summary>
/// Maneja controles de la propia app de música (vía accesibilidad de Windows) cuando la app
/// no acepta la orden normal de Windows. Apple Music, por ejemplo, ignora "adelantar a este punto"
/// y no ofrece aleatorio ni repetir: aquí se usan su barra ("LCDScrubber") y sus botones.
/// </summary>
internal static class AppScrubber
{
    private static AutomationElement? _cached;
    private static int _cachedPid;
    private static string _cachedApp = "";

    public static bool TrySeek(string aumid, double seconds, double totalSeconds)
    {
        try
        {
            // 1) La barra encontrada la vez anterior, si la app sigue abierta
            AutomationElement? slider = _cachedApp == aumid ? _cached : null;
            RangeValuePattern? rv = null;
            if (slider != null)
            {
                try
                {
                    if (slider.Current.ProcessId != _cachedPid) throw new InvalidOperationException();
                    rv = (RangeValuePattern)slider.GetCurrentPattern(RangeValuePattern.Pattern);
                    _ = rv.Current.Maximum;
                }
                catch { slider = null; rv = null; _cached = null; }
            }

            // 2) Si no, se busca en la ventana de la app
            if (slider == null)
            {
                using var p = MainWindow.FindSourceProcess(aumid);
                if (p == null) return false;
                slider = Find(p, totalSeconds);
                if (slider == null) return false;
                _cached = slider;
                _cachedPid = p.Id;
                _cachedApp = aumid;
                rv = (RangeValuePattern)slider.GetCurrentPattern(RangeValuePattern.Pattern);
            }

            var cur = rv!.Current;
            if (cur.IsReadOnly) return false;

            // La barra puede usar segundos u otra escala: se calcula por proporción
            double value = totalSeconds > 0
                ? cur.Minimum + (cur.Maximum - cur.Minimum) * (seconds / totalSeconds)
                : seconds;
            rv.SetValue(Math.Clamp(value, cur.Minimum, cur.Maximum));
            return true;
        }
        catch
        {
            _cached = null;
            return false;
        }
    }

    private static AutomationElement? Find(Process p, double totalSeconds)
    {
        var root = AutomationElement.FromHandle(p.MainWindowHandle);

        var known = root.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "LCDScrubber"));
        if (known != null) return known;

        // Otras apps: una barra cuyo máximo coincida con la duración de la canción
        if (totalSeconds <= 0) return null;
        var sliders = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider));
        foreach (AutomationElement s in sliders)
        {
            if (s.TryGetCurrentPattern(RangeValuePattern.Pattern, out var o) && o is RangeValuePattern r &&
                Math.Abs(r.Current.Maximum - totalSeconds) < 3)
                return s;
        }
        return null;
    }

    // ───────── Aleatorio y repetir (botones de Apple Music) ─────────

    /// <summary>Estado de repetición: 0 = no, 1 = todo, 2 = una.</summary>
    public readonly record struct ModeState(bool Available, bool Shuffle, int Repeat);

    private static AutomationElement? _shuffleBtn, _repeatBtn;
    private static int _btnPid;

    private static bool FindButtons(string aumid)
    {
        try
        {
            if (_shuffleBtn != null && _repeatBtn != null)
            {
                try { if (_shuffleBtn.Current.ProcessId == _btnPid) return true; } catch { }
            }
            _shuffleBtn = _repeatBtn = null;
            using var p = MainWindow.FindSourceProcess(aumid);
            if (p == null) return false;
            var root = AutomationElement.FromHandle(p.MainWindowHandle);
            _shuffleBtn = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "ShuffleButton"));
            _repeatBtn = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "RepeatButton"));
            _btnPid = p.Id;
            return _shuffleBtn != null && _repeatBtn != null;
        }
        catch
        {
            _shuffleBtn = _repeatBtn = null;
            return false;
        }
    }

    public static ModeState ReadModes(string aumid)
    {
        try
        {
            if (!FindButtons(aumid)) return default;
            bool shuffle = _shuffleBtn!.TryGetCurrentPattern(TogglePattern.Pattern, out var t) &&
                           ((TogglePattern)t).Current.ToggleState == ToggleState.On;
            return new ModeState(true, shuffle, RepeatFromName(_repeatBtn!.Current.Name));
        }
        catch
        {
            _shuffleBtn = _repeatBtn = null;
            return default;
        }
    }

    /// <summary>El nombre del botón describe el estado: "No repetir", "Repetir todo", "Repetir una".</summary>
    private static int RepeatFromName(string name)
    {
        string n = name.ToLowerInvariant();
        if (n.StartsWith("no ") || n.Contains(" off") || n.Contains("desactiv")) return 0;
        if (n.Contains("una") || n.Contains("one") || n.Contains("1")) return 2;
        return 1;
    }

    public static bool ToggleShuffle(string aumid)
    {
        try
        {
            if (!FindButtons(aumid)) return false;
            if (_shuffleBtn!.TryGetCurrentPattern(TogglePattern.Pattern, out var t)) { ((TogglePattern)t).Toggle(); return true; }
            if (_shuffleBtn.TryGetCurrentPattern(InvokePattern.Pattern, out var i)) { ((InvokePattern)i).Invoke(); return true; }
        }
        catch { _shuffleBtn = null; }
        return false;
    }

    public static bool CycleRepeat(string aumid)
    {
        try
        {
            if (!FindButtons(aumid)) return false;
            if (_repeatBtn!.TryGetCurrentPattern(InvokePattern.Pattern, out var i)) { ((InvokePattern)i).Invoke(); return true; }
        }
        catch { _repeatBtn = null; }
        return false;
    }
}
