using System;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Isla;

public partial class MainWindow
{
    private void Island_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_tucked) return;
        _mouseOver = true;
        _collapseTimer.Stop();
        _peekTimer.Stop();
        if (_shown && _hasMedia && !Idle && S.OpenOnHover && !_welcomeBack) { OpenIsland(); GuideDid(GuideStep.Open); }
    }

    private void Island_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_noticeActive && !_expanded) { EndNotice(); e.Handled = true; return; }
        if (!_shown || _expanded || !(_hasMedia || Idle)) return;
        _peekTimer.Stop();
        OpenIsland();
        GuideDid(GuideStep.Open);
        e.Handled = true;
    }

    private void OpenIsland()
    {
        if (_lyricSideShown) SetLyricsOpen(true);
        else SetExpanded(true);
    }

    private void Island_MouseLeave(object sender, MouseEventArgs e)
    {
        _mouseOver = false;
        _lastActivity = Environment.TickCount64;
        if (_lyricsOpen || CustomPickerLocked) return;
        _collapseTimer.Stop();
        _collapseTimer.Start();
    }

    private void Peek()
    {
        if (_mouseOver || _lyricsOpen || CustomPickerLocked || SettingsOpen || !S.PeekOnTrackChange) return;
        if (_tucked) SetTucked(false);
        SetExpanded(true);
        _peekTimer.Stop();
        _peekTimer.Interval = TimeSpan.FromSeconds(Math.Max(0.5, S.PeekSeconds));
        _peekTimer.Start();
    }

    private void SetExpanded(bool expand, bool force = false)
    {
        if (_expanded == expand && !force) return;
        bool wasExpanded = _expanded;
        _expanded = expand;
        if (expand && _volumeMiniTimer.IsEnabled) CancelVolumePill();
        if (!expand)
        {
            _customOpen = false;
            _lastActivity = Environment.TickCount64;
        }
        UpdateBubble();
        PlaceCard();
        double h = !expand ? CompactH : _noticeActive ? ExpandedH + NoticeRoom : ExpandedH;
        double w = !expand ? (_noticeActive ? NoticeW : CompactW) : _lyricsOpen ? ExpandedLyricsW : ExpandedW;
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = expand ? 0.3 : 0.2 };
        var dur = TimeSpan.FromMilliseconds(expand ? 450 : 340);

        Island.BeginAnimation(WidthProperty, new DoubleAnimation(w, dur) { EasingFunction = ease });
        Island.BeginAnimation(HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease });
        Island.BeginAnimation(Border.CornerRadiusProperty,
            new CornerRadiusAnimation(new CornerRadius(expand ? ExpandedR : CompactR), dur) { EasingFunction = ease });

        if (expand != wasExpanded)
        {
            Fade(CompactPanel, expand || _noticeActive ? 0 : 1, expand ? 90 : 220, expand ? 0 : 160);
            Fade(ExpandedPanel, expand ? 1 : 0, expand ? 260 : 90, expand ? 140 : 0);
            Fade(BackdropLayer, expand && !Idle ? 1 : 0, expand ? 380 : 200, 0);
        }
        if (expand != wasExpanded && _noticeActive)
        {
            PlaceNotice(expand);
            NoticePanel.BeginAnimation(OpacityProperty, null);
            NoticePanel.Opacity = 0;
            Fade(NoticePanel, 1, 260, 140);
        }
        ExpandedPanel.BeginAnimation(MarginProperty, new ThicknessAnimation(
            new Thickness(0, expand && _noticeActive ? NoticeRoom : 0, 0, 0), dur));
        ExpandedPanel.IsHitTestVisible = expand;
        if (!expand && wasExpanded) SetFillNow(ProgressFill.Width);
        if (!expand && wasExpanded && !_hasMedia) Dispatcher.BeginInvoke(UpdateVisibility);

        if (expand && !wasExpanded) { ShowView(Idle ? HomeView : PlayerView, animate: false); RefreshModes(); }

        if (expand) Dispatcher.InvokeAsync(() => { UpdateProgress(animate: wasExpanded); UpdateVolumeUi(); }, DispatcherPriority.Loaded);
    }

    private void IslandInner_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double r = Math.Max(0, Island.CornerRadius.TopLeft - 1);
        r = Math.Min(r, Math.Min(e.NewSize.Width, e.NewSize.Height) / 2);
        var clip = new RectangleGeometry(new Rect(e.NewSize), r, r);
        clip.Freeze();
        IslandInner.Clip = clip;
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
        if (_fullscreen && _volumeMiniTimer.IsEnabled) { HideVolumeMini(); return; }
        bool show = (_hasMedia || S.AlwaysPresent || _noticeActive || _volumeMiniTimer.IsEnabled || MenuOpen || _card != null || SettingsOpen) && !_fullscreen;
        PlaceCard();
        if (_hasMedia) GuideDid(GuideStep.Music);
        ApplyIdle();
        UpdateBubble();
        if (show == _shown)
        {
            if (_shown && ShouldTuck() != _tucked) SetTucked(!_tucked);
            return;
        }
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

    private void BuildEqualizer(Panel host, double barWidth, double height)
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
            _eqBars[i] = bar;
        }
    }

    private TimeSpan _lastLyricFrame;

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!_shown) return;

        // En pantallas de 120 Hz o más la letra va a unos 50-60 cuadros: cada uno cuesta CPU. A 60 y 75 Hz no se salta ninguno.
        var frame = e is RenderingEventArgs r ? r.RenderingTime : TimeSpan.Zero;
        if (frame < _lastLyricFrame || (frame - _lastLyricFrame).TotalMilliseconds >= 12)
        {
            _lastLyricFrame = frame;
            if (_lyricsOpen) SingActiveLine();
            if (_lyricSideShown) UpdateLyricSideLine();
        }

        long now = Environment.TickCount64;
        if (now - _lastEqTick < 32) return;
        _lastEqTick = now;

        bool live = _playing && _audio.IsReceiving;
        for (int b = 0; b < 4; b++)
        {
            float target = live ? Volatile.Read(ref _audio.Levels[b]) : 0f;
            float cur = _shownLevels[b];
            float next = cur + (target - cur) * (target > cur ? 0.7f : 0.3f);
            if (Math.Abs(next - cur) < 0.004f) continue;
            _shownLevels[b] = next;

            double sy = 0.22 + 0.78 * next;
            ((ScaleTransform)_eqBars[b].RenderTransform).ScaleY = sy;
        }

        if (_lyricsOpen && now - _lastLyricsTick > 30)
        {
            _lastLyricsTick = now;
            UpdateLyrics();
        }

        if (!_playing && !_lyricsOpen && BarsAtRest()) UpdateRenderLoop();
    }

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

        under.BeginAnimation(OpacityProperty, null);
        under.Opacity = 0;
        under.Background = brush;
        Panel.SetZIndex(under, 1);
        Panel.SetZIndex(top, 0);
        under.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
        top.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120))
        {
            BeginTime = TimeSpan.FromMilliseconds(ms)
        });
    }

    private void FadeSwapText(TextBlock tb, string text)
    {
        if (tb.Text == text) return;
        if (string.IsNullOrEmpty(tb.Text))
        {
            tb.Text = text;
            if (ReferenceEquals(tb, CompactTitle)) ScheduleCompactMarquee();
            return;
        }

        double dir = Environment.TickCount64 - _wentBackAt < 1500 ? -1 : 1;
        var slide = EnsureSlideTransform(tb);

        var fadeOut = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140));
        fadeOut.Completed += (_, _) =>
        {
            tb.Text = text;
            var dur = TimeSpan.FromMilliseconds(320);
            tb.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur));
            slide.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(16 * dir, 0, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            if (ReferenceEquals(tb, CompactTitle)) ScheduleCompactMarquee();
        };
        slide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-10 * dir, TimeSpan.FromMilliseconds(140)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } });
        tb.BeginAnimation(OpacityProperty, fadeOut);
    }

    private static TranslateTransform EnsureSlideTransform(TextBlock tb)
    {
        if (tb.RenderTransform is TransformGroup { IsFrozen: false } tg && tg.Children.Count >= 1 && tg.Children[0] is TranslateTransform first)
            return first;
        if (tb.RenderTransform is TranslateTransform { IsFrozen: false } single)
            return single;
        var slide = new TranslateTransform();
        tb.RenderTransform = slide;
        return slide;
    }

    private TranslateTransform? _marqueeTransform;

    private void ScheduleCompactMarquee()
    {
        if (_marqueeTransform != null)
        {
            _marqueeTransform.BeginAnimation(TranslateTransform.XProperty, null);
            _marqueeTransform.X = 0;
        }
        CompactTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        string title = CompactTitle.Text;
        if (string.IsNullOrEmpty(title)) return;

        Dispatcher.InvokeAsync(() =>
        {
            if (CompactTitle.Text != title || _expanded) return;
            double avail = CompactTitleClip.ActualWidth;
            if (avail <= 20) return;

            var typeface = new Typeface(CompactTitle.FontFamily, FontStyles.Normal, CompactTitle.FontWeight, FontStretches.Normal);
            var ft = new FormattedText(title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                typeface, CompactTitle.FontSize, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double overflow = ft.Width - avail;
            if (overflow <= 6) return;

            CompactTitle.TextTrimming = TextTrimming.None;
            if (CompactTitle.RenderTransform is not TransformGroup { IsFrozen: false } tg || tg.Children.Count < 2)
            {
                var slide = CompactTitle.RenderTransform is TranslateTransform { IsFrozen: false } t ? t : new TranslateTransform();
                _marqueeTransform = new TranslateTransform();
                tg = new TransformGroup { Children = { slide, _marqueeTransform } };
                CompactTitle.RenderTransform = tg;
            }
            else _marqueeTransform = (TranslateTransform)tg.Children[1];

            double scrollSec = Math.Clamp(overflow / 32.0, 1.8, 7.0);
            var anim = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromSeconds(1.2) };
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(-(overflow + 8), KeyTime.FromTimeSpan(TimeSpan.FromSeconds(scrollSec)),
                new SineEase { EasingMode = EasingMode.EaseInOut }));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(-(overflow + 8), KeyTime.FromTimeSpan(TimeSpan.FromSeconds(scrollSec + 1.2))));
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(scrollSec * 1.5 + 1.2)),
                new CubicEase { EasingMode = EasingMode.EaseOut }));
            anim.Completed += (_, _) =>
            {
                if (CompactTitle.Text == title) CompactTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            };
            _marqueeTransform.BeginAnimation(TranslateTransform.XProperty, anim);
        }, DispatcherPriority.Loaded);
    }

    private long _wentBackAt = -10000;
    private bool? _shownPlaying;

    private void SwapPlayIcon()
    {
        if (PlayIcon.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
        {
            PlayIcon.RenderTransformOrigin = new Point(0.5, 0.5);
            PlayIcon.RenderTransform = scale = new ScaleTransform();
        }

        var shrink = new DoubleAnimation(0.4, TimeSpan.FromMilliseconds(90));
        shrink.Completed += (_, _) =>
        {
            PlayIcon.Data = _shownPlaying == true ? _pauseGeo : _playGeo;
            var pop = new DoubleAnimation(1, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.7 }
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            PlayIcon.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        PlayIcon.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, TimeSpan.FromMilliseconds(90)));
    }

    private void AnimateArtForPlayback(bool playing)
    {
        var delay = TimeSpan.FromMilliseconds(playing ? 0 : 250);
        var dur = TimeSpan.FromMilliseconds(playing ? 520 : 420);
        IEasingFunction ease = playing
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 }
            : new CubicEase { EasingMode = EasingMode.EaseOut };

        foreach (var frame in new[] { ArtSmallFrame, ArtBigFrame })
        {
            if (frame.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
            {
                frame.RenderTransformOrigin = new Point(0.5, 0.5);
                frame.RenderTransform = scale = new ScaleTransform();
            }
            var size = new DoubleAnimation(playing ? 1 : 0.84, dur) { BeginTime = delay, EasingFunction = ease };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, size);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, size);
            frame.BeginAnimation(OpacityProperty, new DoubleAnimation(playing ? 1 : 0.65, dur) { BeginTime = delay });
        }
    }

    private DispatcherTimer? _pauseSettle;
    private bool? _compactPlaying;

    private void QueueCompactPlayback()
    {
        if (_pauseSettle == null)
        {
            _pauseSettle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _pauseSettle.Tick += (_, _) => { _pauseSettle.Stop(); AnimateCompactPlayback(); };
        }
        _pauseSettle.Stop();
        _pauseSettle.Start();
    }

    private void AnimateCompactPlayback()
    {
        bool playing = _playing;
        if (_compactPlaying == playing) return;
        bool first = _compactPlaying == null;
        _compactPlaying = playing;
        UpdateBubble();

        var pop = new DoubleAnimation(playing ? 0.3 : 1, TimeSpan.FromMilliseconds(playing ? 220 : 460))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = playing ? 0 : 0.35 }
        };
        PauseMarkScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        PauseMarkScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        Fade(PauseMark, playing ? 0 : 1, 300, 0);
        Fade(EqSmall, playing ? 1 : 0, 340, playing ? 120 : 0);

        if (!playing && !first)
        {
            CompactSubRow.Visibility = Visibility.Visible;
            var pauseAnim = Frames((0, 0), (1, 260), (1, 1600), (0, 1900));
            pauseAnim.Completed += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(_artist)) CompactSubRow.Visibility = Visibility.Collapsed;
            };
            PauseLabel.BeginAnimation(OpacityProperty, pauseAnim);
            CompactArtist.BeginAnimation(OpacityProperty, Frames((0, 160), (0, 1760), (1, 2100)));
        }
        else
        {
            Fade(PauseLabel, 0, 120, 0);
            Fade(CompactArtist, 1, 200, 80);
            CompactSubRow.Visibility = string.IsNullOrWhiteSpace(_artist) ? Visibility.Collapsed : Visibility.Visible;
        }

        if (first || !_shown || _expanded) return;
        var squash = new DoubleAnimationUsingKeyFrames();
        squash.KeyFrames.Add(new EasingDoubleKeyFrame(playing ? 1.025 : 0.96, TimeSpan.FromMilliseconds(260),
            new SineEase { EasingMode = EasingMode.EaseInOut }));
        squash.KeyFrames.Add(new EasingDoubleKeyFrame(1, TimeSpan.FromMilliseconds(700),
            new SineEase { EasingMode = EasingMode.EaseInOut }));
        IslandScale.BeginAnimation(ScaleTransform.ScaleXProperty, squash);
        IslandScale.BeginAnimation(ScaleTransform.ScaleYProperty, squash);
    }

    private static DoubleAnimationUsingKeyFrames Frames(params (double Value, int At)[] steps)
    {
        var anim = new DoubleAnimationUsingKeyFrames();
        foreach (var (value, at) in steps)
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(value, TimeSpan.FromMilliseconds(at)));
        return anim;
    }

    private static void Nudge(UIElement button, double distance)
    {
        var move = new TranslateTransform();
        button.RenderTransform = move;
        var push = new DoubleAnimation(distance, TimeSpan.FromMilliseconds(110))
        {
            AutoReverse = true,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        move.BeginAnimation(TranslateTransform.XProperty, push);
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

    private void ApplyDim(int ms)
    {
        double d = Math.Clamp(S.BackdropDim, 0, 100) / 100 * 0.8;
        double top = Math.Min(1, d * 0.6), bottom = Math.Min(1, d * 1.1);
        if (S.ArtBackground && _artLight > 0)
        {
            const double maxLight = 0.2;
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
        Color from = stop.Color;
        stop.BeginAnimation(GradientStop.ColorProperty, null);
        stop.Color = c;
        stop.BeginAnimation(GradientStop.ColorProperty,
            new ColorAnimation(from, c, TimeSpan.FromMilliseconds(ms)) { FillBehavior = FillBehavior.Stop });
    }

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

    private static BitmapSource BlurredBackdrop(BitmapSource art)
    {
        const int size = 72;
        var visual = new DrawingVisual
        {
            Effect = new BlurEffect
            {
                Radius = 22,
                KernelType = KernelType.Gaussian,
                RenderingBias = RenderingBias.Quality
            }
        };
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(art, new Rect(-24, -24, size + 48, size + 48));
        }
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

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
}

internal sealed class CornerRadiusAnimation : AnimationTimeline
{
    public CornerRadius? From { get; set; }
    public CornerRadius To { get; set; }
    public IEasingFunction? EasingFunction { get; set; }

    public CornerRadiusAnimation() { }
    public CornerRadiusAnimation(CornerRadius to, Duration duration) { To = to; Duration = duration; }

    public override Type TargetPropertyType => typeof(CornerRadius);

    protected override Freezable CreateInstanceCore() => new CornerRadiusAnimation
    {
        From = From, To = To, Duration = Duration, EasingFunction = EasingFunction
    };

    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock clock)
    {
        var origin = From ?? (defaultOriginValue is CornerRadius cr ? cr : default);
        double t = clock.CurrentProgress ?? 0;
        if (EasingFunction != null) t = EasingFunction.Ease(t);
        static double Lerp(double a, double b, double k) => Math.Max(0, a + (b - a) * k);
        return new CornerRadius(
            Lerp(origin.TopLeft, To.TopLeft, t),
            Lerp(origin.TopRight, To.TopRight, t),
            Lerp(origin.BottomRight, To.BottomRight, t),
            Lerp(origin.BottomLeft, To.BottomLeft, t));
    }
}
