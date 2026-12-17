using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Isla;

public partial class MainWindow
{
    private readonly List<IntPtr> _powerNotifyHandles = new();
    private bool _shellHookRegistered;
    private bool _hotkeysRegistered;
    private bool _filtersApplied;
    private bool _appliedIgnoreVideo;
    private string _appliedYouTubeMode = "";
    private const int HotkeyToggleIsland = 1, HotkeyToggleMic = 2, HotkeyToggleLyrics = 3;

    internal bool HotkeysPartialFailure { get; private set; }

    private void ApplySettings()
    {
        var s = S;

        IslandZoom.ScaleX = IslandZoom.ScaleY = s.Scale;
        Height = WindowH * s.Scale;
        if (!_shrinkTimer.IsEnabled) Width = (_lyricsOpen ? WindowLyricsW : _lyricsSide ? WindowSideW : WindowW) * s.Scale;
        Island.HorizontalAlignment = s.Position switch
        {
            "Left" => HorizontalAlignment.Left,
            "Right" => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };
        Island.Margin = new Thickness(s.Position == "Left" ? 12 : 0, 6, s.Position == "Right" ? 12 : 0, 0);
        BubbleZoom.ScaleX = BubbleZoom.ScaleY = s.Scale;
        double side = 12 + (CompactW * s.Scale - TuckHandle.Width) / 2;
        double zoneSide = 12 + (CompactW * s.Scale - RevealZone.Width) / 2;
        TuckHandle.HorizontalAlignment = RevealZone.HorizontalAlignment = Island.HorizontalAlignment;
        TuckHandle.Margin = new Thickness(s.Position == "Left" ? side : 0, 2, s.Position == "Right" ? side : 0, 0);
        RevealZone.Margin = new Thickness(s.Position == "Left" ? Math.Max(0, zoneSide) : 0, 0, s.Position == "Right" ? Math.Max(0, zoneSide) : 0, 0);
        UpdateClock();
        UpdateBubble();
        FitWindow();
        if (s.TuckMode == "Never" && _tucked && !Idle) SetTucked(false);
        PlaceWindow();
        UpdateVisibility();
        SyncGlobalHotkeys();

        BackdropSlot.Visibility = s.ArtBackground ? Visibility.Visible : Visibility.Collapsed;
        ApplyDim(0);

        SetAccent(WaveColor());

        _collapseTimer.Interval = TimeSpan.FromSeconds(Math.Max(0.05, s.CollapseDelay));
        _peekTimer.Interval = TimeSpan.FromSeconds(Math.Max(0.5, s.PeekSeconds));

        if (_appliedLyricsSize != s.LyricsSize)
        {
            bool first = _appliedLyricsSize == 0;
            _appliedLyricsSize = s.LyricsSize;
            if (!first)
            {
                _lyricsKey = "";
                _sideSource = null;
                if (_lyricsOpen || _lyricsSide) _ = LoadLyricsAsync();
            }
        }
        else if (_lyricsSide && _hasMedia && _lyrics == null)
        {
            _ = LoadLyricsAsync();
        }
        _activeLine = -2;

        if (_fullscreen && !s.HideInFullscreen) { _fullscreen = false; UpdateVisibility(); }

        bool filtersChanged = !_filtersApplied || _appliedIgnoreVideo != s.IgnoreVideoPlatforms || _appliedYouTubeMode != s.YouTubeMode;
        _filtersApplied = true;
        _appliedIgnoreVideo = s.IgnoreVideoPlatforms;
        _appliedYouTubeMode = s.YouTubeMode;
        if (filtersChanged && _manager != null) { PickSession(); _ = RefreshMediaAsync(); }
    }

    private Color WaveColor() => S.WavesFromArt ? _artAccent : Color.FromRgb(240, 240, 240);

    private void PreviewChange()
    {
        if (!_shown || !_hasMedia || _mouseOver || _lyricsOpen || CustomPickerLocked) return;
        if (_tucked) SetTucked(false);
        SetExpanded(true);
        _peekTimer.Stop();
        _peekTimer.Start();
    }

