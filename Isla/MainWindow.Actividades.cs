using System;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;
using WF = System.Windows.Forms;

namespace Isla;

public partial class MainWindow
{
    private bool ShouldTuck()
    {
        if (!_shown || _expanded || _lyricsOpen || _noticeActive || _volumeMiniTimer.IsEnabled) return false;
        if (_tuckedByUser) return true;
        if (_mouseOver || _bubbleMenuOpen) return false;
        if (LyricSideReady && _playing) return false;
        if (Environment.TickCount64 - _lastActivity < (Idle ? 5000 : 2500)) return false;
        if (Idle) return true;
        return S.TuckMode switch
        {
            "Always" => true,
            "Maximized" => IsForegroundMaximized(),
            _ => false,
        };
    }

    private bool IsForegroundMaximized()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == _hwnd || !Native.IsZoomed(fg)) return false;
        return Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST) ==
               Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST);
    }

    private void SetTucked(bool tuck)
    {
        _tucked = tuck;
        if (tuck)
        {
            SetBubbleMenu(false);
            _tuckedAt = Environment.TickCount64;
            ScheduleTuckContrastCheck();
        }
        else
        {
            _tuckContrastTimer?.Stop();
        }
        double y = tuck ? -70 : 0;
        IEasingFunction ease = tuck
            ? new CubicEase { EasingMode = EasingMode.EaseIn }
            : new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
        var dur = TimeSpan.FromMilliseconds(tuck ? 300 : 420);
        IslandSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, dur) { EasingFunction = ease });
        BubbleSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(Idle ? 0 : y, dur) { EasingFunction = ease });
        UpdateBubble();
        Fade(TuckHandle, tuck ? 1 : 0, tuck ? 260 : 120, tuck ? 220 : 0);
        RevealZone.Visibility = tuck ? Visibility.Visible : Visibility.Collapsed;
        Island.IsHitTestVisible = !tuck && _shown;
        if (!tuck) _lastActivity = Environment.TickCount64;
    }

    private bool _tuckHandleLight;
    private DispatcherTimer? _tuckContrastTimer;
    private long _tuckedAt;

    private static readonly Color TuckDarkFill = Color.FromArgb(0xD9, 0x00, 0x00, 0x00);
    private static readonly Color TuckDarkBorder = Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF);
    private static readonly Color TuckLightFill = Color.FromArgb(0xD9, 0xFF, 0xFF, 0xFF);
    private static readonly Color TuckLightBorder = Color.FromArgb(0x4D, 0x00, 0x00, 0x00);

    internal static bool ShouldUseLightTuckHandle(double luminance, bool currentlyLight) =>
        currentlyLight ? luminance <= 0.54 : luminance < 0.42;

    internal static double? AverageLuminanceExcluding(byte[] bgra, int width, int height, int stride,
        int excludeLeft, int excludeTop, int excludeRight, int excludeBottom)
    {
        if (width <= 0 || height <= 0 || stride < width * 4 || bgra.Length < height * stride) return null;
        double sum = 0;
        int count = 0;
        for (int y = 0; y < height; y++)
        {
            int row = y * stride;
            bool inY = y >= excludeTop && y < excludeBottom;
            for (int x = 0; x < width; x++)
            {
                if (inY && x >= excludeLeft && x < excludeRight) continue;
                int i = row + x * 4;
                sum += (0.0722 * bgra[i] + 0.7152 * bgra[i + 1] + 0.2126 * bgra[i + 2]) / 255.0;
                count++;
            }
        }
        return count > 0 ? sum / count : null;
    }

    private void ScheduleTuckContrastCheck()
    {
        if (_tuckContrastTimer == null)
        {
            _tuckContrastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(330) };
            _tuckContrastTimer.Tick += (_, _) => { _tuckContrastTimer.Stop(); UpdateTuckHandleContrast(); };
        }
        _tuckContrastTimer.Stop();
        _tuckContrastTimer.Start();
    }

    private void UpdateTuckHandleContrast()
    {
        if (!_tucked || !_shown || _fullscreen || !IsVisible) return;
        if (Environment.TickCount64 - _tuckedAt < 300) return;

        double? lum = SampleTuckBackgroundLuminance();
        if (lum == null) return;

        bool light = ShouldUseLightTuckHandle(lum.Value, _tuckHandleLight);
        if (light == _tuckHandleLight) return;
        _tuckHandleLight = light;

        var dur = TimeSpan.FromMilliseconds(260);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        TuckHandleBg.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(light ? TuckLightFill : TuckDarkFill, dur) { EasingFunction = ease });
        TuckHandleBorder.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(light ? TuckLightBorder : TuckDarkBorder, dur) { EasingFunction = ease });
    }

    private double? SampleTuckBackgroundLuminance()
    {
        try
        {
            if (TuckHandle.ActualWidth <= 0 || TuckHandle.ActualHeight <= 0) return null;
            var tl = TuckHandle.PointToScreen(new Point(0, 0));
            var br = TuckHandle.PointToScreen(new Point(TuckHandle.ActualWidth, TuckHandle.ActualHeight));
            double hw = br.X - tl.X, hh = br.Y - tl.Y;
            if (hw < 4 || hh < 2) return null;

            var dpi = VisualTreeHelper.GetDpi(this);
            int padX = Math.Max(8, (int)Math.Round(10 * dpi.DpiScaleX));
            int padBottom = Math.Max(8, (int)Math.Round(10 * dpi.DpiScaleY));
            int margin = Math.Max(2, (int)Math.Ceiling(2 * Math.Max(dpi.DpiScaleX, dpi.DpiScaleY)));

            int capLeft = (int)Math.Floor(tl.X) - padX;
            int capTop = (int)Math.Floor(tl.Y);
            int capWidth = (int)Math.Ceiling(hw) + padX * 2;
            int capHeight = (int)Math.Ceiling(hh) + padBottom;
            if (capWidth <= 0 || capHeight <= 0) return null;

            using var bmp = new SD.Bitmap(capWidth, capHeight, SDI.PixelFormat.Format32bppArgb);
            using (var g = SD.Graphics.FromImage(bmp))
                g.CopyFromScreen(capLeft, capTop, 0, 0, new SD.Size(capWidth, capHeight), SD.CopyPixelOperation.SourceCopy);

            var data = bmp.LockBits(new SD.Rectangle(0, 0, capWidth, capHeight), SDI.ImageLockMode.ReadOnly, SDI.PixelFormat.Format32bppArgb);
            try
            {
                int stride = Math.Abs(data.Stride);
                var buf = new byte[stride * capHeight];
                Marshal.Copy(data.Scan0, buf, 0, buf.Length);
                return AverageLuminanceExcluding(buf, capWidth, capHeight, stride,
                    padX - margin, 0, padX + (int)Math.Ceiling(hw) + margin, (int)Math.Ceiling(hh) + margin);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }
        catch
        {
            return null;
        }
    }

    private bool _tuckedByUser;

    private void RevealZone_Click(object sender, MouseButtonEventArgs e)
    {
        _tuckedByUser = false;
        SetTucked(false);
        e.Handled = true;
    }

    private void ShowNotice(string iconKey, int battery, bool charging, Color color, string title, string value, double seconds)
    {
        var brush = BrushFor(color);
        if (battery < 0 && !string.IsNullOrEmpty(iconKey))
        {
            NoticeGlyph.Data = (Geometry)FindResource(iconKey);
            NoticeGlyph.Stroke = brush;
            NoticeGlyphBox.Visibility = Visibility.Visible;
        }
        else
        {
            NoticeGlyphBox.Visibility = Visibility.Collapsed;
        }
        BatteryIcon.Visibility = battery >= 0 ? Visibility.Visible : Visibility.Collapsed;
        if (battery >= 0)
        {
            BatteryFill.Width = Math.Max(1.5, 19.6 * Math.Clamp(battery, 0, 100) / 100.0);
            BatteryFill.Background = brush;
            BatteryBolt.Visibility = charging ? Visibility.Visible : Visibility.Collapsed;
        }
        NoticeTitle.Text = title;
        NoticeValue.Text = value;
        NoticeValue.Foreground = brush;

        if (_tucked) SetTucked(false);
        if (_volumeMiniTimer.IsEnabled) CancelVolumePill();
        if (_expanded && !_mouseOver && !_lyricsOpen && !MenuOpen && _view != ShelfView) { _peekTimer.Stop(); SetExpanded(false); }
        _noticeActive = true;
        _lastActivity = Environment.TickCount64;
        UpdateVisibility();

        PlaceNotice(_expanded);
        if (!_expanded)
        {
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 };
            Island.BeginAnimation(WidthProperty, new DoubleAnimation(NoticeW, TimeSpan.FromMilliseconds(450)) { EasingFunction = ease });
            Island.BeginAnimation(HeightProperty, new DoubleAnimation(CompactH, TimeSpan.FromMilliseconds(300)));
            Fade(CompactPanel, 0, 90, 0);
        }
        else MakeRoomForNotice();
        Fade(NoticePanel, 1, 260, 140);
        UpdateBubble();

        _noticeTimer.Stop();
        _noticeTimer.Interval = TimeSpan.FromSeconds(seconds);
        _noticeTimer.Start();
    }

    private void PlaceNotice(bool card)
    {
        NoticePanel.Height = card ? 32 : double.NaN;
        NoticePanel.VerticalAlignment = card ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        NoticePanel.Margin = card ? new Thickness(14, 10, 14, 0) : new Thickness(0);
        NoticePanel.Padding = card ? new Thickness(12, 0, 14, 0) : new Thickness(14, 0, 18, 0);
        NoticePanel.CornerRadius = new CornerRadius(card ? 16 : 0);
        NoticePanel.Background = card ? NoticeCardBack : null;
    }

    private static readonly Brush NoticeCardBack = Frozen(new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255)));

    private void MakeRoomForNotice()
    {
        double room = _expanded && _noticeActive ? NoticeRoom : 0;
        var dur = TimeSpan.FromMilliseconds(320);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ExpandedPanel.BeginAnimation(MarginProperty, new ThicknessAnimation(new Thickness(0, room, 0, 0), dur) { EasingFunction = ease });
        if (_expanded)
            Island.BeginAnimation(HeightProperty, new DoubleAnimation(ExpandedH + room, dur) { EasingFunction = ease });
    }

    private void EndNotice()
    {
        _noticeTimer.Stop();
        StopAlarm();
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
        else MakeRoomForNotice();
        UpdateVisibility();
    }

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
        if (line == WF.PowerLineStatus.Online) _lowBatteryWarned = 101;

        if (initial || _powerLine == WF.PowerLineStatus.Unknown) { _powerLine = line; return; }

        if (line != _powerLine)
        {
            if (!confirmed)
            {
                if (!_powerDebounce.IsEnabled) _powerDebounce.Start();
                return;
            }
            _powerLine = line;
            if (!S.BatteryNotices) return;
            if (line == WF.PowerLineStatus.Online)
                ShowNotice("", pct, true, Green, Loc.T("Cargando", "Charging"), $"{pct} %", 3);
            else
                ShowNotice("", pct, false, pct <= 20 ? Red : Color.FromRgb(240, 240, 240), Loc.T("Batería", "Battery"), $"{pct} %", 3);
            return;
        }
        if (!S.BatteryNotices) return;

        if (line == WF.PowerLineStatus.Offline)
        {
            foreach (int level in new[] { 5, 10, 20 })
            {
                if (pct <= level && _lowBatteryWarned > level)
                {
                    _lowBatteryWarned = level;
                    ShowNotice("", pct, false, Red, Loc.T("Batería baja", "Low battery"), $"{pct} %", 5);
                    break;
                }
            }
        }
    }

    private TimeSpan? _timerPausedLeft;
    private SoundPlayer? _alarmPlayer;
    private MemoryStream? _alarmStream;
    private static readonly Lazy<byte[]> MinimalChimeWav = new(BuildMinimalChimeWav);

    internal bool TimerRunning => _timerEnd != null || _timerPausedLeft != null;
    private bool TimerPaused => _timerPausedLeft != null;

    private TimeSpan TimerRemaining() =>
        _timerPausedLeft ?? (_timerEnd != null ? _timerEnd.Value - DateTime.Now : TimeSpan.Zero);

    internal void StartTimer(TimeSpan duration, bool announce = true)
    {
        StopAlarm();
        _timerPausedLeft = null;
        _timerEnd = DateTime.Now + duration;
        _timerTick.Start();
        OnTimerTick();
        if (announce) ShowNotice("TimerGeo", -1, false, Orange, Loc.T("Temporizador", "Timer"), FormatTimer(duration), 2.5);
    }

    internal void ToggleTimerPause()
    {
        if (_timerEnd != null)
        {
            var left = _timerEnd.Value - DateTime.Now;
            _timerPausedLeft = left > TimeSpan.Zero ? left : TimeSpan.FromSeconds(1);
            _timerEnd = null;
            _timerTick.Stop();
        }
        else if (_timerPausedLeft is { } left)
        {
            _timerPausedLeft = null;
            _timerEnd = DateTime.Now + left;
            _timerTick.Start();
        }
        UpdateTools();
        UpdateBubble();
    }

    internal void AddToTimer(TimeSpan extra)
    {
        if (!TimerRunning) { StartTimer(extra); return; }
        if (_timerPausedLeft is { } left) _timerPausedLeft = left + extra;
        else _timerEnd += extra;
        UpdateTools();
        UpdateBubble();
    }

    internal void CancelTimer()
    {
        _timerEnd = null;
        _timerPausedLeft = null;
        _timerTick.Stop();
        StopAlarm();
        UpdateTools();
        UpdateBubble();
    }

    private void OnTimerTick()
    {
        if (_timerEnd == null) return;
        var left = _timerEnd.Value - DateTime.Now;
        if (left <= TimeSpan.Zero)
        {
            CancelTimer();
            if (S.TimerSound) PlayAlarm();
            ShowNotice("TimerGeo", -1, false, Orange, Loc.T("Tiempo cumplido", "Time's up"), "0:00", 8);
            return;
        }
        UpdateTools();
        UpdateBubble();
    }

    internal static string FormatTimer(TimeSpan t)
    {
        var r = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(t.TotalSeconds)));
        return r.TotalHours >= 1 ? r.ToString(@"h\:mm\:ss") : $"{(int)r.TotalMinutes}:{r.Seconds:00}";
    }

    private void PlayAlarm()
    {
        StopAlarm();
        try
        {
            _alarmStream = new MemoryStream(MinimalChimeWav.Value, writable: false);
            _alarmPlayer = new SoundPlayer(_alarmStream);
            _alarmPlayer.Play();
            return;
        }
        catch { }
        SystemSounds.Asterisk.Play();
    }

    private void StopAlarm()
    {
        if (_alarmPlayer != null)
        {
            try { _alarmPlayer.Stop(); } catch { }
            try { _alarmPlayer.Dispose(); } catch { }
            _alarmPlayer = null;
        }
        if (_alarmStream != null)
        {
            try { _alarmStream.Dispose(); } catch { }
            _alarmStream = null;
        }
    }

    private static byte[] BuildMinimalChimeWav()
    {
        const int sampleRate = 44100;
        const double durationSec = 1.75;
        int samples = (int)(sampleRate * durationSec);
        int dataBytes = samples * 2;
        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms);

        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(dataBytes);

        // Muted wooden marimba strike: warm fundamental, brief damped body + faint 4th-harmonic mallet knock
        static double Marimba(double t, double start, double freq, double decay, double gain)
        {
            double u = t - start;
            if (u < 0 || u > decay * 6.5) return 0;
            const double attack = 0.005;
            double env = u < attack ? 0.5 * (1.0 - Math.Cos(Math.PI * u / attack)) : 1.0;
            double body = Math.Sin(2.0 * Math.PI * freq * u) * Math.Exp(-u / decay);
            double warmth = 0.06 * Math.Sin(2.0 * Math.PI * freq * 2.0 * u) * Math.Exp(-u / 0.045);
            double knock = 0.045 * Math.Sin(2.0 * Math.PI * freq * 4.0 * u) * Math.Exp(-u / 0.022);
            return gain * env * (body + warmth + knock);
        }

        // Three soft "pi-pí" muted marimba double-taps (D5 -> G5)
        const double fLow = 587.33;
        const double fHigh = 783.99;
        const double fadeOutStart = durationSec - 0.05;

        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / sampleRate;
            double s =
                Marimba(t, 0.000, fLow, 0.085, 0.28) + Marimba(t, 0.115, fHigh, 0.135, 0.35) +
                Marimba(t, 0.560, fLow, 0.085, 0.28) + Marimba(t, 0.675, fHigh, 0.135, 0.35) +
                Marimba(t, 1.120, fLow, 0.085, 0.25) + Marimba(t, 1.235, fHigh, 0.155, 0.32);

            if (t > fadeOutStart)
                s *= Math.Clamp((durationSec - t) / 0.05, 0.0, 1.0);
            short pcm = (short)Math.Round(Math.Clamp(s, -0.95, 0.95) * short.MaxValue);
            bw.Write(pcm);
        }

        return ms.ToArray();
    }

    private double TimerBubbleWidth => TimerBubble.ActualWidth > 10 ? TimerBubble.ActualWidth : 96;

    private void TimerBubble_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && TimerBubble.Visibility == Visibility.Visible) UpdateBubble();
    }

    private void UpdateBubble()
    {
        UpdateLyricSide();
        RefreshBubbleText();
        bool visible = (TimerRunning || ChronoActive) && !_fullscreen && !_expanded && !_noticeActive && !_volumeMiniTimer.IsEnabled;
        double sc = S.Scale;
        double gap = 8, bw = TimerBubbleWidth;
        bool beside = _shown && (_hasMedia || (Idle && !_tucked));
        string pos = S.Position;
        TimerBubble.HorizontalAlignment = pos switch
        {
            "Left" => HorizontalAlignment.Left,
            "Right" => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };
        double off = beside ? (CompactW + gap) * (_lyricSideShown ? 2 : 1) * sc : 0;
        TimerBubble.Margin = pos switch
        {
            "Left" => new Thickness(12 + off, 6, 0, 0),
            "Right" => new Thickness(0, 6, 12 + off, 0),
            _ when beside && _lyricsSide => new Thickness(0, 6, 2 * ((CompactW / 2 + gap + bw / 2) * sc - _islandShift), 0),
            _ => new Thickness(beside ? 2 * (CompactW / 2 + gap + bw / 2) * sc : 0, 6, 0, 0),
        };

        PlaceBubbleMenu(beside);
        if (!visible) SetBubbleMenu(false);

        bool isVisible = TimerBubble.Visibility == Visibility.Visible && TimerBubble.IsHitTestVisible;
        if (visible == isVisible) return;
        TimerBubble.IsHitTestVisible = visible;
        bool onLeftSide = pos == "Right" || (pos == "Center" && _lyricsSide);
        if (visible)
        {
            TimerBubble.Visibility = Visibility.Visible;
            var delay = TimeSpan.FromMilliseconds(110);
            var springX = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.38 };
            var springScale = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.42 };

            if (beside)
            {
                double slideFrom = onLeftSide ? 30 : -30;
                BubbleSlide.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(slideFrom, 0, TimeSpan.FromMilliseconds(420)) { BeginTime = delay, EasingFunction = springX });
            }
            else
            {
                BubbleSlide.BeginAnimation(TranslateTransform.XProperty, null);
                BubbleSlide.X = 0;
                BubbleSlide.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(-12, 0, TimeSpan.FromMilliseconds(360)) { BeginTime = delay, EasingFunction = springX });
            }

            var pop = new DoubleAnimation(0.78, 1.0, TimeSpan.FromMilliseconds(380)) { BeginTime = delay, EasingFunction = springScale };
            BubblePop.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            BubblePop.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            Fade(TimerBubble, TimerPaused ? 0.72 : 1, 240, 110);
        }
        else
        {
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(150);
            if (beside)
            {
                double slideTo = onLeftSide ? 18 : -18;
                BubbleSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(slideTo, dur) { EasingFunction = ease });
            }
            var shrink = new DoubleAnimation(0.86, dur) { EasingFunction = ease };
            BubblePop.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
            BubblePop.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);

            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease };
            fade.Completed += (_, _) =>
            {
                if (!TimerBubble.IsHitTestVisible)
                {
                    TimerBubble.Visibility = Visibility.Collapsed;
                    BubbleSlide.BeginAnimation(TranslateTransform.XProperty, null);
                    BubbleSlide.X = 0;
                }
            };
            TimerBubble.BeginAnimation(OpacityProperty, fade);
        }
    }

    private void ShowWelcome()
    {
        _fullscreen = false;
        PlaceWindow();
        BringIslandToTop();
        SetTucked(false);
        _shown = false;
        UpdateVisibility();
        SetExpanded(true);
        ShowNotice("SparkleGeo", -1, false, Blue, Loc.T("Bienvenido a Isla", "Welcome to Isla"), Loc.T("Usa ··· o clic derecho para más", "Use ··· or right-click for more"), 6);
        _peekTimer.Stop();
        _peekTimer.Interval = TimeSpan.FromSeconds(7);
        _peekTimer.Start();
    }

    private void TimerBubble_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        SetBubbleMenu(!_bubbleMenuOpen);
    }
}

public partial class MainWindow
{
    private async Task CheckForUpdateAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20));
            if (!await UpdateCheck.RunIfDueAsync()) return;
            await Dispatcher.InvokeAsync(() =>
                ShowNotice("SparkleGeo", -1, false, Blue, Loc.S("N_UpdateTitle"),
                    string.Format(Loc.S("N_UpdateValue"), S.LatestVersion), 6));
        }
        catch (Exception error) { Log.Error("Actualizaciones: aviso", error); }
    }
}
