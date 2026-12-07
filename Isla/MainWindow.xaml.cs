using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Media.Control;
using Windows.Storage.Streams;
using IAsyncOperationBool = Windows.Foundation.IAsyncOperation<bool>;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace Isla;

using Session = GlobalSystemMediaTransportControlsSession;
using SessionManager = GlobalSystemMediaTransportControlsSessionManager;
using PlaybackStatus = GlobalSystemMediaTransportControlsSessionPlaybackStatus;

public partial class MainWindow : Window
{
    // Tamaños de la isla
    private const double CompactW = 250, CompactH = 46, CompactR = 23;
    private const double ExpandedW = 440, ExpandedH = 208, ExpandedR = 32;
    private const double ExpandedLyricsW = 710; // con la letra a la derecha

    private const string AutoStartKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AutoStartName = "Isla";

    // Medios
    private SessionManager? _manager;
    private Session? _session;
    private readonly List<Session> _watched = new();
    private string _title = "", _artist = "", _album = "", _trackKey = "";
    private TimeSpan _position, _duration;
    private DateTimeOffset _positionUpdated;

    // Estado de la isla
    private bool _expanded, _playing, _hasMedia, _fullscreen, _shown, _mouseOver, _lyricsOpen;
    private Color _accent = Colors.White;

    // Audio
    private readonly AudioEngine _audio = new();
    private readonly float[] _shownLevels = new float[4];
    private readonly DispatcherTimer _audioRetryTimer = new();
    private int _audioRetrySeconds = 2;
    private long _lastAudioFailure;
    private float _volume;
    private bool _muted, _volumeReady, _volDragging;

    // Letra
    private LyricsResult? _lyrics;
    private string _lyricsKey = "";
    private readonly List<LyricText> _lyricBlocks = new();
    private int _activeLine = -2;
    private long _lastLyricsTick, _lastEqTick;
    private long _scrollHoldUntil;   // la rueda detiene un momento el seguimiento de la letra
    private bool _needScroll;
    private bool _lyricsByWord;      // la letra actual trae el momento de cada palabra
    private double _trackOffset;     // corrección de sincronización de esta canción, en segundos
    private static readonly Brush FillIdle = Frozen(new SolidColorBrush(Color.FromArgb(0xD9, 255, 255, 255)));
    private static readonly Brush FillActive = Frozen(new SolidColorBrush(Colors.White));
    // Activado: azul de Apple con un punto debajo (aleatorio, repetir, letra)
    private static readonly Brush ModeOn = Frozen(new SolidColorBrush(Color.FromRgb(0x2E, 0x92, 0xFF)));
    private static readonly Brush LyricsBtnOffFg = Frozen(new SolidColorBrush(Color.FromArgb(0xD9, 255, 255, 255)));
    private Geometry? _playGeo, _pauseGeo;
    private IntPtr _hwnd;
    private bool _renderHooked;
    private static readonly Color LyricDim = Color.FromArgb(0x73, 255, 255, 255);
    private const double WindowW = 460, WindowLyricsW = 730;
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
    private WF.ToolStripMenuItem? _autoStartItem;

    // Ajustes
    private static Settings S => Settings.Current;
    private Color _artAccent = Colors.White;
    private double _artLight; // brillo medio del fondo de carátula (0 = negro, 1 = blanco)
    private double _appliedLyricsSize;
    private SettingsWindow? _settingsWindow;

    // Esconder al ras del borde
    private bool _tucked;
    private long _lastActivity;

    // Avisos (batería, temporizador) y temporizador
    private const double NoticeW = 290, VolumeW = 310;
    private const double NoticeRoom = 36; // lo que crece la isla abierta para un aviso
    private bool _noticeActive;
    private readonly DispatcherTimer _noticeTimer = new();
    private DateTime? _timerEnd;
    private readonly DispatcherTimer _timerTick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private WF.PowerLineStatus _powerLine = WF.PowerLineStatus.Unknown; // último estado anunciado
    private readonly DispatcherTimer _powerDebounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private int _lowBatteryWarned = 101;
    private long _lastBatteryCheck;
    private static readonly Color Orange = Color.FromRgb(0xFF, 0x9F, 0x0A);
    private static readonly Color Green = Color.FromRgb(0x30, 0xD1, 0x58);
    private static readonly Color Red = Color.FromRgb(0xFF, 0x45, 0x3A);
    internal static readonly ImageSource AppIconImage = BitmapFrame.Create(new Uri("pack://application:,,,/Isla.ico"));