    internal void ShowIsland()
    {
        _fullscreen = false;
        PlaceWindow();
        BringIslandToTop();
        SetTucked(false);
        WatchAllSessions();

        if (_hasMedia || S.AlwaysPresent)
        {
            _shown = false;
            UpdateVisibility();
            SetExpanded(true);
            _peekTimer.Stop();
            _peekTimer.Start();
        }
        else
        {
            ShowNotice("MusicNoteGeo", -1, false, Colors.White, "Isla", Loc.T("Sin música", "No music"), 4);
        }
    }

    internal void OpenSettings()
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow();
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);

        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(PowerHook);
        foreach (var id in new[] { Native.GUID_ACDC_POWER_SOURCE, Native.GUID_BATTERY_PERCENTAGE_REMAINING })
        {
            var guid = id;
            IntPtr h = Native.RegisterPowerSettingNotification(_hwnd, ref guid, 0);
            if (h != IntPtr.Zero) _powerNotifyHandles.Add(h);
        }

        _shellMessage = Native.RegisterWindowMessage("SHELLHOOK");
        _shellHookRegistered = Native.RegisterShellHookWindow(_hwnd);
        source?.AddHook(VolumeKeyHook);
        source?.AddHook(HotkeyHook);
        SyncGlobalHotkeys();
    }

    private void SyncGlobalHotkeys()
    {
        if (_hwnd == IntPtr.Zero) return;
        if (S.GlobalHotkeys == _hotkeysRegistered) return;

        if (S.GlobalHotkeys)
        {
            uint mods = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT;
            bool ok1 = Native.RegisterHotKey(_hwnd, HotkeyToggleIsland, mods, 'I');
            bool ok2 = Native.RegisterHotKey(_hwnd, HotkeyToggleMic, mods, 'M');
            bool ok3 = Native.RegisterHotKey(_hwnd, HotkeyToggleLyrics, mods, 'L');
            HotkeysPartialFailure = !(ok1 && ok2 && ok3);
            _hotkeysRegistered = true;
        }
        else
        {
            UnregisterGlobalHotkeys();
        }
    }

    private void UnregisterGlobalHotkeys()
    {
        HotkeysPartialFailure = false;
        if (!_hotkeysRegistered || _hwnd == IntPtr.Zero) return;
        Native.UnregisterHotKey(_hwnd, HotkeyToggleIsland);
        Native.UnregisterHotKey(_hwnd, HotkeyToggleMic);
        Native.UnregisterHotKey(_hwnd, HotkeyToggleLyrics);
        _hotkeysRegistered = false;
    }

    private void CleanupNativeHooks()
    {
        UnregisterGlobalHotkeys();
        foreach (var h in _powerNotifyHandles)
            Native.UnregisterPowerSettingNotification(h);
        _powerNotifyHandles.Clear();
        if (_shellHookRegistered && _hwnd != IntPtr.Zero)
        {
            Native.DeregisterShellHookWindow(_hwnd);
            _shellHookRegistered = false;
        }
    }

    private int _shellMessage;

    private IntPtr VolumeKeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == _shellMessage && (int)wParam == Native.HSHELL_APPCOMMAND)
        {
            int command = (int)((lParam.ToInt64() >> 16) & 0x0FFF);
            if (command is Native.APPCOMMAND_VOLUME_UP or Native.APPCOMMAND_VOLUME_DOWN)
            {
                bool up = command == Native.APPCOMMAND_VOLUME_UP;
                Dispatcher.BeginInvoke(() => OnVolumeKey(up));
            }
        }
        return IntPtr.Zero;
    }

    private IntPtr HotkeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != Native.WM_HOTKEY) return IntPtr.Zero;
        int id = (int)wParam;
        handled = true;
        Dispatcher.BeginInvoke(() =>
        {
            switch (id)
            {
                case HotkeyToggleIsland:
                    if (_expanded) { SetLyricsOpen(false); SetExpanded(false); }
                    else ShowIsland();
                    break;
                case HotkeyToggleMic:
                    _ = ToggleMicWithFeedbackAsync(showNotice: true);
                    break;
                case HotkeyToggleLyrics:
                    if (_hasMedia)
                    {
                        if (_tucked) SetTucked(false);
                        SetLyricsOpen(!_lyricsOpen);
                    }
                    break;
            }
        });
        return IntPtr.Zero;
    }

    private IntPtr PowerHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_POWERBROADCAST && (int)wParam == Native.PBT_POWERSETTINGCHANGE)
            Dispatcher.BeginInvoke(() => CheckPower());
        return IntPtr.Zero;
    }
}
