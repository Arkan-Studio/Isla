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

public partial class MainWindow
{
    // ───────────────────────── Controles ─────────────────────────

    private async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_session != null) await TryAsync(_session.TryTogglePlayPauseAsync());
    }

    private async void Prev_Click(object sender, RoutedEventArgs e)
    {
        _wentBackAt = Environment.TickCount64;
        Nudge(PrevBtn, -7);
        if (_session != null) await TryAsync(_session.TrySkipPreviousAsync());
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        _wentBackAt = -10000;
        Nudge(NextBtn, 7);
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
    private static readonly Brush SourceDim = Frozen(new SolidColorBrush(Color.FromArgb(0x8C, 255, 255, 255)));

    // ───────────────────────── Volumen ─────────────────────────

    private void OnVolume(float v, bool muted)
    {
        bool changed = Math.Abs(v - _volume) > 0.001 || muted != _muted;
        _volume = v;
        _muted = muted;
        UpdateVolumeUi();
        UpdateWindowsFlyout(); // Windows crea su medidor la primera vez que cambia el volumen
        bool first = !_volumeSeen; // la lectura al arrancar no es un cambio
        _volumeSeen = true;
        if (changed && !first && _volumeReady) ShowVolumeMini();
    }

    private bool _volumeSeen;

    private void UpdateWindowsFlyout()
    {
        // En pantalla completa la isla se oculta: ahí vuelve el medidor de Windows
        if (S.HideWindowsVolume && !_fullscreen) WindowsVolumeFlyout.Hide();
        else WindowsVolumeFlyout.Restore();
    }

    private void UpdateVolumeUi()
    {
        double level = _muted ? 0 : _volume;
        string glyph = _muted || _volume <= 0.001 ? "" : _volume < 0.34 ? "" : _volume < 0.67 ? "" : "";
        VolumeGlyph.Text = glyph;
        VolumeValue.Text = _muted ? "Silencio" : Math.Round(_volume * 100).ToString("0");
        FillVolumePill(level);
        MuteX.Visibility = _muted || _volume <= 0.001 ? Visibility.Visible : Visibility.Collapsed;
        MuteBtn.ToolTip = _muted ? "Activar sonido" : "Silenciar";
        if (VolumeTrack.ActualWidth > 0) VolumeFill.Width = Math.Max(level > 0 ? 5 : 0, VolumeTrack.ActualWidth * level);
    }

    private void FillVolumePill(double level)
    {
        var move = new DoubleAnimation(level, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        VolumeEdgeOn.BeginAnimation(GradientStop.OffsetProperty, move);
        VolumeEdgeOff.BeginAnimation(GradientStop.OffsetProperty, move);
    }

    /// <summary>El relleno blanco sigue la forma redondeada mientras la píldora cambia de ancho.</summary>
    private void VolumeLayer_SizeChanged(object sender, SizeChangedEventArgs e) =>
        VolumeLayer.Clip = new RectangleGeometry(new Rect(e.NewSize), CompactR, CompactR);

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
        if (!VolumeTrack.IsMouseOver) SetVolumeThick(false);
    }

    private void VolumeTrack_MouseEnter(object sender, MouseEventArgs e) => SetVolumeThick(true);

    private void VolumeTrack_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_volDragging) SetVolumeThick(false);
    }

    private void VolumeTrack_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _volDragging = false;
        if (!VolumeTrack.IsMouseOver) SetVolumeThick(false);
    }

    /// <summary>La barra de volumen va fina y apagada; con el ratón encima engorda y se aclara.</summary>
    private void SetVolumeThick(bool thick)
    {
        double h = thick ? 6 : 3;
        VolumeBg.Height = VolumeFill.Height = h;
        VolumeBg.CornerRadius = VolumeFill.CornerRadius = new CornerRadius(h / 2);
        VolumeFill.Background = thick ? FillActive : VolumeIdle;
    }

    private static readonly Brush VolumeIdle = Frozen(new SolidColorBrush(Color.FromArgb(0x8C, 255, 255, 255)));

    private void Island_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!S.WheelVolume) return;
        SetVolume(_volume + e.Delta / 120.0 * S.WheelStep / 100);
        if (!_expanded) ShowVolumeMini();
        e.Handled = true;
    }

    /// <summary>La píldora se ensancha y se llena un momento (aunque no haya música).</summary>
    private void ShowVolumeMini()
    {
        if (_fullscreen || _expanded) return; // abierta ya tiene su propia barra
        bool entering = !_volumeMiniTimer.IsEnabled;
        if (_noticeActive)
        {
            _noticeActive = false;
            _noticeTimer.Stop();
            Fade(NoticePanel, 0, 90, 0);
        }
        if (_tucked) SetTucked(false);
        _lastActivity = Environment.TickCount64;
        _volumeMiniTimer.Stop();
        _volumeMiniTimer.Start();
        if (!entering) return;

        Fade(CompactPanel, 0, _shown ? 90 : 1, 0);
        Fade(VolumeLayer, 1, 160, 0);
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 };
        Island.BeginAnimation(WidthProperty, new DoubleAnimation(VolumeW, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease });
        Island.BeginAnimation(HeightProperty, new DoubleAnimation(CompactH, TimeSpan.FromMilliseconds(300)));
        UpdateVisibility();
    }

    /// <summary>Quita el volumen cuando otra vista (abierta o aviso) toma la píldora.</summary>
    private void CancelVolumePill()
    {
        _volumeMiniTimer.Stop();
        Fade(VolumeLayer, 0, 140, 0);
    }

    private void HideVolumeMini()
    {
        CancelVolumePill();
        if (!_expanded && !_noticeActive)
        {
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.2 };
            Island.BeginAnimation(WidthProperty, new DoubleAnimation(CompactW, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease });
            // Sin música la isla se va: lo de dentro vuelve cuando ya no se ve
            Fade(CompactPanel, 1, 220, _hasMedia ? 120 : 300);
        }
        UpdateVisibility();
    }
}
