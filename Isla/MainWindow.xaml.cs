using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Media.Control;
using WF = System.Windows.Forms;

namespace Isla;

using Session = GlobalSystemMediaTransportControlsSession;
using SessionManager = GlobalSystemMediaTransportControlsSessionManager;

public partial class MainWindow : Window
{
    private const double CompactW = 250, CompactH = 46, CompactR = 23;
    private const double ExpandedW = 440, ExpandedH = 208, ExpandedR = 32;
    private const double ExpandedLyricsW = 710;

    private const string AutoStartKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AutoStartName = "Isla";

    private SessionManager? _manager;
    private Session? _session;
    private readonly List<Session> _watched = new();
    private string _title = "", _artist = "", _album = "", _trackKey = "";
    private TimeSpan _position, _duration;
    private DateTimeOffset _positionUpdated;

    private bool _expanded, _playing, _hasMedia, _fullscreen, _shown, _mouseOver, _lyricsOpen;
    private Color _accent = Colors.White;

    private readonly AudioEngine _audio = new();
    private readonly float[] _shownLevels = new float[4];
    private readonly DispatcherTimer _audioRetryTimer = new();
    private int _audioRetrySeconds = 2;
    private long _lastAudioFailure;
    private float _volume;
    private bool _muted, _volumeReady, _volDragging;

