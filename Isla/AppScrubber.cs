using System;
using System.Diagnostics;
using System.Windows.Automation;

namespace Isla;

internal static class AppScrubber
{
    private static readonly object Gate = new();
    private static AutomationElement? _cached;
    private static int _cachedPid;
    private static string _cachedApp = "";

    public static bool TrySeek(string aumid, double seconds, double totalSeconds)
    {
        lock (Gate)
        {
            try
            {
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
    }

    private static AutomationElement? Find(Process p, double totalSeconds)
    {
        var root = AutomationElement.FromHandle(p.MainWindowHandle);

        var known = root.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "LCDScrubber"));
        if (known != null) return known;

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

    public readonly record struct ModeState(bool Available, bool Shuffle, int Repeat);

    private static AutomationElement? _shuffleBtn, _repeatBtn;
    private static int _btnPid;
    private static string _btnApp = "";

    private static bool FindButtons(string aumid)
    {
        try
        {
            if (_btnApp == aumid && _shuffleBtn != null && _repeatBtn != null)
            {
                try { if (_shuffleBtn.Current.ProcessId == _btnPid) return true; } catch { }
            }
            _shuffleBtn = _repeatBtn = null;
            _btnApp = "";
            using var p = MainWindow.FindSourceProcess(aumid);
            if (p == null) return false;
            var root = AutomationElement.FromHandle(p.MainWindowHandle);
            _shuffleBtn = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "ShuffleButton"));
            _repeatBtn = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "RepeatButton"));
            _btnPid = p.Id;
            _btnApp = aumid;
            return _shuffleBtn != null && _repeatBtn != null;
        }
        catch
        {
            _shuffleBtn = _repeatBtn = null;
            _btnApp = "";
            return false;
        }
    }

    public static ModeState ReadModes(string aumid)
    {
        lock (Gate)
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
    }

    private static int RepeatFromName(string name)
    {
        string n = name.ToLowerInvariant();
        if (n.StartsWith("no ") || n.Contains(" off") || n.Contains("desactiv")) return 0;
        if (n.Contains("una") || n.Contains("one") || n.Contains("1")) return 2;
        return 1;
    }

    public static bool ToggleShuffle(string aumid)
    {
        lock (Gate)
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
    }

    public static bool CycleRepeat(string aumid)
    {
        lock (Gate)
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
}