    public MainWindow()
    {
        InitializeComponent();

        BuildEqualizer(EqSmall, 3.5, 17);

        _tick.Tick += (_, _) => OnTick();
        _collapseTimer.Tick += (_, _) => { _collapseTimer.Stop(); if (!_mouseOver && !_lyricsOpen) SetExpanded(false); };
        _peekTimer.Tick += (_, _) => { _peekTimer.Stop(); if (!_mouseOver && !_lyricsOpen) SetExpanded(false); };
        _volumeMiniTimer.Tick += (_, _) => { _volumeMiniTimer.Stop(); HideVolumeMini(); };
        _recheckTimer.Tick += async (_, _) => { _recheckTimer.Stop(); await RefreshMediaAsync(); };
        _mediaGoneTimer.Tick += async (_, _) =>
        {
            _mediaGoneTimer.Stop();
            if (_session != null)
            {
                // Volver a mirar: si ya llegó la canción nueva, no se oculta nada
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
        _shrinkTimer.Tick += (_, _) => { _shrinkTimer.Stop(); if (!_lyricsOpen) { Width = WindowW * S.Scale; PlaceWindow(); } };

        _noticeTimer.Tick += (_, _) => EndNotice();
        _powerDebounce.Tick += (_, _) => { _powerDebounce.Stop(); CheckPower(confirmed: true); };
        _timerTick.Tick += (_, _) => OnTimerTick();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _audio.VolumeChanged += (v, m) => Dispatcher.BeginInvoke(() => OnVolume(v, m));
        _audio.DefaultDeviceChanged += () => Dispatcher.BeginInvoke(() => _audio.Restart());
        _audio.CaptureFailed += () => Dispatcher.BeginInvoke(RetryAudioSoon);
        _audioRetryTimer.Tick += (_, _) => { _audioRetryTimer.Stop(); _audio.Restart(); };

        SourceInitialized += OnSourceInitialized;
        Settings.Changed += () => { ApplySettings(); PreviewChange(); };
        Loaded += async (_, _) =>
        {
            ApplySettings();
            SetupTray();
            CheckPower(initial: true);
            _audio.Start();
            _volumeReady = true;
            _tick.Start();
            await InitMediaAsync();
        };
        Closed += (_, _) =>
        {
            if (_renderHooked) CompositionTarget.Rendering -= OnRendering;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _settingsWindow?.Close();
            _audioRetryTimer.Stop();
            _audio.Dispose();
            WindowsVolumeFlyout.Restore();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.Invoke(PlaceWindow);

    /// <summary>
    /// Las ondas y la letra se animan con el bucle de dibujo de WPF, que mientras está
    /// enganchado redibuja la pantalla 60 veces por segundo. Solo se engancha cuando hace falta.
    /// </summary>
    private void UpdateRenderLoop()
    {
        bool need = _shown && (_playing || _lyricsOpen || !BarsAtRest());
        if (need == _renderHooked) return;
        _renderHooked = need;
        if (need) CompositionTarget.Rendering += OnRendering;
        else CompositionTarget.Rendering -= OnRendering;
    }

    /// <summary>Reinicia la captura de audio, esperando cada vez más (hasta 1 minuto) si sigue fallando.</summary>
    private void RetryAudioSoon()
    {
        long now = Environment.TickCount64;
        if (now - _lastAudioFailure > 120000) _audioRetrySeconds = 2; // llevaba tiempo bien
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

    // ───────────────────────── Ventana ─────────────────────────

    private void PlaceWindow()
    {
        var area = SystemParameters.WorkArea;
        Left = S.Position switch
        {
            "Left" => area.Left,
            "Right" => area.Right - Width,
            _ => (SystemParameters.PrimaryScreenWidth - Width) / 2,
        };
        Top = (area.Top > 0 ? area.Top : 0) + S.TopOffset;
    }

    // ───────────────────────── Bucle y pantalla completa ─────────────────────────

    private void OnTick()
    {
        UpdateProgress();

        bool fs = S.HideInFullscreen && IsForegroundFullscreen();
        if (fs != _fullscreen)
        {
            _fullscreen = fs;
            UpdateVisibility();
        }

        KeepOnTop();
        UpdateWindowsFlyout(); // si se reinicia el Explorador, el medidor vuelve a aparecer

        bool tuck = ShouldTuck();
        if (tuck != _tucked) SetTucked(tuck);

        if (Environment.TickCount64 - _lastBatteryCheck > 30000) CheckPower();
    }

    private IntPtr _lastForeground;

    /// <summary>
    /// Windows a veces deja otra ventana por delante aunque la isla sea "siempre visible":
    /// cada vez que cambia la ventana activa se vuelve a poner encima.
    /// </summary>
    private void KeepOnTop()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == _lastForeground || _tray?.ContextMenuStrip?.Visible == true) return;
        _lastForeground = fg;
        BringIslandToTop();
    }

    private void BringIslandToTop() =>
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

    private bool IsForegroundFullscreen()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == _hwnd) return false;
        if (Native.IsZoomed(fg)) return false; // ventana maximizada normal, no pantalla completa

        var monFg = Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST);
        if (monFg != Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST)) return false;

        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(monFg, ref mi) || !Native.GetWindowRect(fg, out var r)) return false;
        bool covers = r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top &&
                      r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
        if (!covers) return false;

        // El escritorio y la barra de tareas también cubren la pantalla: no cuentan
        var cls = new StringBuilder(64);
        Native.GetClassName(fg, cls, cls.Capacity);
        return cls.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }
}