    private LyricsResult? _lyrics;
    private string _lyricsKey = "";
    private readonly List<LyricText> _lyricBlocks = new();
    private int _activeLine = -2;
    private long _lastLyricsTick, _lastEqTick;
    private long _scrollHoldUntil;
    private bool _needScroll;
    private bool _lyricsByWord;
    private double _trackOffset;
    private static readonly Brush FillIdle = Frozen(new SolidColorBrush(Color.FromArgb(0xD9, 255, 255, 255)));
    private static readonly Brush FillActive = Frozen(new SolidColorBrush(Colors.White));
    private static readonly Brush ModeOn = Frozen(new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)));
    private static readonly Brush LyricsBtnOffFg = Frozen(new SolidColorBrush(Color.FromArgb(0xD9, 255, 255, 255)));
    private Geometry? _playGeo, _pauseGeo;
    private IntPtr _hwnd;
    private bool _renderHooked;
    private static readonly Color LyricDim = Color.FromArgb(0x73, 255, 255, 255);
    private const double WindowW = 500, WindowLyricsW = 770, WindowSideW = 820, WindowH = 296;
    private readonly DispatcherTimer _shrinkTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };

    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _collapseTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _peekTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private int _refreshSeq;
    private readonly DispatcherTimer _recheckTimer = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly DispatcherTimer _mediaGoneTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _volumeMiniTimer = new() { Interval = TimeSpan.FromMilliseconds(1500) };

    private readonly Rectangle[] _eqBars = new Rectangle[4];
    private WF.NotifyIcon? _tray;

    private static Settings S => Settings.Current;
    private Color _artAccent = Colors.White;
    private double _artLight;
    private double _appliedLyricsSize;
    private bool _appliedOnlineLyrics;
    private SettingsWindow? _settingsWindow;

    private bool _tucked;
    private long _lastActivity;

    private const double NoticeW = 290, VolumeW = 310;
    private const double NoticeRoom = 36;
    private bool _noticeActive;
    private readonly DispatcherTimer _noticeTimer = new();
    private DateTime? _timerEnd;
    private readonly DispatcherTimer _timerTick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private WF.PowerLineStatus _powerLine = WF.PowerLineStatus.Unknown;
    private readonly DispatcherTimer _powerDebounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private int _lowBatteryWarned = 101;
    private long _lastBatteryCheck;
    private static readonly Color Orange = Color.FromRgb(0xFF, 0x9F, 0x0A);
    private static readonly Color Green = Color.FromRgb(0x30, 0xD1, 0x58);
    private static readonly Color Red = Color.FromRgb(0xFF, 0x45, 0x3A);
    private static readonly Color Blue = Color.FromRgb(0x0A, 0x84, 0xFF);
    private static readonly Brush OrangeBrush = Frozen(new SolidColorBrush(Orange));
    private static readonly Brush GreenBrush = Frozen(new SolidColorBrush(Green));
    private static readonly Brush RedBrush = Frozen(new SolidColorBrush(Red));
    private static readonly Brush BlueBrush = Frozen(new SolidColorBrush(Blue));
    private static ImageSource? _appIconImage;
    internal static ImageSource AppIconImage => _appIconImage ??= BitmapFrame.Create(new Uri("pack://application:,,,/Isla.png"));
    private Action<bool>? _onSettingsChanged;
    private string _placedMonitor = "";
    private string _lastAudioDevice = "";

    public MainWindow()
    {
        InitializeComponent();

        BuildEqualizer(EqSmall, 3.5, 17);

        _tick.Tick += (_, _) => OnTick();
        _collapseTimer.Tick += (_, _) =>
        {
            if (CursorOnShiftedPill()) return;
            _collapseTimer.Stop();
            if (!_mouseOver && !_lyricsOpen && !CustomPickerLocked) SetExpanded(false);
        };
        _peekTimer.Tick += (_, _) => { _peekTimer.Stop(); if (!_mouseOver && !_lyricsOpen && !CustomPickerLocked) SetExpanded(false); };
        _volumeMiniTimer.Tick += (_, _) => { _volumeMiniTimer.Stop(); HideVolumeMini(); };
        _recheckTimer.Tick += async (_, _) => { _recheckTimer.Stop(); await RefreshMediaAsync(); };
        _mediaGoneTimer.Tick += async (_, _) =>
        {
            _mediaGoneTimer.Stop();
            if (_session != null)
            {
                try
                {
                    var p = await _session.TryGetMediaPropertiesAsync();
                    if (!string.IsNullOrWhiteSpace(p?.Title) || p?.Thumbnail != null) { await RefreshMediaAsync(); return; }
                }
                catch { }
            }
            _hasMedia = false;
            _trackKey = "";
            UpdateVisibility();
        };
        _shrinkTimer.Tick += (_, _) =>
        {
            _shrinkTimer.Stop();
            if (!_lyricsOpen) { Width = (_lyricsSide ? WindowSideW : WindowW) * S.Scale; PlaceWindow(); }
        };

        _noticeTimer.Tick += (_, _) => EndNotice();
        _powerDebounce.Tick += (_, _) => { _powerDebounce.Stop(); CheckPower(confirmed: true); };
        _timerTick.Tick += (_, _) => OnTimerTick();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _audio.VolumeChanged += (v, m) => Dispatcher.BeginInvoke(() => OnVolume(v, m));
        _audio.DefaultDeviceChanged += () => Dispatcher.BeginInvoke(OnDefaultAudioDeviceChanged);
        _audio.CaptureFailed += () => Dispatcher.BeginInvoke(RetryAudioSoon);
        _audioRetryTimer.Tick += (_, _) => { _audioRetryTimer.Stop(); _audio.Restart(); };

        SourceInitialized += OnSourceInitialized;
        _onSettingsChanged = preview => { ApplySettings(); if (preview) PreviewChange(); };
        Settings.Changed += _onSettingsChanged;
        Loc.Changed += OnLanguageChanged;
        Loaded += async (_, _) =>
        {
            ApplySettings();
            SetupTray();
            UpdateLastCard();
            CheckPower(initial: true);
            _audio.Start();
            _lastAudioDevice = _audio.CurrentDeviceName;
            _volumeReady = true;
            _tick.Start();
            _ = RefreshMicStatusBackgroundAsync();
            await InitMediaAsync();
            StartUpdateChecks();
            if (!S.Welcomed)
            {
                S.Welcomed = true;
                Settings.Write();
                await Task.Delay(450);
                StartGuide();
            }
            else if (!_welcomeBack && !_playing && S.AlwaysPresent)
            {
                await Task.Delay(350);
                if (!_playing && !_expanded)
                {
                    SetTucked(false);
                    SetExpanded(true);
                    _peekTimer.Stop();
                    _peekTimer.Interval = TimeSpan.FromSeconds(4.5);
                    _peekTimer.Start();
                }
            }
        };
        Closed += (_, _) =>
        {
            if (_renderHooked) CompositionTarget.Rendering -= OnRendering;
            if (_onSettingsChanged != null) Settings.Changed -= _onSettingsChanged;
            Loc.Changed -= OnLanguageChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            StopAllTimers();
            _card?.Close();
            CancelLyricsLoad();
            CancelMetadataResolve();
            CleanupMediaSessions();
            CleanupNativeHooks();
            ResetKeepAwake();
            StopAlarm();
            _settingsWindow?.Close();
            _audio.Dispose();
            WindowsVolumeFlyout.Restore();
            DisposeTray();
        };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void OnLanguageChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            UpdateClock();
            UpdateLastCard();
            UpdateLiveIndicators();
            UpdateTools();
            UpdateBubbleMenu();
            RenderShelf();
            UpdateModeLooks();
            UpdateVolumeUi();
            RenderGuide();
            if (_session != null) _ = LoadSourceNameAsync(_session.SourceAppUserModelId);
            _ = RefreshMicStatusBackgroundAsync();
        });
    }

    private void StopAllTimers()
    {
        _tick.Stop();
        _collapseTimer.Stop();
        _peekTimer.Stop();
        _recheckTimer.Stop();
        _mediaGoneTimer.Stop();
        _volumeMiniTimer.Stop();
        _shrinkTimer.Stop();
        _noticeTimer.Stop();
        _powerDebounce.Stop();
        _timerTick.Stop();
        _audioRetryTimer.Stop();
        _updateTimer.Stop();
        _tuckContrastTimer?.Stop();
        _chronoTick?.Stop();
        _pauseSettle?.Stop();
        _restartConfirm?.Stop();
        _lyricsCopiedReset?.Stop();
        _bubbleMenuLeave?.Stop();
    }

    private static Brush BrushFor(Color color)
    {
        if (color == Orange) return OrangeBrush;
        if (color == Green) return GreenBrush;
        if (color == Red) return RedBrush;
        if (color == Blue) return BlueBrush;
        if (color == Colors.White) return Brushes.White;
        return Frozen(new SolidColorBrush(color));
    }

    private void OnDefaultAudioDeviceChanged()
    {
        string previous = _lastAudioDevice;
        _audio.Restart();
        string current = _audio.CurrentDeviceName;
        _lastAudioDevice = current;
        if (!string.IsNullOrWhiteSpace(current) && current != previous &&
            _volumeReady && S.AudioDeviceNotices && Environment.TickCount64 > _suppressAudioNoticeUntil)
        {
            ShowNotice(OutputIconKey(current), -1, false, Blue, "Audio", ShortOutputName(current), 2.8);
        }
    }

    private async Task RefreshMicStatusBackgroundAsync()
    {
        bool? muted = await Task.Run(AudioDevices.MicMuted);
        ApplyMicUi(muted);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.Invoke(PlaceWindow);

    private void UpdateRenderLoop()
    {
        bool need = _shown && (_playing || _lyricsOpen || !BarsAtRest());
        if (need == _renderHooked) return;
        _renderHooked = need;
        if (need) CompositionTarget.Rendering += OnRendering;
        else CompositionTarget.Rendering -= OnRendering;
    }

    private void RetryAudioSoon()
    {
        long now = Environment.TickCount64;
        if (now - _lastAudioFailure > 120000) _audioRetrySeconds = 2;
        _lastAudioFailure = now;
        if (_audioRetryTimer.IsEnabled) return;
        _audioRetryTimer.Interval = TimeSpan.FromSeconds(_audioRetrySeconds);
        _audioRetrySeconds = Math.Min(60, _audioRetrySeconds * 2);
        _audioRetryTimer.Start();
    }

    private bool BarsAtRest()
    {
        foreach (var l in _shownLevels) if (l > 0.005f) return false;
        return true;
    }

    private WF.Screen ResolveTargetScreen()
    {
        if (S.Monitor == "Cursor")
            return WF.Screen.FromPoint(WF.Cursor.Position);
        if (!string.IsNullOrWhiteSpace(S.Monitor) && S.Monitor != "Primary")
        {
            foreach (var sc in WF.Screen.AllScreens)
                if (string.Equals(sc.DeviceName, S.Monitor, StringComparison.OrdinalIgnoreCase))
                    return sc;
        }
        return WF.Screen.PrimaryScreen ?? WF.Screen.AllScreens[0];
    }

    private (double ScaleX, double ScaleY) GetScreenDpiScale(WF.Screen screen)
    {
        try
        {
            var pt = new Native.POINT
            {
                X = screen.Bounds.Left + screen.Bounds.Width / 2,
                Y = screen.Bounds.Top + screen.Bounds.Height / 2
            };
            IntPtr hmon = Native.MonitorFromPoint(pt, Native.MONITOR_DEFAULTTONEAREST);
            if (hmon != IntPtr.Zero && Native.GetDpiForMonitor(hmon, 0, out uint dx, out uint dy) == 0 && dx > 0 && dy > 0)
                return (dx / 96.0, dy / 96.0);
        }
        catch { }
        var dpi = VisualTreeHelper.GetDpi(this);
        return (dpi.DpiScaleX, dpi.DpiScaleY);
    }

    private void PlaceWindow()
    {
        var screen = ResolveTargetScreen();
        _placedMonitor = screen.DeviceName;
        var (sx, sy) = GetScreenDpiScale(screen);
        var wa = screen.WorkingArea;
        double workLeft = wa.Left / sx;
        double workTop = wa.Top / sy;
        double workWidth = wa.Width / sx;
        double workRight = wa.Right / sx;
        _workWidth = workWidth;
        _workBottom = wa.Bottom / sy;

        Left = S.Position switch
        {
            "Left" => workLeft,
            "Right" => workRight - Width,
            _ => workLeft + (workWidth - Width) / 2,
        };
        Top = workTop + S.TopOffset;
        PlaceCard();
    }

    private void OnTick()
    {
        UpdateProgress();

        if (S.Monitor == "Cursor" && !_expanded && !_progDragging && !_volDragging)
        {
            var cur = WF.Screen.FromPoint(WF.Cursor.Position).DeviceName;
            if (cur != _placedMonitor) PlaceWindow();
        }

        bool fs = S.HideInFullscreen && IsForegroundFullscreen();
        if (fs != _fullscreen)
        {
            _fullscreen = fs;
            UpdateVisibility();
        }

        KeepOnTop();
        UpdateWindowsFlyout();
        UpdateClock();

        bool tuck = ShouldTuck();
        if (tuck != _tucked) SetTucked(tuck);
        if (_tucked) UpdateTuckHandleContrast();

        if (Environment.TickCount64 - _lastBatteryCheck > 30000) CheckPower();
    }

    private IntPtr _lastForeground;

    private void KeepOnTop()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == _lastForeground || _tray?.ContextMenuStrip?.Visible == true) return;
        _lastForeground = fg;
        if (SettingsOpen && fg != IntPtr.Zero && fg != _hwnd && fg != _settingsWindow!.Handle) CloseSettings();
        BringIslandToTop();
        if (_tucked) UpdateTuckHandleContrast();
    }

    private void BringIslandToTop() =>
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

    private bool IsForegroundFullscreen()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == _hwnd) return false;
        if (Native.IsZoomed(fg)) return false;

        var monFg = Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST);
        if (monFg != Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST)) return false;

        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(monFg, ref mi) || !Native.GetWindowRect(fg, out var r)) return false;
        bool covers = r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top &&
                      r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
        if (!covers) return false;

        var cls = new StringBuilder(64);
        Native.GetClassName(fg, cls, cls.Capacity);
        return cls.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }
}
