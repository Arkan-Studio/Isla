using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace Isla;

public enum InstallerMode
{
    Install,
    PreviewInstall,
    Uninstall,
    PreviewUninstall
}

public partial class InstallerWindow : Window
{
    private readonly InstallerMode _mode;
    private readonly bool _preview;
    private readonly bool _uninstall;
    private bool _busy;
    private bool _transitioning;
    private bool _english;
    private bool _installedInSession;
    private bool _finalized;
    private bool _uninstallDone;
    private bool _closingAnimated;

    private bool _heroExpanded;
    private bool _heroPinned;
    private bool _heroPlaying = true;
    private double _heroProgress = 0.42;

    private double _progressDisplayed;
    private double _progressTarget;
    private int _progressLastInt = -1;
    private bool _progressCounterHooked;
    private long _progressLastTick;

    private int _step = 1;
    private int _showcaseIndex;
    private int _demoTimerSeconds = 299; // 04:59
    private double _stopwatchSec;
    private double _karaokeSec;
    private double _karaokeTotalSec = 14.0;
    private int _activeKaraokeLine = -1;
    private double _shelfPhase;
    private int _shelfStage = -1;
    private double _noticePhase;
    private int _noticeIndex = -1;
    private bool _privateCounterHooked;
    private long _privateCounterStartTick;
    private int _lastTelemetryVal = -1;
    private int _lastNativeVal = -1;
    private long _lastStageTick;

    private readonly List<LyricText> _karaokeControls = new();
    private readonly List<LyricLine> _karaokeLines = new();

    private readonly DispatcherTimer _liveDemoTimer;
    private readonly DispatcherTimer _stageMotionTimer;

    private static readonly Color ColActive = Color.FromRgb(250, 250, 252);
    private static readonly Color ColPassed = Color.FromRgb(10, 132, 255);
    private static readonly Color ColIdle = Color.FromRgb(43, 43, 48);
    private static readonly Color ColSubtle = Color.FromRgb(142, 142, 150);
    private static readonly Color ColLyricDim = Color.FromArgb(88, 250, 250, 252);

    private static readonly SolidColorBrush BrushGreen = Freeze(new SolidColorBrush(Color.FromRgb(48, 209, 88)));
    private static readonly SolidColorBrush BrushAmber = Freeze(new SolidColorBrush(Color.FromRgb(251, 146, 60)));
    private static readonly SolidColorBrush BrushRed = Freeze(new SolidColorBrush(Color.FromRgb(255, 69, 58)));
    private static readonly SolidColorBrush BrushBlue = Freeze(new SolidColorBrush(Color.FromRgb(10, 132, 255)));
    private static readonly SolidColorBrush BrushGreenBg = Freeze(new SolidColorBrush(Color.FromArgb(36, 48, 209, 88)));
    private static readonly SolidColorBrush BrushAmberBg = Freeze(new SolidColorBrush(Color.FromArgb(36, 251, 146, 60)));
    private static readonly SolidColorBrush BrushBlueBg = Freeze(new SolidColorBrush(Color.FromArgb(36, 10, 132, 255)));
    private static readonly SolidColorBrush BrushRedBg = Freeze(new SolidColorBrush(Color.FromArgb(32, 255, 69, 58)));
    private static readonly SolidColorBrush BrushRedSoft = Freeze(new SolidColorBrush(Color.FromRgb(255, 105, 97)));
    private static readonly SolidColorBrush BrushBlueSoft = Freeze(new SolidColorBrush(Color.FromRgb(84, 168, 255)));
    private static readonly SolidColorBrush BrushBorderIdle = Freeze(new SolidColorBrush(Color.FromArgb(32, 255, 255, 255)));
    private static readonly SolidColorBrush BrushShelfRest = Freeze(new SolidColorBrush(Color.FromArgb(52, 255, 255, 255)));
    private static readonly SolidColorBrush BrushShelfHot = Freeze(new SolidColorBrush(Color.FromArgb(140, 84, 168, 255)));
    private static readonly SolidColorBrush BrushTargetHot = Freeze(new SolidColorBrush(Color.FromArgb(136, 48, 209, 88)));

    private static SolidColorBrush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

    public InstallerWindow(InstallerMode mode = InstallerMode.Install)
    {
        _mode = mode;
        _preview = mode is InstallerMode.PreviewInstall or InstallerMode.PreviewUninstall;
        _uninstall = mode is InstallerMode.Uninstall or InstallerMode.PreviewUninstall;

        InitializeComponent();
        Icon = MainWindow.AppIconImage;

        if (!_preview && !_uninstall && Installer.IsAlreadyInstalled())
        {
            AutoStartCheck.IsChecked = MainWindow.IsAutoStart();
            DesktopCheck.IsChecked = File.Exists(Installer.DesktopShortcut);
        }

        if (!_preview && !_uninstall)
        {
            NetLyricsCheck.IsChecked = Settings.Current.OnlineLyrics;
            NetIconsCheck.IsChecked = Settings.Current.SiteIcons;
            NetUpdatesCheck.IsChecked = Settings.Current.CheckUpdates;
        }

        _english = string.Equals(Settings.Current.Language, "en", StringComparison.OrdinalIgnoreCase);
        if (_english)
        {
            LangThumbX.X = 34;
            LangEsBtn.Foreground = new SolidColorBrush(ColSubtle);
            LangEnBtn.Foreground = new SolidColorBrush(ColActive);
        }

        _liveDemoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _liveDemoTimer.Tick += LiveDemoTimer_Tick;

        _stageMotionTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(33) };
        _stageMotionTimer.Tick += StageMotionTimer_Tick;

        ApplyLanguage();

