using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Windows.Media.Control;
using IAsyncOperationBool = Windows.Foundation.IAsyncOperation<bool>;

namespace Isla;

using Session = GlobalSystemMediaTransportControlsSession;

public partial class MainWindow
{
    private async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        var s = _session;
        if (s == null) return;
        try
        {
            var controls = s.GetPlaybackInfo()?.Controls;
            if (controls is { IsPlayPauseToggleEnabled: false })
            {
                await TryAsync(_playing ? s.TryPauseAsync() : s.TryPlayAsync());
                return;
            }
            await TryAsync(s.TryTogglePlayPauseAsync());
        }
        catch { }
    }

    private async void Prev_Click(object sender, RoutedEventArgs e)
    {
        _wentBackAt = Environment.TickCount64;
        Nudge(PrevBtn, -7);
        var s = _session;
        if (s != null) { try { await TryAsync(s.TrySkipPreviousAsync()); } catch { } }
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        _wentBackAt = -10000;
        Nudge(NextBtn, 7);
        var s = _session;
        if (s != null) { try { await TryAsync(s.TrySkipNextAsync()); } catch { } }
    }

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
        double x = e.GetPosition(ProgressTrack).X;
        if (_progDragging) PreviewProgress(x);
        UpdateSeekBadge(x);
    }

    private async void ProgressTrack_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_progDragging) return;
        PreviewProgress(e.GetPosition(ProgressTrack).X);
        var target = _progPreview;
        _progDragging = false;
        ProgressTrack.ReleaseMouseCapture();
        if (!ProgressTrack.IsMouseOver)
        {
            SetProgressThick(false);
            SeekPreviewBadge.Visibility = Visibility.Collapsed;
        }
        try { await SeekAsync(target); } catch { }
    }

    private void ProgressTrack_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_progDragging) return;
        _progDragging = false;
        SetProgressThick(false);
        SeekPreviewBadge.Visibility = Visibility.Collapsed;
        UpdateProgress();
    }

    private void ProgressTrack_MouseEnter(object sender, MouseEventArgs e)
    {
        SetProgressThick(true);
        UpdateSeekBadge(e.GetPosition(ProgressTrack).X);
    }

    private void ProgressTrack_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_progDragging)
        {
            SetProgressThick(false);
            SeekPreviewBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateSeekBadge(double x)
    {
        double w = ProgressTrack.ActualWidth;
        if (_duration <= TimeSpan.Zero || w <= 0) { SeekPreviewBadge.Visibility = Visibility.Collapsed; return; }
        double ratio = Math.Clamp(x / w, 0, 1);
        var t = TimeSpan.FromTicks((long)(_duration.Ticks * ratio));
        SeekPreviewText.Text = Format(t);
        SeekPreviewBadge.Visibility = Visibility.Visible;
        SeekPreviewBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double bw = SeekPreviewBadge.DesiredSize.Width;
        Canvas.SetLeft(SeekPreviewBadge, Math.Clamp(w * ratio - bw / 2, 0, Math.Max(0, w - bw)));
    }

    private void PreviewProgress(double x)
    {
        double w = ProgressTrack.ActualWidth;
        if (w <= 0 || _duration <= TimeSpan.Zero) return;
        double ratio = Math.Clamp(x / w, 0, 1);
        _progPreview = TimeSpan.FromTicks((long)(_duration.Ticks * ratio));
        ProgressFill.Width = Math.Max(ProgressFill.Height, w * ratio);
        PosText.Text = Format(_progPreview);
        EndText.Text = "-" + Format(_duration - _progPreview);
    }

    private void SetProgressThick(bool thick)
    {
        double h = thick ? 7 : 4;
        var dur = TimeSpan.FromMilliseconds(120);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ProgressBg.BeginAnimation(HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease });
        ProgressFill.BeginAnimation(HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease });
        var radius = new CornerRadius(h / 2);
        ProgressBg.BeginAnimation(Border.CornerRadiusProperty, new CornerRadiusAnimation(radius, dur) { EasingFunction = ease });
        ProgressFill.BeginAnimation(Border.CornerRadiusProperty, new CornerRadiusAnimation(radius, dur) { EasingFunction = ease });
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

        string aumid = session.SourceAppUserModelId;
        double seconds = target.TotalSeconds, total = _duration.TotalSeconds;
        bool moved = await Task.Run(() => AppScrubber.TrySeek(aumid, seconds, total));
        if (!moved) await TryAsync(session.TryChangePlaybackPositionAsync(target.Ticks));
    }

    private bool _shuffleOn, _modesViaApp;
    private int _repeatMode;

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

        try
        {
            string aumid = s.SourceAppUserModelId;
            var st = await Task.Run(() => AppScrubber.ReadModes(aumid));
            if (!ReferenceEquals(s, _session)) return;
            _modesViaApp = st.Available;
            _shuffleOn = st.Shuffle;
            _repeatMode = st.Repeat;
            SetModesVisible(st.Available);
        }
        catch { }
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
        ShuffleBtn.ToolTip = _shuffleOn ? Loc.T("Aleatorio: activado", "Shuffle: on") : Loc.T("Aleatorio: desactivado", "Shuffle: off");
        RepeatBtn.Foreground = _repeatMode > 0 ? ModeOn : LyricsBtnOffFg;
        RepeatDot.Visibility = _repeatMode > 0 ? Visibility.Visible : Visibility.Hidden;
        RepeatOne.Visibility = _repeatMode == 2 ? Visibility.Visible : Visibility.Collapsed;
        RepeatBtn.ToolTip = _repeatMode switch { 1 => Loc.T("Repetir todo", "Repeat all"), 2 => Loc.T("Repetir una", "Repeat one"), _ => Loc.T("No repetir", "Repeat off") };
    }

    private async void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        var s = _session;
        if (s == null) return;
        _shuffleOn = !_shuffleOn;
        UpdateModeLooks();
        try
        {
            if (_modesViaApp) { string a = s.SourceAppUserModelId; await Task.Run(() => AppScrubber.ToggleShuffle(a)); }
            else await TryAsync(s.TryChangeShuffleActiveAsync(_shuffleOn));
            await Task.Delay(400);
            RefreshModes();
        }
        catch { }
    }

    private async void Repeat_Click(object sender, RoutedEventArgs e)
    {
        var s = _session;
        if (s == null) return;
        _repeatMode = (_repeatMode + 1) % 3;
        UpdateModeLooks();
        try
        {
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
        catch { }
    }

    private static async Task TryAsync(IAsyncOperationBool op)
    {
        try { await op; } catch { }
    }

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
            _ = Task.Run(() => OpenAumid(aumid));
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

    internal static string NormalizeAppId(string id)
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

    private async Task LoadSourceNameAsync(string? aumid)
    {
        if (string.IsNullOrEmpty(aumid))
        {
            SourceText.Visibility = Visibility.Collapsed;
            return;
        }
        string guess = FriendlyAppName(aumid, null);
        SetSourceText(guess);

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

    private string? _siteName;
    private string _siteKey = "";

    private async Task DetectSiteAsync(Session s, string title)
    {
        string aumid = s.SourceAppUserModelId;
        if (!BrowserSite.IsBrowser(aumid) || title == _siteKey) return;
        _siteKey = title;

        string? site = await Task.Run(() => BrowserSite.Detect(aumid, title));
        if (site == null)
        {
            await Task.Delay(1500);
            site = await Task.Run(() => BrowserSite.Detect(aumid, title));
        }
        if (!ReferenceEquals(s, _session) || title != _siteKey) return;

        _siteName = site;
        if (BrowserSite.ShouldIgnoreMedia(aumid, site, title, _artist, _duration.TotalSeconds,
                S.IgnoreVideoPlatforms, S.YouTubeMode))
        {
            _hasMedia = false;
            _trackKey = "";
            UpdateVisibility();
            return;
        }
        SetSourceText(site ?? FriendlyAppName(aumid, null));
        RememberLastPlayer(aumid, site, BrowserSite.UrlForSite(site));
    }

    private void SetSourceText(string app)
    {
        SourceText.Text = Loc.T("Reproduciendo desde ", "Playing from ") + app;
        SourceText.ToolTip = Loc.T("Abrir ", "Open ") + app;
        SourceText.Visibility = Visibility.Visible;
    }

    private static string FriendlyAppName(string aumid, string? described)
    {
        string id = NormalizeAppId(aumid);
        if (id.Contains("applemusic")) return "Apple Music";
        if (id.Contains("spotify")) return "Spotify";
        if (id.Contains("msedge")) return "Microsoft Edge";
        if (id.Contains("chrome")) return "Google Chrome";
        if (id.Contains("firefox")) return "Firefox";
        if (id.Contains("operagx")) return "Opera GX";
        if (id.Contains("opera")) return "Opera";
        if (id.Contains("brave")) return "Brave";
        if (id.Contains("vivaldi")) return "Vivaldi";
        if (id.Contains("arc")) return "Arc";
        if (id.Contains("zen")) return "Zen";
        if (id.Contains("zunemusic") || id.Contains("mediaplayer")) return "Reproductor multimedia";
        if (id.Contains("vlc")) return "VLC";
        if (id.Contains("tidal")) return "TIDAL";
        if (id.Contains("deezer")) return "Deezer";
        if (!string.IsNullOrWhiteSpace(described)) return described.Trim();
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

    private void OnVolume(float v, bool muted)
    {
        bool changed = Math.Abs(v - _volume) > 0.001 || muted != _muted;
        _volume = v;
        _muted = muted;
        UpdateVolumeUi();
        UpdateWindowsFlyout(forceScan: changed);
        bool first = !_volumeSeen;
        _volumeSeen = true;
        if (changed && !first && _volumeReady && S.VolumeNotice) ShowVolumeMini();
    }

    private bool _volumeSeen;

    private bool VolumeAtLimit(bool up) => up ? !_muted && _volume >= 0.999f : _volume <= 0.001f;

    private void OnVolumeKey(bool up)
    {
        if (!_volumeReady || !S.VolumeNotice || !VolumeAtLimit(up)) return;
        ShowVolumeMini();
        BumpVolume();
    }

    private void BumpVolume()
    {
        if (_fullscreen || _expanded) return;
        IslandBump.BeginAnimation(ScaleTransform.ScaleXProperty, Bump(1.05));
        IslandBump.BeginAnimation(ScaleTransform.ScaleYProperty, Bump(0.93));
    }

    private static DoubleAnimationUsingKeyFrames Bump(double peak) => new()
    {
        KeyFrames =
        {
            new EasingDoubleKeyFrame(peak, TimeSpan.FromMilliseconds(110), new QuadraticEase { EasingMode = EasingMode.EaseOut }),
            new EasingDoubleKeyFrame(1, TimeSpan.FromMilliseconds(420), new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 })
        }
    };

    private bool? _replacesWindowsFlyout;

    private void UpdateWindowsFlyout(bool forceScan = false)
    {
        // Sin la barra de Isla, ocultar el panel de Windows dejaría al usuario sin ningún indicador.
        bool replace = S.HideWindowsVolume && S.VolumeNotice && !_fullscreen;
        if (replace) WindowsVolumeFlyout.Hide(forceScan);
        else if (_replacesWindowsFlyout != false) WindowsVolumeFlyout.Restore();
        _replacesWindowsFlyout = replace;
    }

    private static readonly Brush VolumeMuteTextFg = Frozen(new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)));

    private void UpdateVolumeUi()
    {
        double level = _muted ? 0 : _volume;
        bool silent = _muted || _volume <= 0.001;
        string iconKey = silent ? "VolumeMuteGeo" : _volume < 0.5 ? "VolumeWaveLowGeo" : "VolumeWaveHighGeo";
        VolumeGlyph.Data = (Geometry)FindResource(iconKey);
        VolumeGlyph.Stroke = silent ? RedBrush : Brushes.White;
        string pct = Math.Round(_volume * 100).ToString("0");
        VolumeValue.Text = _muted ? Loc.T("Silencio", "Muted") : pct;
        VolumeValue.Foreground = silent ? VolumeMuteTextFg : Brushes.White;
        FillVolumePill(level);
        MuteX.Visibility = silent ? Visibility.Visible : Visibility.Collapsed;
        MuteBtn.ToolTip = _muted ? Loc.T("Activar sonido", "Unmute") : Loc.T("Silenciar", "Mute");
        MenuMuteIcon.Data = (Geometry)FindResource(iconKey);
        MenuMuteBtn.Foreground = silent ? RedBrush : Brushes.White;
        MenuMuteSub.Text = _muted ? Loc.T("Silenciado", "Muted") : $"{pct} %";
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

    private void VolumeLayer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double r = Math.Max(0, CompactR - 1);
        var clip = new RectangleGeometry(new Rect(e.NewSize), r, r);
        clip.Freeze();
        VolumeLayer.Clip = clip;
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

    private void VolumeUp_Click(object sender, RoutedEventArgs e)
    {
        if (_muted) { _muted = false; _audio.Muted = false; }
        SetVolume(_volume + 0.1);
    }

    private void VolumeTrack_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (VolumeTrack.ActualWidth <= 0) return;
        _volDragging = true;
        VolumeTrack.CaptureMouse();
        SetVolume(e.GetPosition(VolumeTrack).X / VolumeTrack.ActualWidth);
    }

    private void VolumeTrack_MouseMove(object sender, MouseEventArgs e)
    {
        if (_volDragging && VolumeTrack.ActualWidth > 0)
            SetVolume(e.GetPosition(VolumeTrack).X / VolumeTrack.ActualWidth);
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

    private void SetVolumeThick(bool thick)
    {
        double h = thick ? 6 : 3;
        var dur = TimeSpan.FromMilliseconds(120);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        VolumeBg.BeginAnimation(HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease });
        VolumeFill.BeginAnimation(HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease });
        var radius = new CornerRadius(h / 2);
        VolumeBg.BeginAnimation(Border.CornerRadiusProperty, new CornerRadiusAnimation(radius, dur) { EasingFunction = ease });
        VolumeFill.BeginAnimation(Border.CornerRadiusProperty, new CornerRadiusAnimation(radius, dur) { EasingFunction = ease });
        VolumeFill.Background = thick ? FillActive : VolumeIdle;
    }

    private static readonly Brush VolumeIdle = Frozen(new SolidColorBrush(Color.FromArgb(0x8C, 255, 255, 255)));

    private void Island_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!S.WheelVolume) return;
        bool atLimit = VolumeAtLimit(e.Delta > 0);
        SetVolume(_volume + e.Delta / 120.0 * S.WheelStep / 100);
        if (!_expanded) ShowVolumeMini();
        if (atLimit) BumpVolume();
        GuideDid(GuideStep.Volume);
        e.Handled = true;
    }

    private void ShowVolumeMini()
    {
        if (_fullscreen || _expanded) return;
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
            Fade(CompactPanel, 1, 220, _hasMedia ? 120 : 300);
        }
        UpdateVisibility();
    }
}
