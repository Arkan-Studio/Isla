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
    private const double CompactW = 210, CompactH = 38, CompactR = 19;
    private const double ExpandedW = 440, ExpandedH = 200, ExpandedR = 32;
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
    private static readonly Brush LyricsBtnOffFg = Frozen(new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255)));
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

    private readonly Rectangle[] _eqBars = new Rectangle[8];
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
    private const double NoticeW = 290;
    private bool _noticeActive;
    private Action? _pendingNotice;      // aviso que llegó con la isla en uso: se muestra al cerrarse
    private long _pendingNoticeAt;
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

        BuildEqualizer(EqSmall, 0, 3, 14);
        BuildEqualizer(EqBig, 4, 3, 20);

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

    // ───────────────────────── Ajustes ─────────────────────────

    /// <summary>Aplica las preferencias guardadas (al arrancar y cada vez que cambian en Ajustes).</summary>
    private void ApplySettings()
    {
        var s = S;

        // Tamaño y posición
        IslandZoom.ScaleX = IslandZoom.ScaleY = s.Scale;
        Height = 230 * s.Scale;
        if (!_shrinkTimer.IsEnabled) Width = (_lyricsOpen ? WindowLyricsW : WindowW) * s.Scale;
        Island.HorizontalAlignment = s.Position switch
        {
            "Left" => HorizontalAlignment.Left,
            "Right" => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };
        Island.Margin = new Thickness(s.Position == "Left" ? 12 : 0, 6, s.Position == "Right" ? 12 : 0, 0);
        BubbleZoom.ScaleX = BubbleZoom.ScaleY = s.Scale;
        // El asa y la franja quedan centradas sobre la isla cerrada
        double side = 12 + (CompactW * s.Scale - TuckHandle.Width) / 2;
        double zoneSide = 12 + (CompactW * s.Scale - RevealZone.Width) / 2;
        TuckHandle.HorizontalAlignment = RevealZone.HorizontalAlignment = Island.HorizontalAlignment;
        TuckHandle.Margin = new Thickness(s.Position == "Left" ? side : 0, 2, s.Position == "Right" ? side : 0, 0);
        RevealZone.Margin = new Thickness(s.Position == "Left" ? Math.Max(0, zoneSide) : 0, 0, s.Position == "Right" ? Math.Max(0, zoneSide) : 0, 0);
        UpdateBubble();
        if (s.TuckMode == "Never" && _tucked) SetTucked(false);
        PlaceWindow();

        // Fondo
        BackdropSlot.Visibility = s.ArtBackground ? Visibility.Visible : Visibility.Collapsed;
        ApplyDim(0);

        // Ondas
        SetAccent(WaveColor());

        // Tiempos
        _collapseTimer.Interval = TimeSpan.FromSeconds(Math.Max(0.05, s.CollapseDelay));
        _peekTimer.Interval = TimeSpan.FromSeconds(Math.Max(0.5, s.PeekSeconds));

        // Letra: si cambió el tamaño se vuelve a armar
        if (_appliedLyricsSize != s.LyricsSize)
        {
            bool first = _appliedLyricsSize == 0;
            _appliedLyricsSize = s.LyricsSize;
            if (!first)
            {
                _lyricsKey = "";
                if (_lyricsOpen) _ = LoadLyricsAsync();
            }
        }
        _activeLine = -2; // recalcula la línea activa con la nueva sincronización

        if (_fullscreen && !s.HideInFullscreen) { _fullscreen = false; UpdateVisibility(); }
    }

    private Color WaveColor() => S.WavesFromArt ? _artAccent : Color.FromRgb(240, 240, 240);

    /// <summary>Al tocar un ajuste, la isla se abre un momento para ver el resultado.</summary>
    private void PreviewChange()
    {
        if (!_shown || !_hasMedia || _mouseOver || _lyricsOpen) return;
        if (_tucked) SetTucked(false);
        SetExpanded(true);
        _peekTimer.Stop();
        _peekTimer.Start();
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
        // Que no salga en Alt+Tab ni robe el foco al hacer clic
        _hwnd = new WindowInteropHelper(this).Handle;
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);

        // Windows avisa al instante del cargador y del porcentaje (el aviso general de energía llega tarde)
        HwndSource.FromHwnd(_hwnd)?.AddHook(PowerHook);
        foreach (var id in new[] { Native.GUID_ACDC_POWER_SOURCE, Native.GUID_BATTERY_PERCENTAGE_REMAINING })
        {
            var guid = id;
            Native.RegisterPowerSettingNotification(_hwnd, ref guid, 0);
        }
    }

    private IntPtr PowerHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_POWERBROADCAST && (int)wParam == Native.PBT_POWERSETTINGCHANGE)
            Dispatcher.BeginInvoke(() => CheckPower());
        return IntPtr.Zero;
    }

    // ───────────────────────── Medios (Windows) ─────────────────────────

    private async Task InitMediaAsync()
    {
        try
        {
            _manager = await SessionManager.RequestAsync();
            _manager.CurrentSessionChanged += (_, _) => Dispatcher.InvokeAsync(PickSession);
            _manager.SessionsChanged += (_, _) => Dispatcher.InvokeAsync(WatchAllSessions);
            WatchAllSessions();
        }
        catch (Exception error)
        {
            Log.Error("Medios: conectar con Windows", error);
            UpdateVisibility();
        }
    }

    /// <summary>Escucha a todas las apps con audio para cambiar a la que empiece a sonar (Apple Music, navegador, Spotify…).</summary>
    private void WatchAllSessions()
    {
        if (_manager == null) return;
        foreach (var s in _watched) s.PlaybackInfoChanged -= OnAnyPlaybackChanged;
        _watched.Clear();
        foreach (var s in _manager.GetSessions())
        {
            s.PlaybackInfoChanged += OnAnyPlaybackChanged;
            _watched.Add(s);
        }
        PickSession();
    }

    private void OnAnyPlaybackChanged(Session s, PlaybackInfoChangedEventArgs e) => Dispatcher.InvokeAsync(PickSession);

    private static bool IsPlaying(Session s)
    {
        try { return s.GetPlaybackInfo()?.PlaybackStatus == PlaybackStatus.Playing; }
        catch { return false; }
    }

    private void PickSession()
    {
        if (_manager == null) return;
        var all = _manager.GetSessions().ToList();

        Session? current = _session == null ? null : all.FirstOrDefault(x => ReferenceEquals(x, _session));
        Session? pick =
            (current != null && IsPlaying(current) ? current : null)   // la que ya suena se queda
            ?? all.FirstOrDefault(IsPlaying)                          // si no, cualquiera que esté sonando
            ?? current                                                 // si nada suena, la última usada
            ?? _manager.GetCurrentSession()
            ?? all.FirstOrDefault();

        AttachSession(pick);
    }

    private void AttachSession(Session? s)
    {
        if (ReferenceEquals(_session, s)) { RefreshPlayback(); return; }

        if (_session != null)
        {
            _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _session.TimelinePropertiesChanged -= OnTimelineChanged;
        }

        _session = s;

        if (_session != null)
        {
            // El cambio de play/pausa ya llega por WatchAllSessions (vigila todas las sesiones)
            _session.MediaPropertiesChanged += OnMediaPropertiesChanged;
            _session.TimelinePropertiesChanged += OnTimelineChanged;
        }

        // Otra app distinta: la barra empieza de cero (dentro de la misma app se mantiene entre canciones)
        _duration = TimeSpan.Zero;
        PosText.Text = "0:00";
        EndText.Text = "-0:00";
        SetFillNow(0);
        CompactProgress.Visibility = Visibility.Hidden; // vuelve cuando la app diga cuánto dura
        _siteName = null;
        _siteKey = "";

        _ = RefreshMediaAsync();
        _ = LoadSourceNameAsync(_session?.SourceAppUserModelId);
        RefreshModes();
        RefreshPlayback();
        RefreshTimeline();
    }

    private void OnMediaPropertiesChanged(Session s, MediaPropertiesChangedEventArgs e) =>
        Dispatcher.InvokeAsync(async () => await RefreshMediaAsync());

    private void OnTimelineChanged(Session s, TimelinePropertiesChangedEventArgs e) =>
        Dispatcher.InvokeAsync(RefreshTimeline);

    private async Task RefreshMediaAsync()
    {
        var s = _session;
        if (s == null)
        {
            MediaMaybeGone();
            return;
        }
        int seq = ++_refreshSeq; // si llega un aviso más nuevo, este se descarta

        try
        {
            var p = await s.TryGetMediaPropertiesAsync();
            if (!ReferenceEquals(s, _session) || seq != _refreshSeq) return;

            string title = p?.Title ?? "";
            string artist = string.IsNullOrWhiteSpace(p?.Artist) ? (p?.AlbumArtist ?? "") : p!.Artist;
            string album = p?.AlbumTitle ?? "";

            // Apple Music manda "Artista — Álbum" en el campo del artista
            int dash = artist.IndexOf(" — ", StringComparison.Ordinal);
            if (dash > 0)
            {
                if (string.IsNullOrWhiteSpace(album)) album = artist[(dash + 3)..].Trim();
                artist = artist[..dash].Trim();
            }

            var (art, artHash) = p?.Thumbnail != null ? await LoadThumbnailAsync(p.Thumbnail) : (null, "");
            if (!ReferenceEquals(s, _session) || seq != _refreshSeq) return;

            // Datos vacíos = la app está cambiando de canción: se mantiene la anterior en pantalla
            if (string.IsNullOrWhiteSpace(title) && art == null)
            {
                MediaMaybeGone();
                return;
            }
            _mediaGoneTimer.Stop();

            _title = title; _artist = artist; _album = album;

            FadeSwapText(TitleText, string.IsNullOrWhiteSpace(title) ? "Reproduciendo" : title);
            FadeSwapText(ArtistText, artist);
            ArtistText.Visibility = string.IsNullOrWhiteSpace(artist) ? Visibility.Collapsed : Visibility.Visible;
            FadeSwapText(CompactTitle, string.IsNullOrWhiteSpace(title) ? "Reproduciendo" : title);
            FadeSwapText(CompactArtist, artist);
            CompactArtist.Visibility = ArtistText.Visibility;

            // Solo se funde si la imagen es distinta de la que se ve (la app avisa varias veces por canción)
            string artKey = art != null ? artHash : "none";
            if (artKey != _artKey)
            {
                _artKey = artKey;
                ArtSmallPlaceholder.Visibility = ArtBigPlaceholder.Visibility =
                    art == null ? Visibility.Visible : Visibility.Collapsed;
                Brush? small = art != null ? new ImageBrush(art) { Stretch = Stretch.UniformToFill } : null;
                CrossFade(ArtSmallSlot, small, 450);
                CrossFade(ArtBigSlot, small, 450);
                var blurred = art != null ? BlurredBackdrop(art) : null;
                CrossFade(BackdropSlot, blurred != null
                    ? new ImageBrush(blurred) { Stretch = Stretch.UniformToFill }
                    : null, 900);
                _artLight = blurred != null ? Lightness(blurred) : 0;
                ApplyDim(900);
                _artAccent = art != null ? AccentFrom(art) : Colors.White;
                SetAccent(WaveColor());
            }

            _hasMedia = true;

            string key = title + "|" + artist;
            bool changed = key != _trackKey;
            bool firstTrack = _trackKey == "";
            _trackKey = key;
            _ = DetectSiteAsync(s, title);

            UpdateVisibility();
            if (changed) RecheckSoon();
            if (changed && _lyricsOpen) _ = LoadLyricsAsync();
            else if (changed && !firstTrack && _hasMedia && _shown) Peek();
        }
        catch (Exception error)
        {
            // La app de origen puede cerrarse en medio de la lectura; solo se apunta
            Log.Error("Medios: leer la canción", error);
        }
    }

    /// <summary>Apple Music a veces manda la carátula correcta un poco después del título: se vuelve a mirar.</summary>
    private void RecheckSoon()
    {
        _recheckTimer.Stop();
        _recheckTimer.Start();
    }

    /// <summary>Solo se oculta la isla si sigue sin haber música pasados 2 segundos.</summary>
    private void MediaMaybeGone()
    {
        if (!_hasMedia) { UpdateVisibility(); return; }
        if (!_mediaGoneTimer.IsEnabled) _mediaGoneTimer.Start();
    }

    private void RefreshPlayback()
    {
        var info = _session?.GetPlaybackInfo();
        _playing = info?.PlaybackStatus == PlaybackStatus.Playing;

        _playGeo ??= (Geometry)FindResource("PlayGeo");
        _pauseGeo ??= (Geometry)FindResource("PauseGeo");
        var icon = _playing ? _pauseGeo : _playGeo;
        if (!ReferenceEquals(PlayIcon.Data, icon)) PlayIcon.Data = icon;
        PrevBtn.IsEnabled = info?.Controls.IsPreviousEnabled ?? false;
        NextBtn.IsEnabled = info?.Controls.IsNextEnabled ?? false;
        PlayBtn.IsEnabled = info != null && (info.Controls.IsPlayPauseToggleEnabled || info.Controls.IsPlayEnabled || info.Controls.IsPauseEnabled);

        UpdateProgress();
        UpdateRenderLoop();
    }

    private void RefreshTimeline()
    {
        var t = _session?.GetTimelineProperties();
        if (t == null)
        {
            _duration = TimeSpan.Zero;
        }
        else
        {
            _position = t.Position;
            _duration = t.EndTime - t.StartTime;
            _positionUpdated = t.LastUpdatedTime;
        }
        UpdateProgress();
    }

    private TimeSpan CurrentPosition()
    {
        var pos = _position;
        if (_playing)
        {
            var elapsed = DateTimeOffset.Now - _positionUpdated;
            if (elapsed > TimeSpan.Zero && elapsed < TimeSpan.FromHours(12)) pos += elapsed;
        }
        if (_duration > TimeSpan.Zero && pos > _duration) pos = _duration;
        return pos < TimeSpan.Zero ? TimeSpan.Zero : pos;
    }

    private void UpdateProgress(bool animate = true)
    {
        UpdateCompactProgress();
        if (_progDragging) return; // no pisar la vista previa mientras se arrastra
        if (!_expanded) return;    // cerrada no se ve: se actualiza al abrirse

        // Entre canciones la duración llega a 0 por un instante: la barra se queda
        // donde está y solo se recalcula cuando llega la duración nueva.
        if (_duration <= TimeSpan.Zero) return;

        var pos = CurrentPosition();
        PosText.Text = Format(pos);
        EndText.Text = "-" + Format(_duration - pos);
        SyncFill(pos, animate);
    }

    /// <summary>La rayita de la píldora cerrada. Avanza tan despacio que basta moverla cada medio segundo.</summary>
    private void UpdateCompactProgress()
    {
        if (_expanded || _duration <= TimeSpan.Zero) return;
        CompactProgress.Visibility = Visibility.Visible;
        CompactFill.Width = CompactProgress.Width * Math.Clamp(CurrentPosition() / _duration, 0, 1);
    }

    private bool _fillRunning;   // el relleno avanza solo (canción sonando)
    private long _fillSlideUntil; // mientras se desliza tras un salto, no se interrumpe

    /// <summary>
    /// El relleno avanza de forma continua hasta el final de la canción con una animación lineal,
    /// en lugar de dar saltos cada medio segundo. Solo se recalcula si se desvía de lo que
    /// informa la app (pausa, adelantar, cambio de canción). Los saltos grandes se deslizan.
    /// </summary>
    private void SyncFill(TimeSpan pos, bool slideBigJumps)
    {
        double w = ProgressTrack.ActualWidth;
        if (w <= 0 || _duration <= TimeSpan.Zero) return;

        double min = ProgressFill.Height;
        double total = _duration.TotalSeconds;
        double At(double seconds) => Math.Clamp(w * seconds / total, min, w);

        double now = At(pos.TotalSeconds);
        double current = ProgressFill.Width; // valor animado actual
        bool valid = !double.IsNaN(current);

        // Ya va bien encaminado (o está terminando de deslizarse): no se toca, así no hay tirones
        bool sameState = _fillRunning == _playing;
        if (valid && sameState && Math.Abs(now - current) < 3) return;
        if (sameState && Environment.TickCount64 < _fillSlideUntil) return;

        var anim = new DoubleAnimationUsingKeyFrames();
        double t0 = 0;
        if (slideBigJumps && valid)
        {
            // Corrección o salto: se desliza (0,3 s si es pequeño, 0,45 s si es grande)
            // hasta donde estará la canción en ese momento; nunca salta de golpe
            t0 = Math.Abs(now - current) >= 20 ? 0.45 : 0.3;
            _fillSlideUntil = Environment.TickCount64 + (long)(t0 * 1000);
            double landing = _playing ? At(pos.TotalSeconds + t0) : now;
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(landing, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t0)),
                new CubicEase { EasingMode = EasingMode.EaseInOut }));
        }
        else
        {
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(now, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        }

        double remaining = total - pos.TotalSeconds - t0;
        if (_playing && remaining > 0)
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(w, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t0 + remaining))));

        ProgressFill.BeginAnimation(WidthProperty, anim);
        _fillRunning = _playing;
    }

    /// <summary>Pone el relleno en un ancho fijo, sin animación.</summary>
    private void SetFillNow(double width)
    {
        ProgressFill.BeginAnimation(WidthProperty, null);
        ProgressFill.Width = width;
        _fillRunning = false;
        _fillSlideUntil = 0;
    }

    private static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    private static async Task<(BitmapSource? Image, string Hash)> LoadThumbnailAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var ras = await reference.OpenReadAsync();
            using var src = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await src.CopyToAsync(ms);
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(ms.GetBuffer().AsSpan(0, (int)ms.Length)));
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 160;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return (bmp, hash);
        }
        catch
        {
            return (null, "");
        }
    }

    // ───────────────────────── Controles ─────────────────────────

    private async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_session != null) await TryAsync(_session.TryTogglePlayPauseAsync());
    }

    private async void Prev_Click(object sender, RoutedEventArgs e)
    {
        if (_session != null) await TryAsync(_session.TrySkipPreviousAsync());
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_session != null) await TryAsync(_session.TrySkipNextAsync());
    }

    // Arrastrar la barra: mientras se arrastra solo se muestra la vista previa;
    // al soltar se salta a ese punto.
    private bool _progDragging;
    private string _artKey = "";
    private TimeSpan _progPreview;

    private void ProgressTrack_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_duration <= TimeSpan.Zero || ProgressTrack.ActualWidth <= 0) return;
        _progDragging = true;
        SetFillNow(ProgressFill.Width);
        ProgressTrack.CaptureMouse();
        SetProgressThick(true);
        PreviewProgress(e.GetPosition(ProgressTrack).X);
        e.Handled = true;
    }

    private void ProgressTrack_MouseMove(object sender, MouseEventArgs e)
    {
        if (_progDragging) PreviewProgress(e.GetPosition(ProgressTrack).X);
    }

    private async void ProgressTrack_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_progDragging) return;
        PreviewProgress(e.GetPosition(ProgressTrack).X);
        var target = _progPreview;
        _progDragging = false;
        ProgressTrack.ReleaseMouseCapture();
        if (!ProgressTrack.IsMouseOver) SetProgressThick(false);
        await SeekAsync(target);
    }

    private void ProgressTrack_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_progDragging) return; // se perdió el arrastre sin soltar: no saltar
        _progDragging = false;
        SetProgressThick(false);
        UpdateProgress();
    }

    private void ProgressTrack_MouseEnter(object sender, MouseEventArgs e) => SetProgressThick(true);

    private void ProgressTrack_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_progDragging) SetProgressThick(false);
    }

    private void PreviewProgress(double x)
    {
        double w = ProgressTrack.ActualWidth;
        double ratio = Math.Clamp(x / w, 0, 1);
        _progPreview = TimeSpan.FromTicks((long)(_duration.Ticks * ratio));
        ProgressFill.Width = Math.Max(ProgressFill.Height, w * ratio);
        PosText.Text = Format(_progPreview);
        EndText.Text = "-" + Format(_duration - _progPreview);
    }

    private void SetProgressThick(bool thick)
    {
        double h = thick ? 7 : 4;
        ProgressBg.Height = ProgressFill.Height = h;
        ProgressBg.CornerRadius = ProgressFill.CornerRadius = new CornerRadius(h / 2);
        ProgressFill.Background = thick ? FillActive : FillIdle;
    }

    private async Task SeekAsync(TimeSpan target)
    {
        if (_session == null) return;
        _position = target;
        _positionUpdated = DateTimeOffset.Now;
        _activeLine = -2;
        UpdateProgress();

        var session = _session;
        bool native = false;
        try { native = session.GetPlaybackInfo()?.Controls.IsPlaybackPositionEnabled ?? false; } catch { }

        if (native)
        {
            await TryAsync(session.TryChangePlaybackPositionAsync(target.Ticks));
            return;
        }

        // Apps como Apple Music no aceptan que se les cambie la posición desde fuera:
        // se mueve su propia barra de progreso mediante la accesibilidad de Windows.
        string aumid = session.SourceAppUserModelId;
        double seconds = target.TotalSeconds, total = _duration.TotalSeconds;
        bool moved = await Task.Run(() => AppScrubber.TrySeek(aumid, seconds, total));
        if (!moved) await TryAsync(session.TryChangePlaybackPositionAsync(target.Ticks));
    }

    // ───────────────────────── Aleatorio y repetir ─────────────────────────

    private bool _shuffleOn, _modesViaApp;
    private int _repeatMode; // 0 = no, 1 = todo, 2 = una

    /// <summary>
    /// Lee el estado de aleatorio y repetir. Primero por Windows; si la app no lo ofrece
    /// (Apple Music), mirando sus propios botones.
    /// </summary>
    private async void RefreshModes()
    {
        var s = _session;
        if (s == null) { SetModesVisible(false); return; }
        try
        {
            var info = s.GetPlaybackInfo();
            if (info != null && (info.Controls.IsShuffleEnabled || info.Controls.IsRepeatEnabled))
            {
                _modesViaApp = false;
                _shuffleOn = info.IsShuffleActive ?? false;
                _repeatMode = info.AutoRepeatMode switch
                {
                    Windows.Media.MediaPlaybackAutoRepeatMode.List => 1,
                    Windows.Media.MediaPlaybackAutoRepeatMode.Track => 2,
                    _ => 0,
                };
                SetModesVisible(true);
                return;
            }
        }
        catch { }

        string aumid = s.SourceAppUserModelId;
        var st = await Task.Run(() => AppScrubber.ReadModes(aumid));
        if (!ReferenceEquals(s, _session)) return;
        _modesViaApp = st.Available;
        _shuffleOn = st.Shuffle;
        _repeatMode = st.Repeat;
        SetModesVisible(st.Available);
    }

    private void SetModesVisible(bool visible)
    {
        ShuffleBtn.Visibility = RepeatBtn.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        UpdateModeLooks();
    }

    private void UpdateModeLooks()
    {
        ShuffleBtn.Foreground = _shuffleOn ? ModeOn : LyricsBtnOffFg;
        ShuffleDot.Visibility = _shuffleOn ? Visibility.Visible : Visibility.Hidden;
        ShuffleBtn.ToolTip = _shuffleOn ? "Aleatorio: activado" : "Aleatorio: desactivado";
        RepeatBtn.Foreground = _repeatMode > 0 ? ModeOn : LyricsBtnOffFg;
        RepeatDot.Visibility = _repeatMode > 0 ? Visibility.Visible : Visibility.Hidden;
        RepeatOne.Visibility = _repeatMode == 2 ? Visibility.Visible : Visibility.Collapsed;
        RepeatBtn.ToolTip = _repeatMode switch { 1 => "Repetir todo", 2 => "Repetir una", _ => "No repetir" };
    }

    private async void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        var s = _session;
        if (s == null) return;
        _shuffleOn = !_shuffleOn;
        UpdateModeLooks();
        if (_modesViaApp) { string a = s.SourceAppUserModelId; await Task.Run(() => AppScrubber.ToggleShuffle(a)); }
        else await TryAsync(s.TryChangeShuffleActiveAsync(_shuffleOn));
        await Task.Delay(400);
        RefreshModes();
    }

    private async void Repeat_Click(object sender, RoutedEventArgs e)
    {
        var s = _session;
        if (s == null) return;
        _repeatMode = (_repeatMode + 1) % 3;
        UpdateModeLooks();
        if (_modesViaApp) { string a = s.SourceAppUserModelId; await Task.Run(() => AppScrubber.CycleRepeat(a)); }
        else await TryAsync(s.TryChangeAutoRepeatModeAsync(_repeatMode switch
        {
            1 => Windows.Media.MediaPlaybackAutoRepeatMode.List,
            2 => Windows.Media.MediaPlaybackAutoRepeatMode.Track,
            _ => Windows.Media.MediaPlaybackAutoRepeatMode.None,
        }));
        await Task.Delay(400);
        RefreshModes();
    }

    private static async Task TryAsync(IAsyncOperationBool op)
    {
        try { await op; } catch { }
    }

    // ───────────────────────── Abrir la app de origen ─────────────────────────

    private void OpenApp_Click(object sender, RoutedEventArgs e)
    {
        string? aumid = _session?.SourceAppUserModelId;
        if (string.IsNullOrEmpty(aumid)) return;

        IntPtr hwnd;
        using (var proc = FindSourceProcess(aumid)) hwnd = proc?.MainWindowHandle ?? IntPtr.Zero;
        if (hwnd != IntPtr.Zero)
        {
            BringToFront(hwnd);
        }
        else
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{aumid}") { UseShellExecute = true }); }
            catch { }
        }

        if (!_lyricsOpen) SetExpanded(false);
    }

    internal static Process? FindSourceProcess(string aumid)
    {
        string key = NormalizeAppId(aumid);
        int self = Environment.ProcessId;
        Process? found = null;
        foreach (var p in Process.GetProcesses())
        {
            if (found == null)
            {
                try
                {
                    string name = NormalizeAppId(p.ProcessName);
                    if (p.Id != self && name.Length >= 4 && (key.Contains(name) || name.Contains(key)) &&
                        p.MainWindowHandle != IntPtr.Zero)
                    {
                        found = p;
                        continue;
                    }
                }
                catch { }
            }
            p.Dispose();
        }
        return found;
    }

    /// <summary>"AppleInc.AppleMusicWin_xxx!App" → "appleincapplemusicwin"; "Spotify.exe" → "spotify"</summary>
    private static string NormalizeAppId(string id)
    {
        string s = id.ToLowerInvariant();
        int bang = s.IndexOf('!');
        if (bang >= 0)
        {
            s = s[..bang];
            int us = s.LastIndexOf('_');
            if (us > 0) s = s[..us];
        }
        if (s.EndsWith(".exe")) s = s[..^4];
        return new string(s.Where(char.IsLetterOrDigit).ToArray());
    }

    private static void BringToFront(IntPtr hwnd)
    {
        if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
        var fg = Native.GetForegroundWindow();
        uint fgThread = Native.GetWindowThreadProcessId(fg, out _);
        uint me = Native.GetCurrentThreadId();
        bool attached = fgThread != me && Native.AttachThreadInput(me, fgThread, true);
        Native.SetForegroundWindow(hwnd);
        Native.BringWindowToTop(hwnd);
        if (attached) Native.AttachThreadInput(me, fgThread, false);
    }

    /// <summary>Muestra "Reproduciendo desde Apple Music" (o la app que sea) encima del título.</summary>
    private async Task LoadSourceNameAsync(string? aumid)
    {
        if (string.IsNullOrEmpty(aumid))
        {
            SourceText.Visibility = Visibility.Collapsed;
            return;
        }
        string guess = FriendlyAppName(aumid, null);
        SetSourceText(guess);

        // El nombre "bonito" que la propia app declara (p. ej. "Google Chrome")
        string? described = await Task.Run(() =>
        {
            try
            {
                using var p = FindSourceProcess(aumid);
                string? path = p?.MainModule?.FileName;
                if (path == null) return null;
                var info = FileVersionInfo.GetVersionInfo(path);
                return string.IsNullOrWhiteSpace(info.FileDescription) ? info.ProductName : info.FileDescription;
            }
            catch { return null; }
        });

        if (_session?.SourceAppUserModelId != aumid) return;
        SetSourceText(_siteName ?? FriendlyAppName(aumid, described));
    }

    private string? _siteName; // la página, si suena en un navegador ("YouTube")
    private string _siteKey = "";

    /// <summary>En un navegador, cambia "Google Chrome" por la página que está sonando.</summary>
    private async Task DetectSiteAsync(Session s, string title)
    {
        string aumid = s.SourceAppUserModelId;
        if (!BrowserSite.IsBrowser(aumid) || title == _siteKey) return;
        _siteKey = title;

        string? site = await Task.Run(() => BrowserSite.Detect(aumid, title));
        if (site == null)
        {
            // La pestaña a veces tarda un poco en ponerse el título nuevo
            await Task.Delay(1500);
            site = await Task.Run(() => BrowserSite.Detect(aumid, title));
        }
        if (!ReferenceEquals(s, _session) || title != _siteKey) return;

        _siteName = site;
        SetSourceText(site ?? FriendlyAppName(aumid, null));
    }

    private void SetSourceText(string app)
    {
        SourceText.Text = "Reproduciendo desde " + app;
        SourceText.ToolTip = "Abrir " + app;
        SourceText.Visibility = Visibility.Visible;
    }

    /// <summary>"AppleMusic.exe" → "Apple Music", "chrome" → "Google Chrome"…</summary>
    private static string FriendlyAppName(string aumid, string? described)
    {
        string id = NormalizeAppId(aumid);
        if (id.Contains("applemusic")) return "Apple Music";
        if (id.Contains("spotify")) return "Spotify";
        if (id.Contains("msedge")) return "Microsoft Edge";
        if (id.Contains("chrome")) return "Google Chrome";
        if (id.Contains("firefox")) return "Firefox";
        if (id.Contains("opera")) return "Opera";
        if (id.Contains("brave")) return "Brave";
        if (id.Contains("zunemusic") || id.Contains("mediaplayer")) return "Reproductor multimedia";
        if (id.Contains("vlc")) return "VLC";
        if (id.Contains("tidal")) return "TIDAL";
        if (id.Contains("deezer")) return "Deezer";
        if (!string.IsNullOrWhiteSpace(described)) return described.Trim();
        // Último recurso: el nombre técnico, algo más legible
        string raw = aumid.Split('!')[0];
        if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) raw = raw[..^4];
        int dot = raw.LastIndexOf('.');
        if (dot >= 0 && dot < raw.Length - 1) raw = raw[(dot + 1)..];
        int us = raw.IndexOf('_');
        if (us > 0) raw = raw[..us];
        return raw;
    }

    private void SourceText_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenApp_Click(sender, e);
    }

    private void SourceText_MouseEnter(object sender, MouseEventArgs e) => SourceText.Foreground = Brushes.White;
    private void SourceText_MouseLeave(object sender, MouseEventArgs e) => SourceText.Foreground = SourceDim;
    private static readonly Brush SourceDim = Frozen(new SolidColorBrush(Color.FromArgb(0x73, 255, 255, 255)));

    // ───────────────────────── Volumen ─────────────────────────

    private void OnVolume(float v, bool muted)
    {
        bool changed = Math.Abs(v - _volume) > 0.001 || muted != _muted;
        _volume = v;
        _muted = muted;
        UpdateVolumeUi();
        if (changed && _volumeReady && _shown && !_expanded) ShowVolumeMini();
    }

    private void UpdateVolumeUi()
    {
        double level = _muted ? 0 : _volume;
        string glyph = _muted || _volume <= 0.001 ? "" : _volume < 0.34 ? "" : _volume < 0.67 ? "" : "";
        VolumeMiniGlyph.Text = glyph;
        MuteX.Visibility = _muted || _volume <= 0.001 ? Visibility.Visible : Visibility.Collapsed;
        MuteBtn.ToolTip = _muted ? "Activar sonido" : "Silenciar";
        if (VolumeTrack.ActualWidth > 0) VolumeFill.Width = Math.Max(level > 0 ? 5 : 0, VolumeTrack.ActualWidth * level);
        VolumeMiniFill.Width = 56 * level;
    }

    private void SetVolume(double v)
    {
        _volume = (float)Math.Clamp(v, 0, 1);
        _audio.Volume = _volume;
        if (_muted && _volume > 0) { _muted = false; _audio.Muted = false; }
        UpdateVolumeUi();
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        _muted = !_muted;
        _audio.Muted = _muted;
        UpdateVolumeUi();
    }

    private void VolumeTrack_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _volDragging = true;
        VolumeTrack.CaptureMouse();
        SetVolume(e.GetPosition(VolumeTrack).X / VolumeTrack.ActualWidth);
    }

    private void VolumeTrack_MouseMove(object sender, MouseEventArgs e)
    {
        if (_volDragging) SetVolume(e.GetPosition(VolumeTrack).X / VolumeTrack.ActualWidth);
    }

    private void VolumeTrack_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _volDragging = false;
        VolumeTrack.ReleaseMouseCapture();
    }

    private void Island_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!S.WheelVolume) return;
        SetVolume(_volume + e.Delta / 120.0 * S.WheelStep / 100);
        if (!_expanded) ShowVolumeMini();
        e.Handled = true;
    }

    private void ShowVolumeMini()
    {
        if (_noticeActive) return;
        if (_tucked) SetTucked(false);
        _lastActivity = Environment.TickCount64;
        Fade(EqSmall, 0, 120, 0);
        Fade(CompactText, 0, 120, 0); // la barra de volumen necesita ese sitio
        Fade(VolumeMini, 1, 160, 0);
        _volumeMiniTimer.Stop();
        _volumeMiniTimer.Start();
    }

    private void HideVolumeMini()
    {
        Fade(VolumeMini, 0, 200, 0);
        Fade(EqSmall, 1, 200, 80);
        Fade(CompactText, 1, 200, 80);
    }

    // ───────────────────────── Letra ─────────────────────────

    private void Lyrics_Click(object sender, RoutedEventArgs e) => SetLyricsOpen(!_lyricsOpen);

    private void Collapse_Click(object sender, RoutedEventArgs e)
    {
        SetLyricsOpen(false);
        _mouseOver = false;
        SetExpanded(false);
    }

    private void SetLyricsOpen(bool open)
    {
        if (_lyricsOpen == open) return;
        _lyricsOpen = open;

        LyricsPane.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        LyricsBtn.Foreground = open ? ModeOn : LyricsBtnOffFg;
        LyricsDot.Visibility = open ? Visibility.Visible : Visibility.Hidden;

        _shrinkTimer.Stop();
        if (open) { Width = WindowLyricsW * S.Scale; PlaceWindow(); }
        else _shrinkTimer.Start(); // achica la ventana cuando termine la animación

        if (open)
        {
            _peekTimer.Stop();
            _collapseTimer.Stop();
            SetExpanded(true, force: true);
            UpdateRenderLoop();
            _ = LoadLyricsAsync();
        }
        else
        {
            SetExpanded(_expanded, force: true);
            UpdateRenderLoop();
            if (!_mouseOver) { _collapseTimer.Stop(); _collapseTimer.Start(); }
        }
    }

    private async Task LoadLyricsAsync()
    {
        string key = _trackKey;
        if (key == _lyricsKey && _lyrics != null) { _activeLine = -2; return; }
        _lyricsKey = key;
        _lyrics = null;
        _scrollHoldUntil = 0;
        OffsetBox.Visibility = Visibility.Collapsed;
        _lyricBlocks.Clear();
        LyricsStack.Children.Clear();
        LyricsShift.BeginAnimation(TranslateTransform.YProperty, null);
        LyricsShift.Y = 0;
        _activeLine = -2;
        LyricsStatus.Text = "Buscando letra…";
        LyricsStatus.Visibility = Visibility.Visible;

        // Justo al cambiar de canción la duración que se conoce aún puede ser la anterior, y de ella
        // depende elegir la versión de la letra: se espera un momento antes de buscarla
        if (!LyricsService.IsStored(_title, _artist, _album))
        {
            await Task.Delay(700);
            if (key != _trackKey || key != _lyricsKey) return;
            RefreshTimeline();
        }

        var result = await LyricsService.GetAsync(_title, _artist, _album, _duration.TotalSeconds);
        if (key != _trackKey) return;

        if (result == null)
        {
            LyricsStatus.Text = "No encontré la letra de esta canción";
            _lyricsKey = "";
            return;
        }
        if (result.Instrumental || result.Lines.Count == 0)
        {
            LyricsStatus.Text = "♪  Instrumental  ♪";
            return;
        }

        if (result.Synced)
            result = new LyricsResult { Lines = LyricsService.WithGaps(result.Lines), Synced = true };
        _lyrics = result;
        _lyricsByWord = result.Lines.Any(l => l.Words != null);
        _lyricBlocks.Clear();
        LyricsStack.Children.Clear();
        LyricsStatus.Visibility = Visibility.Collapsed;
        _trackOffset = TrackOffsets.Get(key);
        OffsetBox.Visibility = result.Synced ? Visibility.Visible : Visibility.Collapsed;
        ShowTrackOffset();

        foreach (var line in result.Lines)
        {
            bool empty = string.IsNullOrWhiteSpace(line.Text);
            var tb = new LyricText(
                empty ? (result.Synced ? "♪" : "") : line.Text,
                (FontFamily)FindResource(result.Synced ? "SFBold" : "SFSemibold"),
                result.Synced ? FontWeights.Bold : FontWeights.SemiBold,
                result.Synced ? S.LyricsSize : S.LyricsSize - 1.5,
                result.Synced ? LyricDim : Color.FromArgb(0xD9, 255, 255, 255),
                result.Synced ? line : null)
            {
                Margin = new Thickness(0, result.Synced ? 4 : 2, 0, result.Synced ? 4 : 2),
            };
            if (result.Synced)
            {
                var t = line.Time;
                tb.Cursor = Cursors.Hand;
                tb.MouseLeftButtonUp += async (_, _) => { _scrollHoldUntil = 0; await SeekAsync(t); };
            }
            _lyricBlocks.Add(tb);
            LyricsStack.Children.Add(tb);
        }

        LyricsShift.Y = SnapY(result.Synced ? LyricsArea.ActualHeight * 0.4 : 10);
    }

    private void UpdateLyrics()
    {
        if (!_lyricsOpen || _lyrics == null || !_lyrics.Synced || _lyricBlocks.Count == 0) return;

        var pos = LyricsPosition();
        int idx = -1;
        var lines = _lyrics.Lines;
        for (int i = 0; i < lines.Count && lines[i].Time <= pos; i++) idx = i;
        if (idx != _activeLine)
        {
            // La línea que suena en blanco (o llenándose palabra a palabra), el resto en gris
            for (int i = 0; i < _lyricBlocks.Count; i++)
            {
                var line = _lyricBlocks[i];
                if (i != idx) line.StopSinging(LyricDim, TimeSpan.FromMilliseconds(350));
                else if (line.Fills) { line.FadeTo(LyricDim, TimeSpan.FromMilliseconds(220)); line.Sing(pos); }
                else line.FadeTo(Colors.White, TimeSpan.FromMilliseconds(220));
            }
            _activeLine = idx;
            _needScroll = true;
        }

        // Si se está leyendo otra parte con la rueda, no se le mueve la letra
        if (!_needScroll || Environment.TickCount64 < _scrollHoldUntil) return;
        _needScroll = false;

        var target = _lyricBlocks[Math.Max(idx, 0)];

        LyricsStack.UpdateLayout();
        double top = target.TranslatePoint(new Point(0, 0), LyricsStack).Y;
        double y = SnapY(LyricsArea.ActualHeight * 0.4 - (top + target.ActualHeight / 2));
        ScrollLyricsTo(y);
    }

    /// <summary>
    /// La letra de LRCLIB suele ir atrasada respecto a lo que se oye: se adelanta lo que diga Ajustes,
    /// más la corrección propia de esta canción.
    /// </summary>
    private TimeSpan LyricsPosition() => CurrentPosition() + TimeSpan.FromSeconds(
        (_lyricsByWord ? S.WordLyricsOffset : S.LyricsOffset) + _trackOffset);

    private void SingActiveLine()
    {
        if (_lyrics is { Synced: true } && _activeLine >= 0 && _activeLine < _lyricBlocks.Count)
            _lyricBlocks[_activeLine].Sing(LyricsPosition());
    }

    private void OffsetUp_Click(object sender, RoutedEventArgs e) => SetTrackOffset(_trackOffset + 0.1);
    private void OffsetDown_Click(object sender, RoutedEventArgs e) => SetTrackOffset(_trackOffset - 0.1);
    private void OffsetReset_Click(object sender, RoutedEventArgs e) => SetTrackOffset(0);

    private void SetTrackOffset(double seconds)
    {
        _trackOffset = Math.Round(Math.Clamp(seconds, -15, 15), 1);
        TrackOffsets.Set(_lyricsKey, _trackOffset);
        _scrollHoldUntil = 0;
        _activeLine = -2;
        ShowTrackOffset();
    }

    private void ShowTrackOffset() =>
        OffsetText.Text = (_trackOffset > 0 ? "+" : "") + _trackOffset.ToString("0.0");

    /// <summary>
    /// Mientras la isla se abre, el área de la letra todavía está creciendo: si la línea activa se
    /// centró con la altura de ese momento, queda demasiado arriba. Al cambiar de tamaño se recoloca.
    /// </summary>
    private void LyricsArea_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.HeightChanged) return;
        LyricsMask.EndPoint = new Point(0, e.NewSize.Height);
        _activeLine = -2;
    }

    /// <summary>Redondea a píxeles reales de pantalla para que el texto no quede a medio píxel (borroso).</summary>
    private double SnapY(double y)
    {
        double s = VisualTreeHelper.GetDpi(this).DpiScaleY * S.Scale;
        return Math.Round(y * s) / s;
    }

    /// <summary>
    /// Desliza la letra y, al terminar, suelta la animación: WPF dibuja el texto en movimiento con
    /// menos calidad, y si la animación queda "sostenida" la letra nunca vuelve a verse nítida.
    /// </summary>
    private void ScrollLyricsTo(double y)
    {
        var anim = new DoubleAnimation(y, TimeSpan.FromMilliseconds(500))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        anim.Completed += (_, _) =>
        {
            if (LyricsShift.HasAnimatedProperties && Math.Abs(LyricsShift.Y - y) > 0.01) return; // la reemplazó otra
            LyricsShift.BeginAnimation(TranslateTransform.YProperty, null);
            LyricsShift.Y = y;
        };
        LyricsShift.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    private void Lyrics_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_lyricBlocks.Count == 0) return;
        double current = LyricsShift.Y;
        LyricsShift.BeginAnimation(TranslateTransform.YProperty, null);
        double minY = Math.Min(0, LyricsArea.ActualHeight * 0.5 - LyricsStack.ActualHeight);
        LyricsShift.Y = SnapY(Math.Clamp(current + e.Delta * 0.6, minY, LyricsArea.ActualHeight * 0.4));
        _scrollHoldUntil = Environment.TickCount64 + 4000; // 4 s sin tocar y vuelve a seguir la canción
        _needScroll = true;
    }

    // ───────────────────────── Animaciones ─────────────────────────

    private void Island_MouseEnter(object sender, MouseEventArgs e)
    {
        _mouseOver = true;
        _collapseTimer.Stop();
        _peekTimer.Stop();
        if (_tucked) SetTucked(false);
        if (_shown && _hasMedia && S.OpenOnHover) SetExpanded(true);
    }

    private void Island_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_noticeActive) { EndNotice(); e.Handled = true; return; }
        if (!_shown || _expanded || !_hasMedia) return;
        _peekTimer.Stop();
        SetExpanded(true);
        e.Handled = true;
    }

    private void Island_MouseLeave(object sender, MouseEventArgs e)
    {
        _mouseOver = false;
        _lastActivity = Environment.TickCount64;
        if (_lyricsOpen) return; // con la letra abierta la isla se queda fija
        _collapseTimer.Stop();
        _collapseTimer.Start();
    }

    private void Peek()
    {
        if (_mouseOver || _lyricsOpen || !S.PeekOnTrackChange) return;
        if (_tucked) SetTucked(false);
        SetExpanded(true);
        _peekTimer.Stop();
        _peekTimer.Start();
    }

    private void SetExpanded(bool expand, bool force = false)
    {
        if (_expanded == expand && !force) return;
        bool wasExpanded = _expanded;
        _expanded = expand;
        if (expand && _noticeActive)
        {
            _noticeActive = false;
            _noticeTimer.Stop();
            Fade(NoticePanel, 0, 90, 0);
        }
        if (!expand) _lastActivity = Environment.TickCount64;
        UpdateBubble();
        if (!expand && _pendingNotice != null)
        {
            var pending = _pendingNotice;
            _pendingNotice = null;
            // Un aviso de hace más de 5 minutos ya no tiene sentido
            if (Environment.TickCount64 - _pendingNoticeAt < 300000)
                Dispatcher.BeginInvoke(pending, DispatcherPriority.Background);
        }

        double h = expand ? ExpandedH : CompactH;
        double w = !expand ? CompactW : _lyricsOpen ? ExpandedLyricsW : ExpandedW;
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = expand ? 0.3 : 0.2 };
        var dur = TimeSpan.FromMilliseconds(expand ? 450 : 340);

        Island.BeginAnimation(WidthProperty, new DoubleAnimation(w, dur) { EasingFunction = ease });
        Island.BeginAnimation(HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease });
        Island.CornerRadius = new CornerRadius(expand ? ExpandedR : CompactR);

        if (expand != wasExpanded)
        {
            Fade(CompactPanel, expand ? 0 : 1, expand ? 90 : 220, expand ? 0 : 160);
            Fade(ExpandedPanel, expand ? 1 : 0, expand ? 260 : 90, expand ? 140 : 0);
            Fade(BackdropLayer, expand ? 1 : 0, expand ? 380 : 200, 0);
        }
        ExpandedPanel.IsHitTestVisible = expand;
        if (!expand && wasExpanded) SetFillNow(ProgressFill.Width);

        if (expand && !wasExpanded) RefreshModes();

        // Al abrirse, la barra aparece ya en su sitio (sin deslizarse desde donde se quedó)
        if (expand) Dispatcher.InvokeAsync(() => { UpdateProgress(animate: wasExpanded); UpdateVolumeUi(); }, DispatcherPriority.Loaded);
    }

    private static void Fade(UIElement el, double to, int ms, int delayMs)
    {
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void UpdateVisibility()
    {
        bool show = (_hasMedia || _noticeActive) && !_fullscreen;
        UpdateBubble();
        if (show == _shown) return;
        _shown = show;

        var dur = TimeSpan.FromMilliseconds(show ? 420 : 250);
        IEasingFunction ease = show
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 }
            : new QuadraticEase { EasingMode = EasingMode.EaseIn };

        Island.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 200 : 220)));
        IslandScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(show ? 1 : 0.6, dur) { EasingFunction = ease });
        IslandScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(show ? 1 : 0.6, dur) { EasingFunction = ease });
        Island.IsHitTestVisible = show;
        UpdateRenderLoop();

        if (!show)
        {
            SetLyricsOpen(false);
            SetExpanded(false);
            if (_tucked) SetTucked(false);
        }
        UpdateBubble();
    }

    // ───────────────────────── Ondas (sincronizadas con el audio) ─────────────────────────

    private void BuildEqualizer(Panel host, int offset, double barWidth, double height)
    {
        for (int i = 0; i < 4; i++)
        {
            var bar = new Rectangle
            {
                Width = barWidth,
                Height = height,
                RadiusX = barWidth / 2,
                RadiusY = barWidth / 2,
                Margin = new Thickness(1.2, 0, 1.2, 0),
                Fill = new SolidColorBrush(_accent),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(1, 0.22),
                VerticalAlignment = VerticalAlignment.Center
            };
            host.Children.Add(bar);
            _eqBars[offset + i] = bar;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!_shown) return;

        if (_lyricsOpen) SingActiveLine(); // en cada cuadro, para que el relleno avance suave

        // ~30 fps es suficiente para las ondas y gasta la mitad
        long now = Environment.TickCount64;
        if (now - _lastEqTick < 32) return;
        _lastEqTick = now;

        bool live = _playing && _audio.IsReceiving;
        for (int b = 0; b < 4; b++)
        {
            float target = live ? _audio.Levels[b] : 0f;
            float cur = _shownLevels[b];
            float next = cur + (target - cur) * (target > cur ? 0.7f : 0.3f);
            if (Math.Abs(next - cur) < 0.004f) continue; // sin cambio visible: no redibujar
            _shownLevels[b] = next;

            double sy = 0.22 + 0.78 * next;
            ((ScaleTransform)_eqBars[b].RenderTransform).ScaleY = sy;
            ((ScaleTransform)_eqBars[b + 4].RenderTransform).ScaleY = sy;
        }

        if (_lyricsOpen && now - _lastLyricsTick > 30)
        {
            _lastLyricsTick = now;
            UpdateLyrics();
        }

        // En pausa, cuando las barras ya bajaron, se suelta el bucle
        if (!_playing && !_lyricsOpen && BarsAtRest()) UpdateRenderLoop();
    }

    /// <summary>
    /// Funde la imagen nueva sobre la anterior: cada hueco tiene dos capas que se turnan.
    /// </summary>
    private static void CrossFade(Grid slot, Brush? brush, int ms)
    {
        var a = (Border)slot.Children[0];
        var b = (Border)slot.Children[1];
        Border top = Panel.GetZIndex(b) >= Panel.GetZIndex(a) ? b : a;
        Border under = ReferenceEquals(top, a) ? b : a;
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseInOut };

        if (brush == null)
        {
            top.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
            under.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
            return;
        }

        // La capa de abajo recibe la imagen nueva, sube encima y aparece poco a poco
        under.BeginAnimation(OpacityProperty, null);
        under.Opacity = 0;
        under.Background = brush;
        Panel.SetZIndex(under, 1);
        Panel.SetZIndex(top, 0);
        under.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
        // La anterior se retira cuando la nueva ya cubre todo
        top.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120))
        {
            BeginTime = TimeSpan.FromMilliseconds(ms)
        });
    }

    /// <summary>Cambia un texto con un fundido corto en vez de saltar.</summary>
    private static void FadeSwapText(TextBlock tb, string text)
    {
        if (tb.Text == text) return;
        if (string.IsNullOrEmpty(tb.Text)) { tb.Text = text; return; }
        var fadeOut = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140));
        fadeOut.Completed += (_, _) =>
        {
            tb.Text = text;
            tb.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
        };
        tb.BeginAnimation(OpacityProperty, fadeOut);
    }

    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private void SetAccent(Color c)
    {
        if (c == _accent) return;
        _accent = c;
        foreach (var bar in _eqBars)
        {
            var brush = new SolidColorBrush(((SolidColorBrush)bar.Fill).Color);
            bar.Fill = brush;
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(c, TimeSpan.FromMilliseconds(500)));
        }
    }

    /// <summary>
    /// Oscurece el fondo de carátula. Lo que pide Ajustes es el mínimo; con una portada clara
    /// (blanca, gris claro) se oscurece más, para que el fondo nunca quede tan claro que la letra
    /// en blanco y la letra en gris se confundan.
    /// </summary>
    private void ApplyDim(int ms)
    {
        double d = Math.Clamp(S.BackdropDim, 0, 100) / 100 * 0.8;
        double top = Math.Min(1, d * 0.6), bottom = Math.Min(1, d * 1.1);
        if (S.ArtBackground && _artLight > 0)
        {
            const double maxLight = 0.2; // brillo máximo que puede quedar detrás del texto
            double need = Math.Clamp(1 - maxLight / _artLight, 0, 0.9);
            top = Math.Max(top, need * 0.85);
            bottom = Math.Max(bottom, need);
        }
        SetStop(DimTop, Color.FromArgb((byte)(255 * top), 0, 0, 0), ms);
        SetStop(DimBottom, Color.FromArgb((byte)(255 * bottom), 0, 0, 0), ms);
    }

    private static void SetStop(GradientStop stop, Color c, int ms)
    {
        if (ms <= 0) { stop.BeginAnimation(GradientStop.ColorProperty, null); stop.Color = c; return; }
        Color from = stop.Color; // lo que se ve ahora, aunque esté a mitad de otra animación
        stop.BeginAnimation(GradientStop.ColorProperty, null);
        stop.Color = c; // valor final; la animación solo dibuja el paso y luego se suelta
        stop.BeginAnimation(GradientStop.ColorProperty,
            new ColorAnimation(from, c, TimeSpan.FromMilliseconds(ms)) { FillBehavior = FillBehavior.Stop });
    }

    /// <summary>Brillo medio percibido de una imagen (0..1).</summary>
    private static double Lightness(BitmapSource img)
    {
        var src = new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight;
        var px = new byte[w * h * 4];
        src.CopyPixels(px, w * 4, 0);
        double sum = 0;
        for (int i = 0; i < px.Length; i += 4)
            sum += (0.0722 * px[i] + 0.7152 * px[i + 1] + 0.2126 * px[i + 2]) / 255;
        return sum / (w * h);
    }

    /// <summary>
    /// Carátula muy difuminada para el fondo. Se calcula una vez por canción en una imagen
    /// pequeña (se estira suave al mostrarse), así no gasta CPU mientras se mueven las ondas.
    /// </summary>
    private static BitmapSource BlurredBackdrop(BitmapSource art)
    {
        const int size = 72;
        var visual = new DrawingVisual
        {
            Effect = new System.Windows.Media.Effects.BlurEffect
            {
                Radius = 22,
                KernelType = System.Windows.Media.Effects.KernelType.Gaussian,
                RenderingBias = System.Windows.Media.Effects.RenderingBias.Quality
            }
        };
        using (var dc = visual.RenderOpen())
        {
            // Se dibuja más grande que el lienzo para que el desenfoque no deje bordes transparentes
            dc.DrawImage(art, new Rect(-24, -24, size + 48, size + 48));
        }
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    // Color dominante y vivo de la portada (para las ondas)
    private static Color AccentFrom(BitmapSource src)
    {
        try
        {
            var small = new FormatConvertedBitmap(
                new TransformedBitmap(src, new ScaleTransform(24.0 / src.PixelWidth, 24.0 / src.PixelHeight)),
                PixelFormats.Bgra32, null, 0);
            int w = small.PixelWidth, h = small.PixelHeight;
            var px = new byte[w * h * 4];
            small.CopyPixels(px, w * 4, 0);

            double r = 0, g = 0, b = 0, total = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double bb = px[i], gg = px[i + 1], rr = px[i + 2];
                double max = Math.Max(rr, Math.Max(gg, bb)), min = Math.Min(rr, Math.Min(gg, bb));
                double sat = max == 0 ? 0 : (max - min) / max;
                double weight = 0.05 + sat * sat * (max / 255.0);
                r += rr * weight; g += gg * weight; b += bb * weight; total += weight;
            }
            r /= total; g /= total; b /= total;

            double m = Math.Max(r, Math.Max(g, b));
            double mn = Math.Min(r, Math.Min(g, b));
            if (m < 1 || (m - mn) / m < 0.18) return Color.FromRgb(235, 235, 235);

            double f = 235 / m;
            return Color.FromRgb((byte)Math.Min(255, r * f), (byte)Math.Min(255, g * f), (byte)Math.Min(255, b * f));
        }
        catch
        {
            return Colors.White;
        }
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

        bool tuck = ShouldTuck();
        if (tuck != _tucked) SetTucked(tuck);

        if (Environment.TickCount64 - _lastBatteryCheck > 30000) CheckPower();
    }

    // ───────────────────────── Esconder al ras del borde ─────────────────────────

    private bool ShouldTuck()
    {
        if (!_shown || _expanded || _mouseOver || _lyricsOpen || _noticeActive || _volumeMiniTimer.IsEnabled) return false;
        if (Environment.TickCount64 - _lastActivity < 2500) return false;
        return S.TuckMode switch
        {
            "Always" => true,
            "Maximized" => IsForegroundMaximized(),
            _ => false,
        };
    }

    /// <summary>Hay una ventana maximizada al frente en la pantalla de la isla (sus pestañas quedan debajo).</summary>
    private bool IsForegroundMaximized()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == _hwnd || !Native.IsZoomed(fg)) return false;
        return Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST) ==
               Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST);
    }

    /// <summary>Sube la isla hasta esconderla tras el borde; queda un asa pequeña. Al acercar el ratón, baja.</summary>
    private void SetTucked(bool tuck)
    {
        _tucked = tuck;
        double y = tuck ? -70 : 0;
        IEasingFunction ease = tuck
            ? new CubicEase { EasingMode = EasingMode.EaseIn }
            : new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
        var dur = TimeSpan.FromMilliseconds(tuck ? 300 : 420);
        IslandSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, dur) { EasingFunction = ease });
        BubbleSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, dur) { EasingFunction = ease });
        Fade(TuckHandle, tuck ? 1 : 0, tuck ? 260 : 120, tuck ? 220 : 0);
        RevealZone.Visibility = tuck ? Visibility.Visible : Visibility.Collapsed;
        if (!tuck) _lastActivity = Environment.TickCount64;
    }

    private void RevealZone_MouseEnter(object sender, MouseEventArgs e) => SetTucked(false);

    // ───────────────────────── Avisos ─────────────────────────

    /// <summary>
    /// La isla se alarga un momento para mostrar un aviso (aunque no haya música).
    /// glyph = icono de Segoe; battery = porcentaje para dibujar la pila (o -1).
    /// </summary>
    private void ShowNotice(string glyph, int battery, bool charging, Color color, string title, string value, double seconds)
    {
        // Si se está usando la isla abierta, no se interrumpe: se muestra en cuanto se cierre
        if (_expanded && (_mouseOver || _lyricsOpen))
        {
            _pendingNotice = () => ShowNotice(glyph, battery, charging, color, title, value, seconds);
            _pendingNoticeAt = Environment.TickCount64;
            return;
        }
        _pendingNotice = null;

        NoticeGlyph.Text = glyph;
        NoticeGlyph.Foreground = new SolidColorBrush(color);
        NoticeGlyph.Visibility = battery < 0 ? Visibility.Visible : Visibility.Collapsed;
        BatteryIcon.Visibility = battery >= 0 ? Visibility.Visible : Visibility.Collapsed;
        if (battery >= 0)
        {
            BatteryFill.Width = Math.Max(1.5, 19.6 * Math.Clamp(battery, 0, 100) / 100.0);
            BatteryFill.Background = new SolidColorBrush(color);
            BatteryBolt.Visibility = charging ? Visibility.Visible : Visibility.Collapsed;
        }
        NoticeTitle.Text = title;
        NoticeValue.Text = value;
        NoticeValue.Foreground = new SolidColorBrush(color);

        if (_tucked) SetTucked(false);
        if (_expanded) { _peekTimer.Stop(); SetExpanded(false); }
        _noticeActive = true;
        _lastActivity = Environment.TickCount64;
        UpdateVisibility();

        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 };
        Island.BeginAnimation(WidthProperty, new DoubleAnimation(NoticeW, TimeSpan.FromMilliseconds(450)) { EasingFunction = ease });
        Island.BeginAnimation(HeightProperty, new DoubleAnimation(CompactH, TimeSpan.FromMilliseconds(300)));
        Fade(CompactPanel, 0, 90, 0);
        Fade(NoticePanel, 1, 260, 140);
        UpdateBubble();

        _noticeTimer.Stop();
        _noticeTimer.Interval = TimeSpan.FromSeconds(seconds);
        _noticeTimer.Start();
    }

    private void EndNotice()
    {
        _noticeTimer.Stop();
        if (!_noticeActive) return;
        _noticeActive = false;
        _lastActivity = Environment.TickCount64;
        Fade(NoticePanel, 0, 120, 0);
        if (!_expanded)
        {
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.2 };
            Island.BeginAnimation(WidthProperty, new DoubleAnimation(CompactW, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease });
            Fade(CompactPanel, 1, 220, 160);
        }
        UpdateVisibility();
    }

    // ───────────────────────── Batería ─────────────────────────

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.StatusChange) Dispatcher.BeginInvoke(() => CheckPower());
    }

    private void CheckPower(bool initial = false, bool confirmed = false)
    {
        _lastBatteryCheck = Environment.TickCount64;
        var ps = WF.SystemInformation.PowerStatus;
        if (ps.BatteryChargeStatus.HasFlag(WF.BatteryChargeStatus.NoSystemBattery) ||
            ps.BatteryChargeStatus == WF.BatteryChargeStatus.Unknown) return;

        int pct = (int)Math.Round(Math.Clamp(ps.BatteryLifePercent, 0, 1) * 100);
        var line = ps.PowerLineStatus;
        if (line == WF.PowerLineStatus.Unknown) return;
        if (line == WF.PowerLineStatus.Online) _lowBatteryWarned = 101; // al cargar se reinician los avisos

        // La primera lectura solo se apunta: no es un cambio
        if (initial || _powerLine == WF.PowerLineStatus.Unknown) { _powerLine = line; return; }

        if (line != _powerLine)
        {
            // Algunos cargadores parpadean un instante: solo se avisa si el cambio se mantiene un momento
            if (!confirmed)
            {
                if (!_powerDebounce.IsEnabled) _powerDebounce.Start();
                return;
            }
            _powerLine = line;
            if (!S.BatteryNotices) return;
            if (line == WF.PowerLineStatus.Online)
                ShowNotice("", pct, true, Green, "Cargando", $"{pct} %", 3);
            else
                ShowNotice("", pct, false, pct <= 20 ? Red : Color.FromRgb(240, 240, 240), "Batería", $"{pct} %", 3);
            return;
        }
        if (!S.BatteryNotices) return;

        // Batería baja: avisa al pasar por 20 %, 10 % y 5 %
        if (line == WF.PowerLineStatus.Offline)
        {
            foreach (int level in new[] { 5, 10, 20 })
            {
                if (pct <= level && _lowBatteryWarned > level)
                {
                    _lowBatteryWarned = level;
                    ShowNotice("", pct, false, Red, "Batería baja", $"{pct} %", 5);
                    break;
                }
            }
        }
    }

    // ───────────────────────── Temporizador ─────────────────────────

    internal bool TimerRunning => _timerEnd != null;

    internal void StartTimer(TimeSpan duration)
    {
        _timerEnd = DateTime.Now + duration;
        _timerTick.Start();
        OnTimerTick();
        ShowNotice("\uE916", -1, false, Orange, "Temporizador", FormatTimer(duration), 2.5);
    }

    internal void AddToTimer(TimeSpan extra)
    {
        if (_timerEnd == null) { StartTimer(extra); return; }
        _timerEnd += extra;
        OnTimerTick();
    }

    internal void CancelTimer()
    {
        _timerEnd = null;
        _timerTick.Stop();
        UpdateBubble();
    }

    private void OnTimerTick()
    {
        if (_timerEnd == null) return;
        var left = _timerEnd.Value - DateTime.Now;
        if (left <= TimeSpan.Zero)
        {
            CancelTimer();
            PlayAlarm();
            ShowNotice("\uE916", -1, false, Orange, "Tiempo cumplido", "0:00", 8);
            return;
        }
        TimerText.Text = FormatTimer(left);
        UpdateBubble();
    }

    private static string FormatTimer(TimeSpan t)
    {
        var r = TimeSpan.FromSeconds(Math.Ceiling(t.TotalSeconds));
        return r.TotalHours >= 1 ? r.ToString(@"h\:mm\:ss") : $"{(int)r.TotalMinutes}:{r.Seconds:00}";
    }

    private static void PlayAlarm()
    {
        try
        {
            string f = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm01.wav");
            if (File.Exists(f)) { new System.Media.SoundPlayer(f).Play(); return; }
        }
        catch { }
        System.Media.SystemSounds.Exclamation.Play();
    }

    /// <summary>La burbuja se ve al lado de la isla cerrada, o sola si no hay música.</summary>
    private void UpdateBubble()
    {
        bool visible = _timerEnd != null && !_fullscreen && !_expanded && !_noticeActive;
        double sc = S.Scale;
        double gap = 8, bw = TimerBubble.Width;
        bool beside = _shown && _hasMedia;
        string pos = S.Position;
        TimerBubble.HorizontalAlignment = pos switch
        {
            "Left" => HorizontalAlignment.Left,
            "Right" => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };
        double off = beside ? (CompactW + gap) * sc : 0;
        TimerBubble.Margin = pos switch
        {
            "Left" => new Thickness(12 + off, 6, 0, 0),
            "Right" => new Thickness(0, 6, 12 + off, 0),
            _ => new Thickness(beside ? 2 * (CompactW / 2 + gap + bw / 2) * sc : 0, 6, 0, 0),
        };

        bool isVisible = TimerBubble.Visibility == Visibility.Visible && TimerBubble.IsHitTestVisible;
        if (visible == isVisible) return;
        TimerBubble.IsHitTestVisible = visible;
        if (visible)
        {
            TimerBubble.Visibility = Visibility.Visible;
            Fade(TimerBubble, 1, 260, 120);
        }
        else
        {
            Fade(TimerBubble, 0, 140, 0);
        }
    }

    private void TimerBubble_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var menu = new WF.ContextMenuStrip();
        menu.Items.Add("+1 minuto", null, (_, _) => AddToTimer(TimeSpan.FromMinutes(1)));
        menu.Items.Add("+5 minutos", null, (_, _) => AddToTimer(TimeSpan.FromMinutes(5)));
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add("Cancelar temporizador", null, (_, _) => CancelTimer());
        menu.Show(WF.Cursor.Position);
    }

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

    // ───────────────────────── Bandeja y menú ─────────────────────────

    private void SetupTray()
    {
        var menu = new WF.ContextMenuStrip();
        var settingsItem = new WF.ToolStripMenuItem("Ajustes…");
        settingsItem.Font = new SD.Font(settingsItem.Font, SD.FontStyle.Bold);
        settingsItem.Click += (_, _) => OpenSettings();
        menu.Items.Add(settingsItem);
        var timerMenu = new WF.ToolStripMenuItem("Temporizador");
        foreach (int m in new[] { 1, 5, 10, 15, 25, 30, 45, 60 })
        {
            int minutes = m;
            timerMenu.DropDownItems.Add(minutes == 1 ? "1 minuto" : $"{minutes} minutos", null, (_, _) => StartTimer(TimeSpan.FromMinutes(minutes)));
        }
        timerMenu.DropDownItems.Add(new WF.ToolStripSeparator());
        var cancelTimer = new WF.ToolStripMenuItem("Cancelar temporizador");
        cancelTimer.Click += (_, _) => CancelTimer();
        timerMenu.DropDownItems.Add(cancelTimer);
        timerMenu.DropDownOpening += (_, _) => cancelTimer.Enabled = TimerRunning;
        menu.Items.Add(timerMenu);
        menu.Items.Add(new WF.ToolStripSeparator());
        _autoStartItem = new WF.ToolStripMenuItem("Iniciar con Windows") { CheckOnClick = true, Checked = IsAutoStart() };
        _autoStartItem.Click += (_, _) => SetAutoStart(_autoStartItem.Checked);
        menu.Items.Add(_autoStartItem);
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add("Salir", null, (_, _) => Close());

        _tray = new WF.NotifyIcon
        {
            Text = "Isla",
            Icon = MakeTrayIcon(),
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.MouseClick += (_, e) => { if (e.Button == WF.MouseButtons.Left) OpenSettings(); };
    }

    private void Island_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_tray?.ContextMenuStrip == null) return;
        _autoStartItem!.Checked = IsAutoStart();
        _tray.ContextMenuStrip.Show(WF.Cursor.Position);
        e.Handled = true;
    }

    private static SD.Icon MakeTrayIcon()
    {
        using var bmp = new SD.Bitmap(32, 32);
        using (var g = SD.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
            using var path = new SD.Drawing2D.GraphicsPath();
            var rect = new SD.RectangleF(1, 9, 30, 14);
            path.AddArc(rect.Left, rect.Top, 14, 14, 90, 180);
            path.AddArc(rect.Right - 14, rect.Top, 14, 14, 270, 180);
            path.CloseFigure();
            using var fill = new SD.SolidBrush(SD.Color.Black);
            using var pen = new SD.Pen(SD.Color.FromArgb(200, 255, 255, 255), 1.5f);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
            using var dot = new SD.SolidBrush(SD.Color.White);
            g.FillEllipse(dot, 21, 13, 6, 6);
        }
        IntPtr h = bmp.GetHicon();
        try { using var tmp = SD.Icon.FromHandle(h); return (SD.Icon)tmp.Clone(); }
        finally { Native.DestroyIcon(h); }
    }

    internal static bool IsAutoStart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(AutoStartKey);
        return key?.GetValue(AutoStartName) != null;
    }

    internal static void SetAutoStart(bool enable)
    {
        using var key = Registry.CurrentUser.OpenSubKey(AutoStartKey, writable: true);
        if (key == null) return;
        if (enable && Environment.ProcessPath != null)
            key.SetValue(AutoStartName, $"\"{Environment.ProcessPath}\"");
        else
            key.DeleteValue(AutoStartName, throwOnMissingValue: false);
    }
}

internal static class Native
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const uint MONITOR_DEFAULTTONEAREST = 2;
    public const int SW_RESTORE = 9;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);

    public const int WM_POWERBROADCAST = 0x0218;
    public const int PBT_POWERSETTINGCHANGE = 0x8013;
    public static readonly Guid GUID_ACDC_POWER_SOURCE = new("5d3e9a59-e9d5-4b00-a6bd-ff34ff516548");
    public static readonly Guid GUID_BATTERY_PERCENTAGE_REMAINING = new("a7ad8041-b45a-4cae-87a3-eecbb468a9e1");
    [DllImport("user32.dll")] public static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
}