        if (_uninstall)
        {
            WelcomeView.Visibility = Visibility.Collapsed;
            UninstallView.Visibility = Visibility.Visible;
            UninstallView.Opacity = 1;
            UpdateUninstallChromeForStep(1, animate: false);
            UpdateUninstallDataUi();
            UpdateUninstallFeedbackState();
            SetAmbientMood(Color.FromArgb(38, 255, 69, 58), Color.FromArgb(12, 255, 105, 97), 0.88, 1.0, animate: false);
        }
        else
        {
            UpdateChromeForStep(1, animate: false);
        }
    }

    // ─── Recorte geométrico redondeado real (evita esquinas cuadradas en WPF) ───

    private void RootClipHost_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyRoundedClip(RootClipHost, e.NewSize, 21);
    private void HeroPillClip_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyRoundedClip(HeroPillClip, e.NewSize, Math.Max(0, HeroPill.CornerRadius.TopLeft - 1));
    private void ShowcaseStageClip_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyRoundedClip(ShowcaseStageClip, e.NewSize, 15);
    private void ProgressTrack_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyRoundedClip(ProgressTrack, e.NewSize, 3.5);
    private void DonePillClip_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyRoundedClip(DonePillClip, e.NewSize, 30);
    private void UProgressTrack_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyRoundedClip(UProgressTrack, e.NewSize, 3.5);
    private void UDonePillClip_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyRoundedClip(UDonePillClip, e.NewSize, 29);

    private static void ApplyRoundedClip(FrameworkElement element, Size size, double radius)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        double r = Math.Min(radius, Math.Min(size.Width, size.Height) / 2);
        var geo = new RectangleGeometry(new Rect(size), r, r);
        geo.Freeze();
        element.Clip = geo;
    }

    // ─── Iluminación especular reactiva al cursor ───

    private void RootCard_MouseEnter(object sender, MouseEventArgs e)
    {
        CursorSpotlight.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void RootCard_MouseLeave(object sender, MouseEventArgs e)
    {
        CursorSpotlight.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void RootCard_MouseMove(object sender, MouseEventArgs e)
    {
        Point pos = e.GetPosition(RootClipHost);
        SpotTransform.X = pos.X - 180;
        SpotTransform.Y = pos.Y - 180;
    }

    private void SetAmbientMood(Color inner, Color mid, double opacity, double scale, bool animate)
    {
        var dur = TimeSpan.FromMilliseconds(animate ? 420 : 0);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        if (animate)
        {
            GlowStop0.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(inner, dur) { EasingFunction = ease });
            GlowStop1.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(mid, dur) { EasingFunction = ease });
            AmbientGlow.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, dur) { EasingFunction = ease });
            AmbientGlowScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scale, dur) { EasingFunction = ease });
            AmbientGlowScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scale, dur) { EasingFunction = ease });
        }
        else
        {
            GlowStop0.Color = inner;
            GlowStop1.Color = mid;
            AmbientGlow.Opacity = opacity;
            AmbientGlowScale.ScaleX = scale;
            AmbientGlowScale.ScaleY = scale;
        }
    }

    // ─── Apertura y salida coreografiadas ───

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fadeDur = TimeSpan.FromMilliseconds(260);
        var moveDur = TimeSpan.FromMilliseconds(320);

        RootCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, fadeDur) { EasingFunction = ease });
        ShadowHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, fadeDur) { EasingFunction = ease });
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.965, 1, moveDur) { EasingFunction = ease });
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.965, 1, moveDur) { EasingFunction = ease });
        ShadowScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.965, 1, moveDur) { EasingFunction = ease });
        ShadowScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.965, 1, moveDur) { EasingFunction = ease });
        RootY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, moveDur) { EasingFunction = ease });
        ShadowY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, moveDur) { EasingFunction = ease });

        if (!_uninstall)
        {
            AnimateWelcomeEntrance();
            StartWelcomeMotion();
            _liveDemoTimer.Start();
        }
    }

    private void AnimateWelcomeEntrance()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        (UIElement el, TranslateTransform tr, int delay)[] items =
        [
            (WelcomeStage, WelcomeStageY, 40),
            (WelcomeTitleText, WelcomeTitleY, 120),
            (WelcomeSubText, WelcomeSubY, 175),
            (WelcomePillars, WelcomePillarsY, 235)
        ];

        foreach (var (el, tr, delay) in items)
        {
            el.Opacity = 0;
            tr.Y = 14;
            var begin = TimeSpan.FromMilliseconds(delay);
            el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)) { BeginTime = begin, EasingFunction = ease });
            tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(360)) { BeginTime = begin, EasingFunction = ease });
        }
    }

    private async Task CloseWithAscendAsync(bool runPostInstall)
    {
        if (_closingAnimated) return;
        _closingAnimated = true;
        _busy = true;

        if (runPostInstall && !_preview)
            ApplyPostInstallChoices(launchIfChecked: true);

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var dur = TimeSpan.FromMilliseconds(210);

        RootCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
        ShadowHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, dur) { EasingFunction = ease });
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, dur) { EasingFunction = ease });
        ShadowScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, dur) { EasingFunction = ease });
        ShadowScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, dur) { EasingFunction = ease });
        RootY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-26, dur) { EasingFunction = ease });
        ShadowY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-26, dur) { EasingFunction = ease });

        await Task.Delay(215);
        _busy = false;
        Close();
    }

    // ─── Paso 1: Isla viva e interactiva ───

    private void StartWelcomeMotion()
    {
        var sine = new SineEase { EasingMode = EasingMode.EaseInOut };
        WelcomeHalo.BeginAnimation(OpacityProperty, new DoubleAnimation(0.50, 0.90, TimeSpan.FromMilliseconds(2400))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = sine
        });

        if (_heroPlaying) StartHeroWaves();
        else StopHeroWaves();
    }

    private void StopWelcomeMotion()
    {
        WelcomeHalo.BeginAnimation(OpacityProperty, null);
        StopHeroWaves();
    }

    private void StartHeroWaves()
    {
        AnimateWaveBar(W1, 6, 16, 520, 0);
        AnimateWaveBar(W2, 10, 22, 430, 90);
        AnimateWaveBar(W3, 13, 24, 390, 180);
        AnimateWaveBar(W4, 9, 20, 470, 60);
        AnimateWaveBar(W5, 5, 14, 550, 140);
    }

    private void StopHeroWaves()
    {
        Border[] bars = [W1, W2, W3, W4, W5];
        double[] restScale = [0.38, 0.42, 0.46, 0.40, 0.42];
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        for (int i = 0; i < bars.Length; i++)
        {
            var st = EnsureWaveScale(bars[i]);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(restScale[i], TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        }
    }

    private void HeroPill_MouseEnter(object sender, MouseEventArgs e)
    {
        SetHeroExpanded(true);
    }

    private void HeroPill_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_heroPinned) SetHeroExpanded(false);
    }

    private void HeroPill_Click(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideControl<ButtonBase>(e.OriginalSource as DependencyObject)) return;
        _heroPinned = !_heroPinned;
        SetHeroExpanded(_heroPinned);
        UpdateHeroHint();
        e.Handled = true;
    }

    private void HeroPlayPause_Click(object sender, RoutedEventArgs e)
    {
        _heroPlaying = !_heroPlaying;
        HeroPlayIcon.Data = (Geometry)FindResource(_heroPlaying ? "PauseGeo" : "PlayGeo");

        if (_heroPlaying) StartHeroWaves();
        else StopHeroWaves();

        HeroTrackSub.Text = _heroPlaying
            ? "Lumen & Echo"
            : (_english ? "Paused" : "En pausa");

        e.Handled = true;
    }

    private void UpdateHeroHint()
    {
        if (_heroPinned)
            HeroHintText.Text = _english ? "Pinned · Click again to collapse" : "Fijada · Haz clic de nuevo para contraer";
        else if (_heroExpanded)
            HeroHintText.Text = _english ? "Click to pin · Use ❚❚ to pause" : "Haz clic para fijar · Pulsa ❚❚ para pausar";
        else
            HeroHintText.Text = _english ? "Hover or click Isla" : "Pasa el cursor o haz clic en Isla";
    }

    private void SetHeroExpanded(bool expand)
    {
        if (_heroExpanded == expand) return;
        _heroExpanded = expand;

        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = expand ? 0.20 : 0.12 };
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(expand ? 390 : 310);

        HeroPill.BeginAnimation(WidthProperty, new DoubleAnimation(expand ? 356 : 144, dur) { EasingFunction = spring });
        HeroPill.BeginAnimation(HeightProperty, new DoubleAnimation(expand ? 78 : 46, dur) { EasingFunction = spring });
        HeroPill.BeginAnimation(Border.CornerRadiusProperty, new CornerRadiusAnimation(new CornerRadius(expand ? 24 : 23), dur) { EasingFunction = spring });

        double artScale = expand ? 1.38 : 1.0;
        HeroArtScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(artScale, dur) { EasingFunction = ease });
        HeroArtScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(artScale, dur) { EasingFunction = ease });

        HeroExpandInfo.IsHitTestVisible = expand;
        HeroExpandInfo.BeginAnimation(OpacityProperty, new DoubleAnimation(expand ? 1 : 0, TimeSpan.FromMilliseconds(expand ? 220 : 120))
        {
            BeginTime = TimeSpan.FromMilliseconds(expand ? 90 : 0),
            EasingFunction = ease
        });

        UpdateHeroHint();
    }

    // ─── Temporizadores de demostraciones vivas (Pasos 1 y 2) ───

    private void LiveDemoTimer_Tick(object? sender, EventArgs e)
    {
        if (_step == 1 && _heroPlaying)
        {
            _heroProgress = _heroProgress >= 0.94 ? 0.16 : _heroProgress + 0.045;
            double trackW = HeroMiniTrack.ActualWidth > 0 ? HeroMiniTrack.ActualWidth : 156;
            HeroMiniFill.BeginAnimation(WidthProperty, new DoubleAnimation(trackW * _heroProgress, TimeSpan.FromMilliseconds(900))
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
        }
        else if (_step == 2 && _showcaseIndex == 1)
        {
            _demoTimerSeconds = _demoTimerSeconds <= 1 ? 299 : _demoTimerSeconds - 1;
            StageTimerValue.Text = $"{_demoTimerSeconds / 60:00}:{_demoTimerSeconds % 60:00}";
        }
    }

    private void StageMotionTimer_Tick(object? sender, EventArgs e)
    {
        if (_step != 2)
        {
            _stageMotionTimer.Stop();
            return;
        }

        long now = Environment.TickCount64;
        double dt = _lastStageTick > 0 ? Math.Clamp((now - _lastStageTick) / 1000.0, 0.005, 0.12) : 0.033;
        _lastStageTick = now;

        if (_showcaseIndex == 0)
            TickMusicKaraoke(dt);
        else if (_showcaseIndex == 1)
            TickUtilitiesDemo(dt);
        else
            _stageMotionTimer.Stop();
    }

    // ─── Escena 0: Letras palabra por palabra reales con LyricText + scroll suave ───

    private static LyricLine MakeTimedLine(ref double cursorSec, double wordDuration, double lineGap, params string[] words)
    {
        var timedWords = new List<LyricWord>(words.Length);
        double lineStart = cursorSec;
        for (int i = 0; i < words.Length; i++)
        {
            double wStart = cursorSec;
            double wEnd = cursorSec + wordDuration;
            string text = i < words.Length - 1 ? words[i] + " " : words[i];
            timedWords.Add(new LyricWord(TimeSpan.FromSeconds(wStart), TimeSpan.FromSeconds(wEnd), text));
            cursorSec = wEnd;
        }
        double lineEnd = cursorSec;
        cursorSec += lineGap;
        return new LyricLine(TimeSpan.FromSeconds(lineStart), string.Join(" ", words))
        {
            End = TimeSpan.FromSeconds(lineEnd),
            Words = timedWords
        };
    }

    private void RebuildKaraokeLyrics()
    {
        _karaokeControls.Clear();
        _karaokeLines.Clear();
        StageLyricsStack.Children.Clear();

        double t = 0.0;
        if (_english)
        {
            _karaokeLines.Add(MakeTimedLine(ref t, 0.01, 0.20, "Just", "the", "music", "in", "real", "time"));
            _karaokeLines.Add(MakeTimedLine(ref t, 0.56, 0.45, "Soft", "amber", "glow", "at", "midnight"));
            _karaokeLines.Add(MakeTimedLine(ref t, 0.54, 0.45, "Every", "word", "glides", "right", "on", "beat"));
            _karaokeLines.Add(MakeTimedLine(ref t, 0.58, 0.45, "Clear", "sound", "floating", "above", "it", "all"));
            _karaokeLines.Add(MakeTimedLine(ref t, 0.56, 0.70, "Just", "the", "music", "in", "real", "time"));
        }
        else
        {
            _karaokeLines.Add(MakeTimedLine(ref t, 0.01, 0.20, "Solo", "el", "sonido", "en", "tiempo", "real"));
            _karaokeLines.Add(MakeTimedLine(ref t, 0.56, 0.45, "Suave", "luz", "de", "cobre", "al", "caer"));
            _karaokeLines.Add(MakeTimedLine(ref t, 0.54, 0.45, "Cada", "palabra", "sigue", "el", "ritmo", "real"));
            _karaokeLines.Add(MakeTimedLine(ref t, 0.58, 0.45, "Tu", "música", "flota", "sin", "estorbar"));
            _karaokeLines.Add(MakeTimedLine(ref t, 0.56, 0.70, "Solo", "el", "sonido", "en", "tiempo", "real"));
        }
        _karaokeTotalSec = t;

        var font = (FontFamily)FindResource("SFSemibold");
        foreach (var line in _karaokeLines)
        {
            var ctrl = new LyricText(line.Text, font, FontWeights.SemiBold, 13.5, ColLyricDim, line)
            {
                Lift = true,
                Highlight = Colors.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 5, 0, 5)
            };
            _karaokeControls.Add(ctrl);
            StageLyricsStack.Children.Add(ctrl);
        }

        _karaokeSec = _karaokeLines[1].Time.TotalSeconds;
        _activeKaraokeLine = 1;
        StageLyricsScrollY.BeginAnimation(TranslateTransform.YProperty, null);
        StageLyricsScrollY.Y = 30.0 - 29.0;
    }

    private void TickMusicKaraoke(double dt)
    {
        if (_karaokeLines.Count < 2) return;

        _karaokeSec += dt;
        double startSec = _karaokeLines[1].Time.TotalSeconds;
        if (_karaokeSec >= _karaokeTotalSec)
        {
            _karaokeSec = startSec;
            foreach (var c in _karaokeControls) c.StopSinging(ColLyricDim, TimeSpan.FromMilliseconds(220));
            _activeKaraokeLine = 1;
            StageLyricsScrollY.BeginAnimation(TranslateTransform.YProperty, null);
            StageLyricsScrollY.Y = 30.0 - 29.0;
        }

        double ratio = Math.Clamp((_karaokeSec - startSec) / Math.Max(0.1, _karaokeTotalSec - startSec), 0, 1);
        StageMusicBarScale.ScaleX = 0.08 + 0.92 * ratio;

        var pos = TimeSpan.FromSeconds(_karaokeSec);
        int current = 1;
        for (int i = 1; i < _karaokeLines.Count; i++)
        {
            if (pos >= _karaokeLines[i].Time) current = i;
        }

        if (current != _activeKaraokeLine)
        {
            if (_activeKaraokeLine >= 0 && _activeKaraokeLine < _karaokeControls.Count)
                _karaokeControls[_activeKaraokeLine].StopSinging(ColLyricDim, TimeSpan.FromMilliseconds(360));

            _activeKaraokeLine = current;
            double lineStep = 29.0;
            double targetY = 30.0 - current * lineStep;
            StageLyricsScrollY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetY, TimeSpan.FromMilliseconds(540))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }

        if (_activeKaraokeLine >= 0 && _activeKaraokeLine < _karaokeControls.Count)
            _karaokeControls[_activeKaraokeLine].Sing(pos);
    }

    // ─── Escena 1: Estante drag-in/drag-out + Avisos de audio + Cronómetro ───

    private void ResetUtilitiesDemo()
    {
        _shelfPhase = 0;
        _shelfStage = -1;
        _noticePhase = 3.2; // dispara el primer aviso inmediatamente
        _noticeIndex = -1;
        _stopwatchSec = 0;
        StageStopwatchValue.Text = "00:00.0";
        StageTimerValue.Text = $"{_demoTimerSeconds / 60:00}:{_demoTimerSeconds % 60:00}";
        ShelfDragCard.BeginAnimation(OpacityProperty, null);
        ShelfDragCard.Opacity = 0;
    }

    private void TickUtilitiesDemo(double dt)
    {
        // Cronómetro en vivo (décimas de segundo tabulares)
        _stopwatchSec += dt;
        if (_stopwatchSec >= 600) _stopwatchSec = 0;
        int mins = (int)(_stopwatchSec / 60);
        double secs = _stopwatchSec % 60;
        StageStopwatchValue.Text = $"{mins:00}:{secs:00.0}";

        // Avisos de sistema (auriculares conectados / cambio de salida) cada 3.2s
        _noticePhase += dt;
        if (_noticePhase >= 3.2)
        {
            _noticePhase = 0;
            _noticeIndex = (_noticeIndex + 1) % 3;
            ShowSimulatedAudioNotice(_noticeIndex);
        }

        // Coreografía del estante: entra archivo -> reposa -> sale hacia otra ventana (ciclo de 5.0s)
        _shelfPhase = (_shelfPhase + dt) % 5.0;
        int phase = _shelfPhase < 1.1 ? 0 : (_shelfPhase < 2.5 ? 1 : (_shelfPhase < 3.8 ? 2 : 3));
        if (phase != _shelfStage)
        {
            _shelfStage = phase;
            RunShelfPhase(phase);
        }
    }

    private void StopUtilitiesMotion()
    {
        ShelfDragT.BeginAnimation(TranslateTransform.XProperty, null);
        ShelfDragT.BeginAnimation(TranslateTransform.YProperty, null);
        ShelfDragScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ShelfDragScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        ShelfDragCard.BeginAnimation(OpacityProperty, null);
        ShelfDragCard.Opacity = 0;

        StageNoticeScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        StageNoticeScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        StageNoticeY.BeginAnimation(TranslateTransform.YProperty, null);
        StageNoticePill.BeginAnimation(OpacityProperty, null);
    }

    private void ShowSimulatedAudioNotice(int idx)
    {
        (string iconKey, SolidColorBrush fg, SolidColorBrush bg, string title, string value) = idx switch
        {
            0 => ("HeadphonesGeo", BrushGreen, BrushGreenBg, "AirPods Pro", _english ? "Connected" : "Conectado"),
            1 => ("SpeakerOutGeo", BrushBlue, BrushBlueBg, _english ? "Audio output" : "Salida de audio", _english ? "Speakers" : "Altavoces"),
            _ => ("HeadphonesGeo", BrushAmber, BrushAmberBg, "WH-1000XM5", _english ? "Active output" : "Salida activa")
        };

        StageNoticeIcon.Data = (Geometry)FindResource(iconKey);
        StageNoticeIcon.Stroke = fg;
        StageNoticeIconBg.Background = bg;
        StageNoticeTitle.Text = title;
        StageNoticeValue.Text = value;
        StageNoticeValue.Foreground = fg;

        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 };
        var dur = TimeSpan.FromMilliseconds(360);
        StageNoticeScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.90, 1.0, dur) { EasingFunction = spring });
        StageNoticeScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.90, 1.0, dur) { EasingFunction = spring });
        StageNoticeY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-6, 0, dur) { EasingFunction = spring });
        StageNoticePill.BeginAnimation(OpacityProperty, new DoubleAnimation(0.45, 1.0, TimeSpan.FromMilliseconds(220)));
    }

    private void RunShelfPhase(int phase)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var outEase = new CubicEase { EasingMode = EasingMode.EaseOut };

        if (phase == 0)
        {
            // Entra al Estante Rápido desde arriba-izquierda
            StageShelfState.Text = _english ? "Dropping…" : "Guardando…";
            ShelfTargetBox.BorderBrush = BrushBorderIdle;
            StageShelfBox.BorderBrush = BrushShelfHot;

            ShelfDragT.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-96, 0, TimeSpan.FromMilliseconds(760)) { EasingFunction = outEase });
            ShelfDragT.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-34, 0, TimeSpan.FromMilliseconds(760)) { EasingFunction = outEase });
            ShelfDragScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.08, 1.0, TimeSpan.FromMilliseconds(760)) { EasingFunction = outEase });
            ShelfDragScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.08, 1.0, TimeSpan.FromMilliseconds(760)) { EasingFunction = outEase });
            ShelfDragCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
        }
        else if (phase == 1)
        {
            // Guardado en el estante listo para usarse luego
            StageShelfState.Text = _english ? "2 files saved" : "2 guardados";
            StageShelfBox.BorderBrush = BrushShelfRest;
        }
        else if (phase == 2)
        {
            // Sale del estante arrastrado hacia "Otra ventana"
            StageShelfState.Text = _english ? "Dragging out…" : "Sacando…";
            ShelfTargetBox.BorderBrush = BrushTargetHot;

            ShelfDragT.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, 146, TimeSpan.FromMilliseconds(880)) { EasingFunction = ease });
            ShelfDragT.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -8, TimeSpan.FromMilliseconds(880)) { EasingFunction = ease });
            ShelfDragScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 1.05, TimeSpan.FromMilliseconds(420)) { EasingFunction = outEase });
            ShelfDragScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 1.05, TimeSpan.FromMilliseconds(420)) { EasingFunction = outEase });
        }
        else
        {
            // Soltado en la otra app: se desvanece limpiamente antes del próximo ciclo
            StageShelfState.Text = _english ? "Delivered" : "Entregado";
            ShelfDragScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.05, 0.86, TimeSpan.FromMilliseconds(320)) { EasingFunction = outEase });
            ShelfDragScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.05, 0.86, TimeSpan.FromMilliseconds(320)) { EasingFunction = outEase });
            ShelfDragCard.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(320)));
            ShelfTargetBox.BorderBrush = BrushBorderIdle;
        }
    }

    // ─── Escena 2: Contadores cinéticos VSync (60/120 Hz) + barras nativas WPF ───

    private void StartPrivateCounters()
    {
        StopPrivateCounters();

        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        var begin = TimeSpan.FromMilliseconds(90);
        var dur = TimeSpan.FromMilliseconds(1250);

        // Barras animadas por el motor de composición nativo de WPF (fluidez total a tasa del monitor)
        TelemetryBarScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 0.0, dur) { BeginTime = begin, EasingFunction = ease });
        NativeBarScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.0, 1.0, dur) { BeginTime = begin, EasingFunction = ease });

        // Transición continua de color en el contador de telemetría (rojo -> verde esmeralda)
        var counterBrush = new SolidColorBrush(Color.FromRgb(255, 69, 58));
        Spec1Val.Foreground = counterBrush;
        counterBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Color.FromRgb(48, 209, 88), TimeSpan.FromMilliseconds(950))
        {
            BeginTime = TimeSpan.FromMilliseconds(260),
            EasingFunction = ease
        });

        _lastTelemetryVal = 100;
        _lastNativeVal = 0;
        Spec1Val.Text = "100 %";
        Spec3Val.Text = "0 %";

        _privateCounterStartTick = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnPrivateCounterFrame;
        _privateCounterHooked = true;
    }

    private void StopPrivateCounters()
    {
        if (_privateCounterHooked)
        {
            CompositionTarget.Rendering -= OnPrivateCounterFrame;
            _privateCounterHooked = false;
        }
        TelemetryBarScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        NativeBarScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
    }

    private void OnPrivateCounterFrame(object? sender, EventArgs e)
    {
        double elapsedSec = (double)(Stopwatch.GetTimestamp() - _privateCounterStartTick) / Stopwatch.Frequency - 0.09;
        if (elapsedSec < 0) return;

        const double durationSec = 1.25;
        double raw = Math.Clamp(elapsedSec / durationSec, 0, 1);
        double eased = 1.0 - Math.Pow(1.0 - raw, 4); // QuarticEaseOut a juego exacto con las barras

        int telemetry = (int)Math.Round(100 * (1.0 - eased));
        int nativePct = (int)Math.Round(100 * eased);

        if (telemetry != _lastTelemetryVal)
        {
            _lastTelemetryVal = telemetry;
            Spec1Val.Text = $"{telemetry} %";
        }
        if (nativePct != _lastNativeVal)
        {
            _lastNativeVal = nativePct;
            Spec3Val.Text = $"{nativePct} %";
        }

        if (raw >= 1.0)
        {
            CompositionTarget.Rendering -= OnPrivateCounterFrame;
            _privateCounterHooked = false;
        }
    }

    // ─── Paso 2: Split Showcase interactivo ───

    private void ShowcaseTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        int target = sender == TabMusic ? 0 : (sender == TabUtils ? 1 : 2);
        SwitchShowcaseStage(target, animate: true);
    }

    private void AnimateShowcaseEntrance()
    {
        RadioButton[] tabs = [TabMusic, TabUtils, TabPrivate];
        TranslateTransform[] ys = [Tab0Y, Tab1Y, Tab2Y];
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        for (int i = 0; i < tabs.Length; i++)
        {
            var delay = TimeSpan.FromMilliseconds(75 + i * 65);
            tabs[i].BeginAnimation(OpacityProperty, null);
            tabs[i].Opacity = 0;
            ys[i].BeginAnimation(TranslateTransform.YProperty, null);
            ys[i].Y = 14;

            tabs[i].BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280)) { BeginTime = delay, EasingFunction = ease });
            ys[i].BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(320)) { BeginTime = delay, EasingFunction = ease });
        }

        SwitchShowcaseStage(_showcaseIndex, animate: false);
        _lastStageTick = Environment.TickCount64;
        _stageMotionTimer.Start();
    }

    private void SwitchShowcaseStage(int index, bool animate)
    {
        _showcaseIndex = index;
        Grid[] stages = [StageMusic, StageUtils, StagePrivate];
        TranslateTransform[] ys = [StageMusicY, StageUtilsY, StagePrivateY];
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        for (int i = 0; i < stages.Length; i++)
        {
            if (i == index)
            {
                stages[i].Visibility = Visibility.Visible;
                if (animate)
                {
                    stages[i].Opacity = 0;
                    ys[i].Y = 12;
                    stages[i].BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease });
                    ys[i].BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease });
                }
                else
                {
                    stages[i].BeginAnimation(OpacityProperty, null);
                    stages[i].Opacity = 1;
                    ys[i].BeginAnimation(TranslateTransform.YProperty, null);
                    ys[i].Y = 0;
                }
            }
            else
            {
                stages[i].BeginAnimation(OpacityProperty, null);
                stages[i].Visibility = Visibility.Collapsed;
                stages[i].Opacity = 0;
            }
        }

        if (index == 0)
        {
            StopUtilitiesMotion();
            StopPrivateCounters();
            if (_karaokeControls.Count == 0) RebuildKaraokeLyrics();
            StartShowcaseMusicWaves();
            StageGlowColor.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(Color.FromArgb(40, 234, 88, 12), TimeSpan.FromMilliseconds(320)));
            SetAmbientMood(Color.FromArgb(36, 10, 132, 255), Color.FromArgb(12, 84, 168, 255), 0.86, 1.0, animate);
        }
        else if (index == 1)
        {
            StopShowcaseMusicWaves();
            StopPrivateCounters();
            ResetUtilitiesDemo();
            StageGlowColor.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(Color.FromArgb(36, 10, 132, 255), TimeSpan.FromMilliseconds(320)));
            SetAmbientMood(Color.FromArgb(26, 250, 250, 252), Color.FromArgb(12, 84, 168, 255), 0.80, 0.96, animate);
        }
        else
        {
            StopShowcaseMusicWaves();
            StopUtilitiesMotion();
            _stageMotionTimer.Stop();
            StartPrivateCounters();
            StageGlowColor.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(Color.FromArgb(44, 10, 132, 255), TimeSpan.FromMilliseconds(320)));
            SetAmbientMood(Color.FromArgb(40, 10, 132, 255), Color.FromArgb(14, 84, 168, 255), 0.9, 1.04, animate);
        }

        if (_step == 2 && index != 2)
        {
            _lastStageTick = Environment.TickCount64;
            if (!_stageMotionTimer.IsEnabled) _stageMotionTimer.Start();
        }
    }

    private void StartShowcaseMusicWaves()
    {
        AnimateWaveBar(S1W1, 6, 15, 520, 0);
        AnimateWaveBar(S1W2, 10, 21, 430, 100);
        AnimateWaveBar(S1W3, 12, 24, 380, 190);
        AnimateWaveBar(S1W4, 8, 17, 480, 70);
    }

    private void StopShowcaseMusicWaves() => StopWaveBars(S1W1, S1W2, S1W3, S1W4);

    // ─── Paso 3: Motor visual de progreso ───

    private void StartProgressMotion()
    {
        var pulse = new DoubleAnimation(1.0, 1.07, TimeSpan.FromMilliseconds(720))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        ProgressIconScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        ProgressIconScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);

        AnimateWaveBar(PW1, 5, 13, 500, 0);
        AnimateWaveBar(PW2, 8, 19, 410, 120);
        AnimateWaveBar(PW3, 6, 15, 470, 60);

        ShimmerX.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-110, 520, TimeSpan.FromMilliseconds(1250))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });

        _progressLastTick = Stopwatch.GetTimestamp();
        if (!_progressCounterHooked)
        {
            CompositionTarget.Rendering += OnProgressCounterFrame;
            _progressCounterHooked = true;
        }
    }

    private void StopProgressMotion()
    {
        if (_progressCounterHooked)
        {
            CompositionTarget.Rendering -= OnProgressCounterFrame;
            _progressCounterHooked = false;
        }

        ProgressIconScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ProgressIconScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        ProgressIconScale.ScaleX = 1;
        ProgressIconScale.ScaleY = 1;

        StopWaveBars(PW1, PW2, PW3);

        ShimmerX.BeginAnimation(TranslateTransform.XProperty, null);
        ShimmerX.X = -110;

        for (int i = 1; i <= 4; i++) StopMilestonePulse(i);
    }

    private void OnProgressCounterFrame(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = Math.Clamp((double)(now - _progressLastTick) / Stopwatch.Frequency, 0.001, 0.1);
        _progressLastTick = now;

        double diff = _progressTarget - _progressDisplayed;
        if (Math.Abs(diff) < 0.002)
            _progressDisplayed = _progressTarget;
        else
            _progressDisplayed += diff * Math.Min(1.0, dt * 11.0);

        int pct = (int)Math.Round(_progressDisplayed * 100);
        if (pct != _progressLastInt)
        {
            _progressLastInt = pct;
            if (_uninstall) UProgressPercentText.Text = $"{pct} %";
            else ProgressPercentText.Text = $"{pct} %";
        }
    }

    private void StopMilestonePulse(int index)
    {
        (Ellipse pulse, ScaleTransform pulseScale) = index switch
        {
            1 => (M1Pulse, M1PulseScale),
            2 => (M2Pulse, M2PulseScale),
            3 => (M3Pulse, M3PulseScale),
            _ => (M4Pulse, M4PulseScale)
        };
        pulse.BeginAnimation(OpacityProperty, null);
        pulse.Opacity = 0;
        pulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        pulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        pulseScale.ScaleX = 0.6;
        pulseScale.ScaleY = 0.6;
    }

    // ─── Paso 4: Celebración + Chispas + Barrido vítreo ───

    private void PlayDoneCelebration()
    {
        SetAmbientMood(Color.FromArgb(48, 10, 132, 255), Color.FromArgb(18, 48, 209, 88), 1.0, 1.12, animate: true);

        DonePill.BeginAnimation(WidthProperty, null);
        DonePill.Width = 108;
        DonePillTextGroup.BeginAnimation(OpacityProperty, null);
        DonePillTextGroup.Opacity = 0;
        DoneWaves.BeginAnimation(OpacityProperty, null);
        DoneWaves.Opacity = 0;
        DoneHeadlineGroup.BeginAnimation(OpacityProperty, null);
        DoneHeadlineGroup.Opacity = 0;
        DoneHeadlineY.BeginAnimation(TranslateTransform.YProperty, null);
        DoneHeadlineY.Y = 12;
        DoneTilesGrid.BeginAnimation(OpacityProperty, null);
        DoneTilesGrid.Opacity = 0;
        DoneTilesY.BeginAnimation(TranslateTransform.YProperty, null);
        DoneTilesY.Y = 18;

        var expandEase = new CubicEase { EasingMode = EasingMode.EaseOut };
        DonePill.BeginAnimation(WidthProperty, new DoubleAnimation(108, 326, TimeSpan.FromMilliseconds(520))
        {
            BeginTime = TimeSpan.FromMilliseconds(90),
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 }
        });

        DonePillTextGroup.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300))
        {
            BeginTime = TimeSpan.FromMilliseconds(260),
            EasingFunction = expandEase
        });
        DoneWaves.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300))
        {
            BeginTime = TimeSpan.FromMilliseconds(320),
            EasingFunction = expandEase
        });

        // Titular editorial coherente con Pasos 1-3
        DoneHeadlineGroup.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(340))
        {
            BeginTime = TimeSpan.FromMilliseconds(280),
            EasingFunction = expandEase
        });
        DoneHeadlineY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(360))
        {
            BeginTime = TimeSpan.FromMilliseconds(280),
            EasingFunction = expandEase
        });

        // Barrido vítreo diagonal al abrirse DonePill
        DoneSheenX.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-140, 440, TimeSpan.FromMilliseconds(660))
        {
            BeginTime = TimeSpan.FromMilliseconds(420),
            EasingFunction = expandEase
        });
        var sheenOp = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(420), Duration = TimeSpan.FromMilliseconds(660) };
        sheenOp.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0)));
        sheenOp.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.25)));
        sheenOp.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
        DoneSheen.BeginAnimation(OpacityProperty, sheenOp);

        DoneTilesGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(360))
        {
            BeginTime = TimeSpan.FromMilliseconds(380),
            EasingFunction = expandEase
        });
        DoneTilesY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(380))
        {
            BeginTime = TimeSpan.FromMilliseconds(380),
            EasingFunction = expandEase
        });

        FireRipple(Ripple1, Ripple1Scale, delayMs: 200, durationMs: 1120, peakOpacity: 0.72, endScale: 1.42);
        FireRipple(Ripple2, Ripple2Scale, delayMs: 390, durationMs: 1280, peakOpacity: 0.45, endScale: 1.62);
        FireSparks();

        AnimateWaveBar(DW1, 6, 14, 480, 0);
        AnimateWaveBar(DW2, 9, 20, 410, 110);
        AnimateWaveBar(DW3, 11, 22, 370, 210);
        AnimateWaveBar(DW4, 7, 16, 510, 70);
    }

    private void StopDoneMotion() => StopWaveBars(DW1, DW2, DW3, DW4);

    private void FireSparks()
    {
        (Ellipse sp, TranslateTransform tr, double dx, double dy, int delay)[] sparks =
        [
            (Sp1, Sp1T, -26, -34, 240),
            (Sp2, Sp2T, -14, -40, 290),
            (Sp3, Sp3T,   6, -42, 260),
            (Sp4, Sp4T,  18, -38, 320),
            (Sp5, Sp5T,  28, -30, 280),
            (Sp6, Sp6T,  32, -24, 360),
            (Sp7, Sp7T, -22,  26, 310),
            (Sp8, Sp8T,  24,  28, 340)
        ];

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        foreach (var (sp, tr, dx, dy, delay) in sparks)
        {
            var begin = TimeSpan.FromMilliseconds(delay);
            var dur = TimeSpan.FromMilliseconds(920);
            tr.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, dx, dur) { BeginTime = begin, EasingFunction = ease });
            tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dy, dur) { BeginTime = begin, EasingFunction = ease });

            var op = new DoubleAnimationUsingKeyFrames { BeginTime = begin, Duration = dur };
            op.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0)));
            op.KeyFrames.Add(new LinearDoubleKeyFrame(0.92, KeyTime.FromPercent(0.22)));
            op.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromPercent(1.0), new KeySpline(0.2, 0.8, 0.3, 1.0)));
            sp.BeginAnimation(OpacityProperty, op);
        }
    }

    private static void FireRipple(Border ring, ScaleTransform scale, int delayMs, int durationMs, double peakOpacity, double endScale)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var begin = TimeSpan.FromMilliseconds(delayMs);
        var dur = TimeSpan.FromMilliseconds(durationMs);

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.90, endScale, dur) { BeginTime = begin, EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.90, endScale, dur) { BeginTime = begin, EasingFunction = ease });

        var op = new DoubleAnimationUsingKeyFrames { BeginTime = begin, Duration = dur };
        op.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromPercent(0)));
        op.KeyFrames.Add(new LinearDoubleKeyFrame(peakOpacity, KeyTime.FromPercent(0.18)));
        op.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromPercent(1.0), new KeySpline(0.2, 0.8, 0.3, 1.0)));
        ring.BeginAnimation(OpacityProperty, op);
    }

    private static ScaleTransform EnsureWaveScale(Border bar)
    {
        if (bar.RenderTransform is ScaleTransform existing) return existing;
        bar.RenderTransformOrigin = new Point(0.5, 0.5);
        var st = new ScaleTransform(1, 1);
        bar.RenderTransform = st;
        return st;
    }

    private static void AnimateWaveBar(Border bar, double minH, double maxH, int ms, int delayMs)
    {
        bar.Height = maxH;
        var st = EnsureWaveScale(bar);
        double minScale = Math.Clamp(minH / maxH, 0.15, 1.0);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(minScale, 1.0, TimeSpan.FromMilliseconds(ms))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });
    }

    private static void StopWaveBars(params Border[] bars)
    {
        foreach (Border b in bars)
        {
            if (b.RenderTransform is ScaleTransform st)
                st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        }
    }

    // ─── Eventos de ventana, arrastre seguro y atajos de teclado ───

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_busy)
        {
            e.Cancel = true;
            return;
        }
        _liveDemoTimer.Stop();
        _stageMotionTimer.Stop();
        StopWelcomeMotion();
        StopShowcaseMusicWaves();
        StopUtilitiesMotion();
        StopPrivateCounters();
        StopProgressMotion();
        StopUninstallProgressMotion();
        StopDoneMotion();

        if (_installedInSession && !_finalized && !_preview)
            ApplyPostInstallChoices(launchIfChecked: false);
    }

    private void Chrome_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed) return;
        if (IsInsideControl<ButtonBase>(e.OriginalSource as DependencyObject)) return;
        if (IsInsideControl<TextBoxBase>(e.OriginalSource as DependencyObject)) return;
        if (ReferenceEquals(e.OriginalSource, HeroPill) || IsInsideElement(e.OriginalSource as DependencyObject, HeroPill)) return;
        try { DragMove(); } catch { }
    }

    private static bool IsInsideControl<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source != null)
        {
            if (source is T) return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private static bool IsInsideElement(DependencyObject? source, DependencyObject target)
    {
        while (source != null)
        {
            if (ReferenceEquals(source, target)) return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_busy || _transitioning) return;

        bool typing = Keyboard.FocusedElement is TextBoxBase;

        if (e.Key == Key.Escape)
        {
            if (typing)
            {
                Keyboard.ClearFocus();
                e.Handled = true;
                return;
            }
            Close();
            e.Handled = true;
        }
        else if (typing)
        {
            return;
        }
        else if (e.Key == Key.Enter && FooterRightBtn.Visibility == Visibility.Visible && FooterRightBtn.IsEnabled)
        {
            FooterRight_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Back && (_step == 2 || !_uninstall && _step == 3))
        {
            FooterLeft_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (_uninstall && _step == 1 && (e.Key == Key.Down || e.Key == Key.Up))
        {
            if (KeepDataRadio.IsChecked == true) FullWipeRadio.IsChecked = true;
            else KeepDataRadio.IsChecked = true;
            e.Handled = true;
        }
        else if (!_uninstall && _step == 2 && (e.Key == Key.Down || e.Key == Key.Up))
        {
            int next = (_showcaseIndex + (e.Key == Key.Down ? 1 : 2)) % 3;
            RadioButton[] tabs = [TabMusic, TabUtils, TabPrivate];
            tabs[next].IsChecked = true;
            e.Handled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy) Close();
    }

    // ─── Idioma global (ES / EN) ───

    private void LangEs_Click(object sender, RoutedEventArgs e) => SetLanguage(english: false);
    private void LangEn_Click(object sender, RoutedEventArgs e) => SetLanguage(english: true);

    private void SetLanguage(bool english)
    {
        if (_english == english) return;
        _english = english;

        LangEsBtn.Foreground = new SolidColorBrush(english ? ColSubtle : ColActive);
        LangEnBtn.Foreground = new SolidColorBrush(english ? ColActive : ColSubtle);

        LangThumbX.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(english ? 34 : 0, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });

        ApplyLanguage();
        if (_uninstall)
        {
            UpdateUninstallDataUi();
            UpdateUninstallFeedbackState();
            UpdateUninstallFooter();
        }
        else
        {
            UpdateFooterButtons();
        }
    }

    private void ApplyLanguage()
    {
        bool update = !_preview && Installer.IsAlreadyInstalled();
        string ver = Installer.Version;

        if (_english)
        {
            Title = _uninstall ? "Uninstall Isla · ARKAN" : "Isla Installer · ARKAN";
            CloseButton.ToolTip = "Close";
            HeroTrackSub.Text = _heroPlaying ? "Lumen & Echo" : "Paused";
            HeroHintText.Text = "Hover or click Isla";
            WelcomeTitleText.Text = update ? "Update Isla" : "Welcome to Isla";
            WelcomeSubText.Text = "Your floating control hub at the top edge of Windows: music, live lyrics, and quick utilities one gesture away.";
            Pillar1Title.Text = "Music & lyrics";
            Pillar1Sub.Text = "Controls & live karaoke";
            Pillar2Title.Text = "Quick shelf";
            Pillar2Sub.Text = "Drop & hold temp files";
            Pillar3Title.Text = "Audio & clock";
            Pillar3Sub.Text = "Outputs & quick timer";
            FooterHintText.Text = $"·  Version {ver} · Open source (GPLv3)";

            ReadyHeadingText.Text = "Everything you need, zero clutter";
            ReadySubText.Text = "Explore each mode before installing. No ads, no friction.";
            Feat1Title.Text = "Music & live lyrics";
            Feat1Sub.Text = "Spotify, Apple Music, YouTube, and synced lyrics.";
            Feat2Title.Text = "Shelf & utilities";
            Feat2Sub.Text = "Temporary files, audio outputs, and quick timers.";
            Feat3Title.Text = "Light & private";
            Feat3Sub.Text = "Native on Windows, zero telemetry, and auditable code.";
            StageMusicSource.Text = "Playing from Spotify";
            StageMusicArtist.Text = "Lumen & Echo";
            StageShelfHeader.Text = "QUICK SHELF";
            ShelfTargetTitle.Text = "Another app";
            ShelfTargetSub.Text = "Drop here";
            StageTimerLabel.Text = "TIMER";
            StageStopwatchLabel.Text = "STOPWATCH";
            StageIslaTitle.Text = "Isla for Windows";
            StageIslaSub.Text = "Native performance · Real privacy";
            Spec1Lbl.Text = "Telemetry & tracking";
            Spec3Lbl.Text = "Native on Windows";
            Spec4Val.Text = "Open source (GPLv3)";
            Spec4Lbl.Text = "Auditable, free, and ad-free.";
            PrivacyHeadingText.Text = "You choose what connects";
            PrivacySubText.Text = "Isla has no telemetry or accounts. These features contact outside services to work: turn off any you don't want. You can change them later in Settings.";
            NetLyricsTitle.Text = "Online lyrics";
            NetLyricsSub.Text = "When you open lyrics, sends the title, artist, album and duration to lrclib.net. Also identifies YouTube songs.";
            NetIconsTitle.Text = "Last site icon";
            NetIconsSub.Text = "Asks Google or the site itself for the icon of the website you last played music on.";
            NetUpdatesTitle.Text = "New version alerts";
            NetUpdatesSub.Text = "Checks GitHub at most once a day. Nothing is downloaded unless you choose to update.";
            PrivacyNoteText.Text = "Feedback is only sent if you write it.  ";
            PrivacyLinkText.Text = "Read the privacy policy ↗";
            ReadyMetaPrefix.Text = "Isla will be installed in ";
            ReadyMetaPath.Text = @"C:\Program Files\Isla";

            ProgressHeadingText.Text = update ? "Updating Isla" : "Installing Isla";
            if (!_busy) ProgressStepText.Text = @"C:\Program Files\Isla";
            FooterBusyText.Text = "Do not close this window";
            M1Text.Text = "Preparing installation";
            M2Text.Text = "Copying files to Program Files";
            M3Text.Text = "Creating shortcuts";
            M4Text.Text = "Registering in Windows";

            DoneBadgeLabel.Text = update ? "Update complete" : "Installation complete";
            DoneBadgeVer.Text = $"Isla v{ver} · Ready";
            DoneTitleText.Text = update ? $"Isla updated to v{ver}" : "Isla is live on your PC";
            DoneSubText.Text = "Always ready at the top edge of your screen.";
            ApplyDoneTexts();
            LaunchAfterTitle.Text = "Launch when done";
            LaunchAfterSub.Text = "Opens Isla as soon as you finish";
            AutoStartTitle.Text = "Start with Windows";
            AutoStartSub.Text = "Runs automatically on startup";
            DesktopTitle.Text = "Desktop shortcut";
            DesktopSub.Text = "Adds an icon to your desktop";

            UninstallPillVer.Text = $"Isla v{ver}";
            UninstallTitleText.Text = "Uninstall Isla";
            UninstallSubText.Text = "Choose what to keep before removing the application from your PC.";
            UninstallSummaryHeader.Text = "CLEANUP SUMMARY";
            UItem1Title.Text = "Main application";
            UItem1Badge.Text = "Remove";
            UItem2Title.Text = "Shortcuts & startup";
            UItem2Sub.Text = "Start Menu, Desktop, and startup entry";
            UItem2Badge.Text = "Remove";
            UItem3Title.Text = "Windows Registry";
            UItem3Sub.Text = "Installed Apps system entry";
            UItem3Badge.Text = "Remove";
            UItem4Title.Text = "Settings & saved lyrics";
            UItem4Sub.Text = "Local preferences and lyrics";
            KeepDataTitle.Text = "Keep my data";
            KeepDataSub.Text = "Preserves your settings and saved lyrics in case you reinstall Isla.";
            FullWipeTitle.Text = "Complete removal";
            FullWipeSub.Text = "Also deletes preferences, cache, and saved lyrics.";
            UninstallFeedbackTitle.Text = "Why are you uninstalling Isla?";
            UninstallFeedbackSub.Text = "Your feedback helps us improve future versions. Select at least one reason.";
            ReasonNotUsingText.Text = "I don't use it enough";
            ReasonBugsText.Text = "Bugs, errors, or crashes";
            ReasonPerformanceText.Text = "High RAM or CPU usage";
            ReasonMusicText.Text = "Doesn't detect my music or lyrics";
            ReasonScreenText.Text = "Gets in the way on screen";
            ReasonFeaturesText.Text = "Missing features I need";
            ReasonTestingText.Text = "Just trying it out";
            ReasonOtherText.Text = "Other reason";
            UninstallOtherPlaceholder.Text = "Tell us briefly what happened or what we could improve…";
            UProgressHeadingText.Text = "Uninstalling Isla";
            UM1Text.Text = "Stopping running processes";
            UM2Text.Text = "Removing shortcuts & registry";
            UM3Text.Text = "Removing application files";
            UM4Text.Text = "Finalizing cleanup";
            UDoneBadgeLabel.Text = "Isla has been uninstalled";
            UDoneBadgeSub.Text = "See you soon";
            UninstallDoneTitle.Text = "Thanks for your feedback";
            UReceipt1Title.Text = "Feedback received";
            UReceipt1Sub.Text = "It will help shape upcoming versions";
            ApplyDoneTexts();
            if (_uninstall && _uninstallDone)
                FooterHintText.Text = "·  We hope to see you back soon";
        }
        else
        {
            Title = _uninstall ? "Desinstalar Isla · ARKAN" : "Instalador de Isla · ARKAN";
            CloseButton.ToolTip = "Cerrar";
            HeroTrackSub.Text = _heroPlaying ? "Lumen & Echo" : "En pausa";
            HeroHintText.Text = "Pasa el cursor o haz clic en Isla";
            WelcomeTitleText.Text = update ? "Actualizar Isla" : "Bienvenido a Isla";
            WelcomeSubText.Text = "Tu centro de control flotante en el borde superior de Windows: música, letras y utilidades al alcance de un gesto.";
            Pillar1Title.Text = "Música y letras";
            Pillar1Sub.Text = "Control y karaoke vivo";
            Pillar2Title.Text = "Estante rápido";
            Pillar2Sub.Text = "Archivos a un arrastre";
            Pillar3Title.Text = "Audio y reloj";
            Pillar3Sub.Text = "Salidas y temporizador";
            FooterHintText.Text = $"·  Versión {ver} · Código abierto (GPLv3)";

            ReadyHeadingText.Text = "Todo lo que necesitas, sin ruido";
            ReadySubText.Text = "Explora cada modo antes de instalar. Sin anuncios, sin fricción.";
            Feat1Title.Text = "Música y letras";
            Feat1Sub.Text = "Spotify, Apple Music, YouTube y letras en vivo.";
            Feat2Title.Text = "Estante y utilidades";
            Feat2Sub.Text = "Archivos temporales, salidas de audio y reloj.";
            Feat3Title.Text = "Ligero y privado";
            Feat3Sub.Text = "Nativo en Windows, sin telemetría y código auditable.";
            StageMusicSource.Text = "Reproduciendo desde Spotify";
            StageMusicArtist.Text = "Lumen & Echo";
            StageShelfHeader.Text = "ESTANTE RÁPIDO";
            ShelfTargetTitle.Text = "Otra ventana";
            ShelfTargetSub.Text = "Soltar aquí";
            StageTimerLabel.Text = "TEMPORIZADOR";
            StageStopwatchLabel.Text = "CRONÓMETRO";
            StageIslaTitle.Text = "Isla para Windows";
            StageIslaSub.Text = "Rendimiento nativo · Privacidad real";
            Spec1Lbl.Text = "Telemetría ni rastreo";
            Spec3Lbl.Text = "Nativo en Windows";
            Spec4Val.Text = "Código abierto (GPLv3)";
            Spec4Lbl.Text = "Auditable, gratuito y sin anuncios.";
            PrivacyHeadingText.Text = "Tú decides qué se conecta";
            PrivacySubText.Text = "Isla no tiene telemetría ni cuentas. Estas funciones consultan servicios externos: apaga las que no quieras. Puedes cambiarlas después en Ajustes.";
            NetLyricsTitle.Text = "Letras en línea";
            NetLyricsSub.Text = "Al abrir la letra, envía título, artista, álbum y duración a lrclib.net. También reconoce las canciones de YouTube.";
            NetIconsTitle.Text = "Icono del último sitio";
            NetIconsSub.Text = "Pide a Google o al propio sitio el icono de la web donde escuchaste música.";
            NetUpdatesTitle.Text = "Avisos de versión";
            NetUpdatesSub.Text = "Consulta GitHub como máximo una vez al día. No descarga nada si no eliges actualizar.";
            PrivacyNoteText.Text = "Los comentarios solo se envían si tú los escribes.  ";
            PrivacyLinkText.Text = "Leer la política de privacidad ↗";
            ReadyMetaPrefix.Text = "Isla se instalará en ";
            ReadyMetaPath.Text = @"C:\Program Files\Isla";

            ProgressHeadingText.Text = update ? "Actualizando Isla" : "Instalando Isla";
            if (!_busy) ProgressStepText.Text = @"C:\Program Files\Isla";
            FooterBusyText.Text = "No cierres esta ventana";
            M1Text.Text = "Preparando instalación";
            M2Text.Text = "Copiando archivos en Archivos de programa";
            M3Text.Text = "Creando accesos directos";
            M4Text.Text = "Registrando en Windows";

            DoneBadgeLabel.Text = update ? "Actualización completada" : "Instalación completada";
            DoneBadgeVer.Text = $"Isla v{ver} · Listo";
            DoneTitleText.Text = update ? $"Isla actualizada a v{ver}" : "Isla vive en tu escritorio";
            DoneSubText.Text = "Siempre lista en el borde superior de tu pantalla.";
            ApplyDoneTexts();
            LaunchAfterTitle.Text = "Abrir al finalizar";
            LaunchAfterSub.Text = "Lanza Isla al cerrar el instalador";
            AutoStartTitle.Text = "Iniciar con Windows";
            AutoStartSub.Text = "Se abre sola al encender tu PC";
            DesktopTitle.Text = "Acceso directo";
            DesktopSub.Text = "Añade un icono en el escritorio";

            UninstallPillVer.Text = $"Isla v{ver}";
            UninstallTitleText.Text = "Desinstalar Isla";
            UninstallSubText.Text = "Elige qué deseas conservar antes de eliminar la aplicación de tu equipo.";
            UninstallSummaryHeader.Text = "RESUMEN DE LIMPIEZA";
            UItem1Title.Text = "Aplicación principal";
            UItem1Badge.Text = "Eliminar";
            UItem2Title.Text = "Accesos directos e inicio";
            UItem2Sub.Text = "Menú Inicio, Escritorio e Inicio automático";
            UItem2Badge.Text = "Eliminar";
            UItem3Title.Text = "Registro de Windows";
            UItem3Sub.Text = "Entrada en Aplicaciones instaladas";
            UItem3Badge.Text = "Eliminar";
            UItem4Title.Text = "Ajustes y letras guardadas";
            UItem4Sub.Text = "Preferencias y letras locales";
            KeepDataTitle.Text = "Conservar mis datos";
            KeepDataSub.Text = "Mantiene tus ajustes y letras guardadas por si reinstalas Isla.";
            FullWipeTitle.Text = "Eliminación completa";
            FullWipeSub.Text = "Borra también tus preferencias, caché y letras guardadas.";
            UninstallFeedbackTitle.Text = "¿Por qué desinstalas Isla?";
            UninstallFeedbackSub.Text = "Tu opinión nos ayuda a mejorar próximas versiones. Selecciona al menos un motivo.";
            ReasonNotUsingText.Text = "No la uso lo suficiente";
            ReasonBugsText.Text = "Fallos, errores o cierres";
            ReasonPerformanceText.Text = "Consumo de RAM o CPU";
            ReasonMusicText.Text = "No detecta mi música o letras";
            ReasonScreenText.Text = "Me estorba en la pantalla";
            ReasonFeaturesText.Text = "Faltan funciones que necesito";
            ReasonTestingText.Text = "Solo la estaba probando";
            ReasonOtherText.Text = "Otro motivo";
            UninstallOtherPlaceholder.Text = "Cuéntanos brevemente qué ocurrió o qué mejorarías…";
            UProgressHeadingText.Text = "Desinstalando Isla";
            UM1Text.Text = "Cerrando procesos activos";
            UM2Text.Text = "Eliminando accesos directos y registro";
            UM3Text.Text = "Eliminando archivos de la aplicación";
            UM4Text.Text = "Finalizando limpieza";
            UDoneBadgeLabel.Text = "Isla se ha desinstalado";
            UDoneBadgeSub.Text = "Hasta pronto";
            UninstallDoneTitle.Text = "Gracias por tus comentarios";
            UReceipt1Title.Text = "Opinión registrada";
            UReceipt1Sub.Text = "Nos ayudará en próximas versiones";
            ApplyDoneTexts();
            if (_uninstall && _uninstallDone)
                FooterHintText.Text = "·  Esperamos verte pronto de vuelta";
        }

        UpdateHeroHint();
        if (_uninstall)
        {
            UpdateUninstallDataUi();
            UpdateUninstallFeedbackState();
        }
        RebuildKaraokeLyrics();
        if (_step == 2 && _showcaseIndex == 1 && _noticeIndex >= 0)
            ShowSimulatedAudioNotice(_noticeIndex);
    }

    private void LaunchAfter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _step != 5) return;
        UpdateFinishButtonLabel();
    }

    private void UpdateFinishButtonLabel()
    {
        bool launch = LaunchAfterCheck.IsChecked == true;
        FooterRightBtn.Content = launch
            ? (_english ? "Finish & launch Isla" : "Finalizar y abrir Isla")
            : (_english ? "Finish" : "Finalizar");
    }

    // ─── Navegación de pasos y chrome ───

    private void UpdateFooterButtons()
    {
        bool update = !_preview && Installer.IsAlreadyInstalled();
        FooterDangerGroup.Visibility = Visibility.Collapsed;
        FooterBusyText.Visibility = _step == 4 ? Visibility.Visible : Visibility.Collapsed;

        if (_step == 1)
        {
            FooterBrandPanel.Visibility = Visibility.Visible;
            FooterLeftBtn.Visibility = Visibility.Collapsed;
            FooterRightBtn.Visibility = Visibility.Visible;
            FooterRightBtn.IsEnabled = true;
            FooterRightBtn.Content = _english ? "Continue" : "Continuar";
        }
        else if (_step is 2 or 3)
        {
            FooterBrandPanel.Visibility = Visibility.Collapsed;
            FooterLeftBtn.Visibility = Visibility.Visible;
            FooterLeftBtn.Content = _english ? "Back" : "Atrás";
            FooterRightBtn.Visibility = Visibility.Visible;
            FooterRightBtn.IsEnabled = true;
            FooterRightBtn.Content = _step == 2
                ? (_english ? "Continue" : "Continuar")
                : update
                ? (_english ? "Update Isla" : "Actualizar Isla")
                : (_english ? "Install Isla" : "Instalar Isla");
        }
        else if (_step == 4)
        {
            FooterBrandPanel.Visibility = Visibility.Visible;
            FooterLeftBtn.Visibility = Visibility.Collapsed;
            FooterRightBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            FooterBrandPanel.Visibility = Visibility.Visible;
            FooterLeftBtn.Visibility = Visibility.Collapsed;
            FooterRightBtn.Visibility = Visibility.Visible;
            FooterRightBtn.IsEnabled = true;
            UpdateFinishButtonLabel();
        }
    }

    private void UpdateChromeForStep(int step, bool animate)
    {
        _step = step;
        Border[] dots = [StepDot1, StepDot2, StepDot3, StepDot4, StepDot5];
        for (int i = 0; i < dots.Length; i++)
        {
            int idx = i + 1;
            double targetW = idx == step ? 26 : 6;
            Color targetCol = idx == step ? ColActive : (idx < step ? ColPassed : ColIdle);

            if (animate)
            {
                dots[i].BeginAnimation(WidthProperty, new DoubleAnimation(targetW, TimeSpan.FromMilliseconds(240))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
                if (dots[i].Background is not SolidColorBrush b || b.IsFrozen)
                    dots[i].Background = new SolidColorBrush(dots[i].Background is SolidColorBrush sb ? sb.Color : ColIdle);
                dots[i].Background.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetCol, TimeSpan.FromMilliseconds(220)));
            }
            else
            {
                dots[i].Width = targetW;
                dots[i].Background = new SolidColorBrush(targetCol);
            }
        }
        UpdateFooterButtons();
    }

    private void FooterLeft_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _transitioning) return;

        if (_uninstall)
        {
            if (_step == 2)
            {
                UpdateUninstallChromeForStep(1, animate: true);
                SlideTransition(UninstallFeedbackView, UninstallFeedbackX, UninstallView, UninstallX, forward: false);
            }
            else
            {
                Close();
            }
            return;
        }

        if (_step == 2)
        {
            _stageMotionTimer.Stop();
            StopShowcaseMusicWaves();
            StopUtilitiesMotion();
            StopPrivateCounters();
            UpdateChromeForStep(1, animate: true);
            SetAmbientMood(Color.FromArgb(38, 10, 132, 255), Color.FromArgb(12, 84, 168, 255), 0.9, 1.0, animate: true);
            SlideTransition(ReadyView, ReadyX, WelcomeView, WelcomeX, forward: false);
            StartWelcomeMotion();
        }
        else if (_step == 3)
        {
            ErrorText.Visibility = Visibility.Collapsed;
            UpdateChromeForStep(2, animate: true);
            SlideTransition(PrivacyView, PrivacyX, ReadyView, ReadyX, forward: false);
            _liveDemoTimer.Start();
            AnimateShowcaseEntrance();
        }
    }

    private void FooterRight_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _transitioning) return;

        if (_uninstall)
        {
            if (_step == 1)
            {
                UpdateUninstallChromeForStep(2, animate: true);
                UpdateUninstallFeedbackState();
                SlideTransition(UninstallView, UninstallX, UninstallFeedbackView, UninstallFeedbackX, forward: true);
            }
            else
            {
                Close();
            }
            return;
        }

        if (_step == 1)
        {
            StopWelcomeMotion();
            UpdateChromeForStep(2, animate: true);
            SlideTransition(WelcomeView, WelcomeX, ReadyView, ReadyX, forward: true);
            AnimateShowcaseEntrance();
        }
        else if (_step == 2)
        {
            _stageMotionTimer.Stop();
            StopShowcaseMusicWaves();
            StopUtilitiesMotion();
            StopPrivateCounters();
            _liveDemoTimer.Stop();
            UpdateChromeForStep(3, animate: true);
            SlideTransition(ReadyView, ReadyX, PrivacyView, PrivacyX, forward: true);
        }
        else if (_step == 3)
        {
            _ = RunInstallFlowAsync();
        }
        else if (_step == 5)
        {
            bool launchEffect = _preview || LaunchAfterCheck.IsChecked == true;
            if (launchEffect)
            {
                _ = CloseWithAscendAsync(runPostInstall: true);
            }
            else
            {
                if (!_preview) ApplyPostInstallChoices(launchIfChecked: false);
                Close();
            }
        }
    }

    // ─── Desinstalación en 4 pasos (Revisar → Motivo → Progreso → Completado) ───

    private ToggleButton[] UninstallReasonButtons =>
    [
        ReasonNotUsing, ReasonBugs, ReasonPerformance, ReasonMusic,
        ReasonScreen, ReasonFeatures, ReasonTesting, ReasonOther
    ];

    private void UninstallReason_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateUninstallFeedbackState();
        if (ReferenceEquals(sender, ReasonOther) && ReasonOther.IsChecked == true)
        {
            UninstallOtherBox.Focus();
            UninstallOtherBox.CaretIndex = UninstallOtherBox.Text.Length;
        }
    }

    private void UninstallOtherBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        int len = UninstallOtherBox.Text.Length;
        UninstallOtherPlaceholder.Visibility = len == 0 ? Visibility.Visible : Visibility.Collapsed;
        UninstallCharCount.Text = $"{len} / 400";
        UpdateUninstallFeedbackState();
    }

    private void UninstallOtherBox_FocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateUninstallOtherFrameStyle();
    }

    private void UpdateUninstallOtherFrameStyle()
    {
        bool focused = UninstallOtherBox.IsKeyboardFocusWithin;
        bool otherChecked = ReasonOther.IsChecked == true;
        if (focused)
            UninstallOtherFrame.BorderBrush = BrushBlueSoft;
        else if (otherChecked)
            UninstallOtherFrame.BorderBrush = BrushShelfHot;
        else
            UninstallOtherFrame.BorderBrush = BrushBorderIdle;
    }

    private void UpdateUninstallFeedbackState()
    {
        int selected = 0;
        foreach (var btn in UninstallReasonButtons)
        {
            if (btn.IsChecked == true) selected++;
        }

        bool otherChecked = ReasonOther.IsChecked == true;
        int trimmedLen = UninstallOtherBox.Text.Trim().Length;
        bool otherValid = !otherChecked || trimmedLen >= 3;
        bool canProceed = selected > 0 && otherValid;

        UninstallCommentLabel.Text = otherChecked
            ? (_english ? "Tell us your reason (required)" : "Cuéntanos el motivo (obligatorio)")
            : (_english ? "Want to add any details? (optional)" : "¿Quieres añadir algún detalle? (opcional)");
        UninstallCommentLabel.Foreground = otherChecked
            ? new SolidColorBrush(Color.FromRgb(212, 212, 216))
            : new SolidColorBrush(ColSubtle);

        UpdateUninstallOtherFrameStyle();

        FooterDangerBtn.IsEnabled = canProceed;
        if (_step == 2 && !canProceed)
        {
            FooterValidationText.Text = selected == 0
                ? (_english ? "Select at least one reason" : "Selecciona al menos un motivo")
                : (_english ? "Write your reason (min. 3 chars)" : "Escribe tu motivo (mín. 3 caracteres)");
            FooterValidationText.Visibility = Visibility.Visible;
        }
        else
        {
            FooterValidationText.Visibility = Visibility.Collapsed;
        }
    }

    private bool _uninstallFeedbackSent;

    private void Privacy_Click(object sender, RoutedEventArgs e) => AppLinks.Open(AppLinks.PrivacyUrl);

    private void Support_Click(object sender, RoutedEventArgs e) => AppLinks.Open(AppLinks.SUPPORT_URL);

    /// <summary>Textos de cierre que dependen del idioma y de si el feedback llegó de verdad.</summary>
    private void ApplyDoneTexts()
    {
        DoneSupportLead.Text = Loc.S("I_SupportLead", _english);
        DoneSupportLinkText.Text = Loc.S("I_SupportLink", _english);
        UDoneSupportLead.Text = Loc.S("U_SupportLead", _english);
        UDoneSupportLinkText.Text = Loc.S("U_SupportLink", _english);
        if (_uninstallFeedbackSent)
        {
            UninstallDoneTitle.Text = Loc.S("U_ThanksFeedback", _english);
            UReceipt1Title.Text = Loc.S("U_ReceiptSentTitle", _english);
            UReceipt1Sub.Text = Loc.S("U_ReceiptSentSub", _english);
        }
        else
        {
            UninstallDoneTitle.Text = Loc.S("U_ThanksTrying", _english);
            UReceipt1Title.Text = Loc.S("U_ReceiptNoneTitle", _english);
            UReceipt1Sub.Text = Loc.S("U_ReceiptNoneSub", _english);
        }
    }

    private (List<string> Reasons, string Comment) CollectUninstallFeedback()
    {
        string[] keys =
        [
            "not_using_enough", "bugs_or_crashes", "ram_or_cpu", "music_or_lyrics",
            "in_the_way", "missing_features", "just_testing", "other"
        ];
        var buttons = UninstallReasonButtons;
        var reasons = new List<string>();
        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i].IsChecked == true) reasons.Add(keys[i]);
        }
        return (reasons, UninstallOtherBox.Text.Trim());
    }

    private void UninstallMode_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateUninstallDataUi();
        UpdateUninstallFooter();
        bool fullWipe = FullWipeRadio.IsChecked == true;
        SetAmbientMood(
            Color.FromArgb((byte)(fullWipe ? 54 : 38), 255, 69, 58),
            Color.FromArgb((byte)(fullWipe ? 16 : 12), 255, 105, 97),
            fullWipe ? 0.94 : 0.86,
            fullWipe ? 1.04 : 1.0,
            animate: true);
    }

    private void UpdateUninstallDataUi()
    {
        bool keepData = KeepDataRadio.IsChecked == true;

        UItem4Icon.Stroke = keepData ? BrushGreen : BrushRedSoft;
        UItem4BadgeBg.Background = keepData ? BrushGreenBg : BrushRedBg;
        UItem4Badge.Foreground = keepData ? BrushGreen : BrushRedSoft;
        UItem4Badge.Text = keepData
            ? (_english ? "Keep" : "Conservar")
            : (_english ? "Remove" : "Eliminar");

        UM3Text.Text = keepData
            ? (_english ? "Removing application files" : "Eliminando archivos de la aplicación")
            : (_english ? "Removing app & local data" : "Eliminando aplicación y datos locales");

        UninstallDoneSub.Text = keepData
            ? (_english
                ? "We hope to see you back soon. We kept your settings and saved lyrics safe so picking Isla back up takes a second."
                : "Esperamos verte pronto de vuelta. Guardamos tus ajustes y letras para que retomar Isla te tome un segundo.")
            : (_english
                ? "We hope to see you back soon. We'll use your feedback to build a much better Isla in upcoming releases."
                : "Esperamos verte pronto de vuelta. Usaremos tu opinión para construir una Isla mucho mejor en próximas versiones.");

        UReceipt2Icon.Data = (Geometry)FindResource(keepData ? "FolderGeo" : "SparkleGeo");
        UReceipt2Icon.Stroke = keepData ? BrushGreen : BrushBlueSoft;
        UReceipt2IconBg.Background = keepData ? BrushGreenBg : BrushBlueBg;
        UReceipt2Title.Text = keepData
            ? (_english ? "Ready whenever you return" : "Listo para volver")
            : (_english ? "Our doors stay open" : "Siempre serás bienvenido");
        UReceipt2Sub.Text = keepData
            ? (_english ? "Your settings & lyrics are waiting" : "Tus ajustes y letras te esperan")
            : (_english ? "Reinstall Isla free anytime" : "Vuelve a instalar Isla gratis cuando quieras");
    }

    private void UpdateUninstallFooter()
    {
        FooterBusyText.Visibility = _step == 3 ? Visibility.Visible : Visibility.Collapsed;

        if (_step == 1)
        {
            FooterBrandPanel.Visibility = Visibility.Collapsed;
            FooterLeftBtn.Visibility = Visibility.Visible;
            FooterLeftBtn.Content = _english ? "Cancel" : "Cancelar";
            FooterDangerGroup.Visibility = Visibility.Collapsed;
            FooterRightBtn.Visibility = Visibility.Visible;
            FooterRightBtn.IsEnabled = true;
            FooterRightBtn.Content = _english ? "Continue" : "Continuar";
        }
        else if (_step == 2)
        {
            FooterBrandPanel.Visibility = Visibility.Collapsed;
            FooterLeftBtn.Visibility = Visibility.Visible;
            FooterLeftBtn.Content = _english ? "Back" : "Atrás";
            FooterRightBtn.Visibility = Visibility.Collapsed;
            FooterDangerGroup.Visibility = Visibility.Visible;
            bool fullWipe = FullWipeRadio.IsChecked == true;
            FooterDangerBtn.Content = fullWipe
                ? (_english ? "Remove everything" : "Eliminar todo")
                : (_english ? "Uninstall Isla" : "Desinstalar Isla");
            UpdateUninstallFeedbackState();
        }
        else if (_step == 3)
        {
            FooterBrandPanel.Visibility = Visibility.Visible;
            FooterHintText.Text = _english ? "·  Uninstalling Isla" : "·  Desinstalando Isla";
            FooterLeftBtn.Visibility = Visibility.Collapsed;
            FooterRightBtn.Visibility = Visibility.Collapsed;
            FooterDangerGroup.Visibility = Visibility.Collapsed;
        }
        else
        {
            FooterBrandPanel.Visibility = Visibility.Visible;
            FooterHintText.Text = _english ? "·  We hope to see you back soon" : "·  Esperamos verte pronto de vuelta";
            FooterLeftBtn.Visibility = Visibility.Collapsed;
            FooterDangerGroup.Visibility = Visibility.Collapsed;
            FooterRightBtn.Visibility = Visibility.Visible;
            FooterRightBtn.IsEnabled = true;
            FooterRightBtn.Content = _english ? "See you soon" : "Hasta pronto";
        }
    }

    private void UpdateUninstallChromeForStep(int step, bool animate)
    {
        _step = step;
        Border[] dots = [StepDot1, StepDot2, StepDot3, StepDot4];
        StepDot5.Visibility = Visibility.Collapsed;
        Color passedCol = step == 4 ? Color.FromRgb(48, 209, 88) : Color.FromRgb(255, 69, 58);

        for (int i = 0; i < dots.Length; i++)
        {
            int idx = i + 1;
            double targetW = idx == step ? 26 : 6;
            Color targetCol = idx == step ? ColActive : (idx < step ? passedCol : ColIdle);

            if (animate)
            {
                dots[i].BeginAnimation(WidthProperty, new DoubleAnimation(targetW, TimeSpan.FromMilliseconds(240))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
                if (dots[i].Background is not SolidColorBrush b || b.IsFrozen)
                    dots[i].Background = new SolidColorBrush(dots[i].Background is SolidColorBrush sb ? sb.Color : ColIdle);
                dots[i].Background.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetCol, TimeSpan.FromMilliseconds(220)));
            }
            else
            {
                dots[i].Width = targetW;
                dots[i].Background = new SolidColorBrush(targetCol);
            }
        }
        UpdateUninstallFooter();
    }

    private void ResetUninstallMilestones()
    {
        for (int i = 1; i <= 4; i++) SetUninstallMilestoneState(i, 0);
        UProgressFillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        UProgressFillScale.ScaleX = 0;
        UProgressIcon.BeginAnimation(OpacityProperty, null);
        UProgressIcon.Opacity = 1;
        _progressDisplayed = 0;
        _progressTarget = 0;
        _progressLastInt = 0;
        UProgressPercentText.Text = "0 %";
        UProgressAura.BeginAnimation(OpacityProperty, null);
        UProgressAura.Opacity = 0.32;
    }

    private void SetUninstallMilestoneState(int index, int state)
    {
        (Border row, Ellipse dot, Ellipse pulse, ScaleTransform pulseScale, UIElement check, ScaleTransform scale, TextBlock txt) = index switch
        {
            1 => (UM1Row, UM1Dot, UM1Pulse, UM1PulseScale, UM1Check, UM1Scale, UM1Text),
            2 => (UM2Row, UM2Dot, UM2Pulse, UM2PulseScale, UM2Check, UM2Scale, UM2Text),
            3 => (UM3Row, UM3Dot, UM3Pulse, UM3PulseScale, UM3Check, UM3Scale, UM3Text),
            _ => (UM4Row, UM4Dot, UM4Pulse, UM4PulseScale, UM4Check, UM4Scale, UM4Text)
        };

        if (state == 0)
        {
            StopUninstallMilestonePulse(index);
            row.Background = Brushes.Transparent;
            dot.Visibility = Visibility.Visible;
            dot.Fill = new SolidColorBrush(Color.FromRgb(63, 63, 70));
            check.Visibility = Visibility.Collapsed;
            txt.Foreground = new SolidColorBrush(Color.FromRgb(99, 99, 107));
        }
        else if (state == 1)
        {
            row.Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
            dot.Visibility = Visibility.Visible;
            dot.Fill = BrushRedSoft;
            check.Visibility = Visibility.Collapsed;
            txt.Foreground = new SolidColorBrush(ColActive);

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(950);
            pulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.65, 1.55, dur) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
            pulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.65, 1.55, dur) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
            pulse.BeginAnimation(OpacityProperty, new DoubleAnimation(0.85, 0, dur) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
        }
        else
        {
            StopUninstallMilestonePulse(index);
            row.Background = Brushes.Transparent;
            dot.Visibility = Visibility.Collapsed;
            check.Visibility = Visibility.Visible;
            txt.Foreground = new SolidColorBrush(Color.FromRgb(161, 161, 170));
            var pop = new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 }
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }
    }

    private void StopUninstallMilestonePulse(int index)
    {
        (Ellipse pulse, ScaleTransform pulseScale) = index switch
        {
            1 => (UM1Pulse, UM1PulseScale),
            2 => (UM2Pulse, UM2PulseScale),
            3 => (UM3Pulse, UM3PulseScale),
            _ => (UM4Pulse, UM4PulseScale)
        };
        pulse.BeginAnimation(OpacityProperty, null);
        pulse.Opacity = 0;
        pulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        pulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        pulseScale.ScaleX = 0.6;
        pulseScale.ScaleY = 0.6;
    }

    private void StartUninstallProgressMotion()
    {
        AnimateWaveBar(UPW1, 5, 13, 520, 0);
        AnimateWaveBar(UPW2, 8, 19, 420, 120);
        AnimateWaveBar(UPW3, 6, 15, 480, 60);

        UShimmerX.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-110, 520, TimeSpan.FromMilliseconds(1250))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });

        _progressLastTick = Stopwatch.GetTimestamp();
        if (!_progressCounterHooked)
        {
            CompositionTarget.Rendering += OnProgressCounterFrame;
            _progressCounterHooked = true;
        }
    }

    private void StopUninstallProgressMotion()
    {
        if (_progressCounterHooked)
        {
            CompositionTarget.Rendering -= OnProgressCounterFrame;
            _progressCounterHooked = false;
        }
        StopWaveBars(UPW1, UPW2, UPW3);
        UShimmerX.BeginAnimation(TranslateTransform.XProperty, null);
        UShimmerX.X = -110;
        for (int i = 1; i <= 4; i++) StopUninstallMilestonePulse(i);
    }

    private void UpdateUninstallProgressBar(string detail, double progress)
    {
        UProgressStepText.Text = detail;
        double clamped = Math.Clamp(progress, 0, 1);
        _progressTarget = clamped;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        UProgressFillScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(clamped, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease });
        UProgressIcon.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0 - clamped * 0.55, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease });
        UProgressAura.BeginAnimation(OpacityProperty, new DoubleAnimation(0.32 + clamped * 0.58, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease });
    }

    private void PlayUninstallDoneReveal()
    {
        SetAmbientMood(Color.FromArgb(40, 10, 132, 255), Color.FromArgb(14, 48, 209, 88), 0.90, 1.04, animate: true);

        UDonePill.BeginAnimation(WidthProperty, null);
        UDonePill.Width = 104;
        UDonePillTextGroup.BeginAnimation(OpacityProperty, null);
        UDonePillTextGroup.Opacity = 0;
        UDoneHeadlineGroup.BeginAnimation(OpacityProperty, null);
        UDoneHeadlineGroup.Opacity = 0;
        UDoneHeadlineY.BeginAnimation(TranslateTransform.YProperty, null);
        UDoneHeadlineY.Y = 12;
        UDoneReceiptGrid.BeginAnimation(OpacityProperty, null);
        UDoneReceiptGrid.Opacity = 0;
        UDoneReceiptY.BeginAnimation(TranslateTransform.YProperty, null);
        UDoneReceiptY.Y = 14;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        UDonePill.BeginAnimation(WidthProperty, new DoubleAnimation(104, 320, TimeSpan.FromMilliseconds(500))
        {
            BeginTime = TimeSpan.FromMilliseconds(80),
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.20 }
        });
        UDonePillTextGroup.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300))
        {
            BeginTime = TimeSpan.FromMilliseconds(250),
            EasingFunction = ease
        });
        UDoneHeadlineGroup.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(340))
        {
            BeginTime = TimeSpan.FromMilliseconds(260),
            EasingFunction = ease
        });
        UDoneHeadlineY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(360))
        {
            BeginTime = TimeSpan.FromMilliseconds(260),
            EasingFunction = ease
        });
        UDoneReceiptGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(360))
        {
            BeginTime = TimeSpan.FromMilliseconds(360),
            EasingFunction = ease
        });
        UDoneReceiptY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(380))
        {
            BeginTime = TimeSpan.FromMilliseconds(360),
            EasingFunction = ease
        });

        AnimateBadge(UninstallBadgeScale);
        FireRipple(URipple1, URipple1Scale, delayMs: 210, durationMs: 1150, peakOpacity: 0.65, endScale: 1.40);
    }

    private async void UninstallConfirm_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _transitioning || !FooterDangerBtn.IsEnabled) return;
        _busy = true;
        CloseButton.IsEnabled = false;
        LangSwitchChrome.IsEnabled = false;
        LangSwitchChrome.Opacity = 0.45;
        UninstallErrorText.Visibility = Visibility.Collapsed;
        ResetUninstallMilestones();

        bool keepData = KeepDataRadio.IsChecked == true;
        var feedback = CollectUninstallFeedback();
        Task<bool>? feedbackTask = null;
        if (!_preview && (feedback.Reasons.Count > 0 || feedback.Comment.Length >= 3))
        {
            // Se envía en paralelo a la desinstalación, con un tope corto (≤ 5 s) para no trabarla.
            feedbackTask = FeedbackClient.SendAsync(new Dictionary<string, object?>
            {
                ["source"] = "uninstall",
                ["app"] = "Isla",
                ["appVersion"] = Installer.Version,
                ["lang"] = _english ? "en" : "es",
                ["keepData"] = keepData,
                ["reasons"] = feedback.Reasons,
                ["comment"] = feedback.Comment,
            }, TimeSpan.FromSeconds(5));
        }
        UpdateUninstallDataUi();
        UpdateUninstallChromeForStep(3, animate: true);
        SlideTransition(UninstallFeedbackView, UninstallFeedbackX, UninstallProgressView, UninstallProgressX, forward: true);
        StartUninstallProgressMotion();

        try
        {
            SetUninstallMilestoneState(1, 1);
            UpdateUninstallProgressBar("Isla.exe", 0.24);
            await Task.Delay(_preview ? 500 : 280);
            SetUninstallMilestoneState(1, 2);

            SetUninstallMilestoneState(2, 1);
            UpdateUninstallProgressBar(_english ? "Start Menu · Registry" : "Menú Inicio · Registro", 0.56);
            if (_preview)
                await Task.Delay(620);
            else
                await Task.Run(() => Installer.PerformUninstall(keepData));
            SetUninstallMilestoneState(2, 2);
            _uninstallFeedbackSent = feedbackTask != null && await feedbackTask;
            ApplyDoneTexts();

            SetUninstallMilestoneState(3, 1);
            UpdateUninstallProgressBar(keepData ? @"C:\Program Files\Isla" : @"C:\Program Files\Isla · %AppData%\Isla", 0.86);
            await Task.Delay(_preview ? 640 : 260);
            SetUninstallMilestoneState(3, 2);

            SetUninstallMilestoneState(4, 1);
            UpdateUninstallProgressBar(_english ? "Cleanup complete" : "Limpieza completada", 1.0);
            await Task.Delay(380);
            SetUninstallMilestoneState(4, 2);
            await Task.Delay(300);

            StopUninstallProgressMotion();
            _busy = false;
            _uninstallDone = true;
            CloseButton.IsEnabled = true;
            LangSwitchChrome.IsEnabled = true;
            LangSwitchChrome.Opacity = 1;
            UpdateUninstallChromeForStep(4, animate: true);
            SlideTransition(UninstallProgressView, UninstallProgressX, UninstallDoneView, UninstallDoneX, forward: true);
            PlayUninstallDoneReveal();
        }
        catch (Exception error)
        {
            Log.Error("Instalador: desinstalar", error);
            StopUninstallProgressMotion();
            _busy = false;
            CloseButton.IsEnabled = true;
            LangSwitchChrome.IsEnabled = true;
            LangSwitchChrome.Opacity = 1;
            UninstallErrorText.Text = _english
                ? $"Could not complete uninstall: {error.Message}"
                : $"No se pudo completar la desinstalación: {error.Message}";
            UninstallErrorText.Visibility = Visibility.Visible;
            UpdateUninstallChromeForStep(1, animate: true);
            SlideTransition(UninstallProgressView, UninstallProgressX, UninstallView, UninstallX, forward: false);
        }
    }

    private void ApplyPostInstallChoices(bool launchIfChecked)
    {
        if (_finalized) return;
        _finalized = true;
        try
        {
            string targetExe = Installer.DefaultInstallExe;
            Settings.Current.Language = _english ? "en" : "es";
            Settings.Current.OnlineLyrics = NetLyricsCheck.IsChecked == true;
            Settings.Current.SiteIcons = NetIconsCheck.IsChecked == true;
            Settings.Current.CheckUpdates = NetUpdatesCheck.IsChecked == true;
            Settings.Write();
            Installer.SetAutoStartFor(targetExe, AutoStartCheck.IsChecked == true);

            if (DesktopCheck.IsChecked == true)
                Installer.CreateShortcut(Installer.DesktopShortcut, targetExe, "Isla by Arkan");
            else if (File.Exists(Installer.DesktopShortcut))
                try { File.Delete(Installer.DesktopShortcut); } catch { }

            if (launchIfChecked && LaunchAfterCheck.IsChecked == true)
                Process.Start(new ProcessStartInfo(targetExe) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception error)
        {
            Log.Error("Instalador: finalizar", error);
        }
    }

    // ─── Hitos y flujo de instalación ───

    private void ResetMilestones()
    {
        for (int i = 1; i <= 4; i++) SetMilestoneState(i, 0);
        ProgressFillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ProgressFillScale.ScaleX = 0;
        _progressDisplayed = 0;
        _progressTarget = 0;
        _progressLastInt = 0;
        ProgressPercentText.Text = "0 %";
        ProgressAura.BeginAnimation(OpacityProperty, null);
        ProgressAura.Opacity = 0.28;
    }

    private void SetMilestoneState(int index, int state)
    {
        (Border row, Ellipse dot, Ellipse pulse, ScaleTransform pulseScale, UIElement check, ScaleTransform scale, TextBlock txt) = index switch
        {
            1 => (M1Row, M1Dot, M1Pulse, M1PulseScale, M1Check, M1Scale, M1Text),
            2 => (M2Row, M2Dot, M2Pulse, M2PulseScale, M2Check, M2Scale, M2Text),
            3 => (M3Row, M3Dot, M3Pulse, M3PulseScale, M3Check, M3Scale, M3Text),
            _ => (M4Row, M4Dot, M4Pulse, M4PulseScale, M4Check, M4Scale, M4Text)
        };

        if (state == 0)
        {
            StopMilestonePulse(index);
            row.Background = Brushes.Transparent;
            dot.Visibility = Visibility.Visible;
            dot.Fill = new SolidColorBrush(Color.FromRgb(63, 63, 70));
            check.Visibility = Visibility.Collapsed;
            txt.Foreground = new SolidColorBrush(Color.FromRgb(99, 99, 107));
        }
        else if (state == 1)
        {
            row.Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
            dot.Visibility = Visibility.Visible;
            dot.Fill = new SolidColorBrush(Color.FromRgb(84, 168, 255));
            check.Visibility = Visibility.Collapsed;
            txt.Foreground = new SolidColorBrush(ColActive);

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(950);
            pulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.65, 1.55, dur) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
            pulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.65, 1.55, dur) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
            pulse.BeginAnimation(OpacityProperty, new DoubleAnimation(0.85, 0, dur) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
        }
        else
        {
            StopMilestonePulse(index);
            row.Background = Brushes.Transparent;
            dot.Visibility = Visibility.Collapsed;
            check.Visibility = Visibility.Visible;
            txt.Foreground = new SolidColorBrush(Color.FromRgb(161, 161, 170));
            var pop = new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 }
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }
    }

    private async Task RunInstallFlowAsync()
    {
        _busy = true;
        CloseButton.IsEnabled = false;
        LangSwitchChrome.IsEnabled = false;
        LangSwitchChrome.Opacity = 0.45;
        ErrorText.Visibility = Visibility.Collapsed;
        ResetMilestones();

        UpdateChromeForStep(4, animate: true);
        SetAmbientMood(Color.FromArgb(34, 10, 132, 255), Color.FromArgb(12, 84, 168, 255), 0.72, 0.96, animate: true);
        SlideTransition(PrivacyView, PrivacyX, ProgressView, ProgressX, forward: true);
        StartProgressMotion();

        if (_preview)
        {
            await RunPreviewSimulationAsync();
            StopProgressMotion();
            _busy = false;
            CloseButton.IsEnabled = true;
            LangSwitchChrome.IsEnabled = true;
            LangSwitchChrome.Opacity = 1;
            UpdateChromeForStep(5, animate: true);
            SlideTransition(ProgressView, ProgressX, DoneView, DoneX, forward: true);
            PlayDoneCelebration();
            return;
        }

        try
        {
            string targetExe = Installer.DefaultInstallExe;

            SetMilestoneState(1, 1);
            await SetProgressAsync(Installer.DefaultInstallDir, 0.12);
            await Task.Delay(200);
            using (var elevated = StartElevatedInstall())
            {
                SetMilestoneState(1, 2);
                SetMilestoneState(2, 1);
                await SetProgressAsync(targetExe, 0.30);
                await FollowElevatedInstallAsync(elevated, 0.30, 0.74);
            }
            await Task.Run(Installer.RemoveLegacyInstall);
            SetMilestoneState(2, 2);

            SetMilestoneState(3, 1);
            await SetProgressAsync(_english ? "Start Menu · Desktop" : "Menú Inicio · Escritorio", 0.86);
            await Task.Run(() => Installer.CreateShortcut(Installer.StartMenuShortcut, targetExe, "Isla by Arkan"));
            await Task.Delay(200);
            SetMilestoneState(3, 2);

            SetMilestoneState(4, 1);
            await SetProgressAsync(_english ? "Windows Installed Apps" : "Aplicaciones instaladas de Windows", 0.96);
            await Task.Delay(160);
            await SetProgressAsync(targetExe, 1.0);
            SetMilestoneState(4, 2);
            await Task.Delay(320);

            _installedInSession = true;
            StopProgressMotion();
            _busy = false;
            CloseButton.IsEnabled = true;
            LangSwitchChrome.IsEnabled = true;
            LangSwitchChrome.Opacity = 1;
            UpdateChromeForStep(5, animate: true);
            SlideTransition(ProgressView, ProgressX, DoneView, DoneX, forward: true);
            PlayDoneCelebration();
        }
        catch (Exception error)
        {
            Log.Error("Instalador: instalar", error);
            StopProgressMotion();
            _busy = false;
            CloseButton.IsEnabled = true;
            LangSwitchChrome.IsEnabled = true;
            LangSwitchChrome.Opacity = 1;
            ErrorText.Text = _english
                ? $"Installation could not be completed: {error.Message}"
                : $"No se pudo completar la instalación: {error.Message}";
            ErrorText.Visibility = Visibility.Visible;
            UpdateChromeForStep(3, animate: true);
            SlideTransition(ProgressView, ProgressX, PrivacyView, PrivacyX, forward: false);
        }
    }

    private async Task RunPreviewSimulationAsync()
    {
        SetMilestoneState(1, 1);
        await SetProgressAsync(@"C:\Program Files\Isla", 0.22);
        await Task.Delay(560);
        SetMilestoneState(1, 2);

        SetMilestoneState(2, 1);
        await SetProgressAsync(@"C:\Program Files\Isla\Isla.exe", 0.58);
        await Task.Delay(800);
        SetMilestoneState(2, 2);

        SetMilestoneState(3, 1);
        await SetProgressAsync(_english ? "Start Menu · Desktop" : "Menú Inicio · Escritorio", 0.86);
        await Task.Delay(560);
        SetMilestoneState(3, 2);

        SetMilestoneState(4, 1);
        await SetProgressAsync(_english ? "Windows Installed Apps" : "Aplicaciones instaladas de Windows", 0.96);
        await Task.Delay(440);
        await SetProgressAsync(@"C:\Program Files\Isla\Isla.exe", 1.0);
        SetMilestoneState(4, 2);
        await Task.Delay(380);
    }

    /// <summary>
    /// Abre el mismo ejecutable con permisos de administrador para escribir en Program Files.
    /// El aviso de Windows aparece aquí; si se cancela, no se ha modificado nada.
    /// </summary>
    private Process StartElevatedInstall()
    {
        try { return Installer.StartElevated(); }
        catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException(_english
                ? "Windows needs your permission to install in Program Files. Try again and choose Yes."
                : "Windows necesita tu permiso para instalar en Archivos de programa. Inténtalo de nuevo y elige «Sí».");
        }
    }

    /// <summary>Muestra el avance real leyendo el tamaño del archivo provisional mientras se copia.</summary>
    private async Task FollowElevatedInstallAsync(Process elevated, double fromProgress, double toProgress)
    {
        string staging = Path.Combine(Installer.DefaultInstallDir, Installer.StagingFileName);
        long total = new FileInfo(Environment.ProcessPath!).Length;
        var exited = elevated.WaitForExitAsync();
        while (await Task.WhenAny(exited, Task.Delay(90)) != exited)
        {
            try
            {
                var file = new FileInfo(staging);
                if (file.Exists && total > 0)
                    UpdateProgressBar(fromProgress + (toProgress - fromProgress) * Math.Min(1, (double)file.Length / total));
            }
            catch { }
        }
        if (elevated.ExitCode != 0)
            throw new InvalidOperationException(_english
                ? "Files could not be copied to Program Files. Close Isla and try again."
                : "No se pudieron copiar los archivos a Archivos de programa. Cierra Isla e inténtalo de nuevo.");
        UpdateProgressBar(toProgress);
    }

    private Task SetProgressAsync(string text, double progress)
    {
        ProgressStepText.Text = text;
        UpdateProgressBar(progress);
        return Task.CompletedTask;
    }

    private void UpdateProgressBar(double progress)
    {
        double clamped = Math.Clamp(progress, 0, 1);
        _progressTarget = clamped;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        ProgressFillScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(clamped, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease });

        // El aura y la luz de fondo se cargan visualmente con el progreso
        ProgressAura.BeginAnimation(OpacityProperty, new DoubleAnimation(0.28 + clamped * 0.72, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease });
        AmbientGlow.BeginAnimation(OpacityProperty, new DoubleAnimation(0.68 + clamped * 0.32, TimeSpan.FromMilliseconds(360)) { EasingFunction = ease });
        AmbientGlowScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95 + clamped * 0.16, TimeSpan.FromMilliseconds(360)) { EasingFunction = ease });
    }

    private void SlideTransition(UIElement outgoing, TranslateTransform outX, UIElement incoming, TranslateTransform inX, bool forward)
    {
        _transitioning = true;
        double shift = forward ? 36 : -36;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var outFade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease };
        outFade.Completed += (_, _) => outgoing.Visibility = Visibility.Collapsed;
        outgoing.BeginAnimation(OpacityProperty, outFade);
        outX.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, -shift * 0.65, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });

        incoming.Visibility = Visibility.Visible;
        incoming.Opacity = 0;
        inX.X = shift;
        incoming.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260))
        {
            BeginTime = TimeSpan.FromMilliseconds(55),
            EasingFunction = ease
        });
        var inSlide = new DoubleAnimation(shift, 0, TimeSpan.FromMilliseconds(280))
        {
            BeginTime = TimeSpan.FromMilliseconds(55),
            EasingFunction = ease
        };
        inSlide.Completed += (_, _) => _transitioning = false;
        inX.BeginAnimation(TranslateTransform.XProperty, inSlide);
    }

    private static void AnimateBadge(ScaleTransform scale)
    {
        var pop = new DoubleAnimation(0.4, 1, TimeSpan.FromMilliseconds(440))
        {
            BeginTime = TimeSpan.FromMilliseconds(140),
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.52 }
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }
}
