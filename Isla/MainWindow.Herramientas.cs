using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Isla;

public partial class MainWindow
{
    private readonly Stopwatch _chrono = new();
    private DispatcherTimer? _chronoTick;

    private bool ChronoActive => _chrono.IsRunning || _chrono.Elapsed > TimeSpan.Zero;

    private FrameworkElement? _view;

    private static readonly Brush TabActiveBg = Frozen(new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)));
    private static readonly Brush TabInactiveFg = Frozen(new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)));

    private bool IsSecondaryView(FrameworkElement? v) => v == ShelfView || v == ToolsView || v == MenuView;

    private int ViewOrder(FrameworkElement v) => v == ShelfView ? 1 : v == ToolsView ? 2 : v == MenuView ? 3 : 0;

    private void UpdateTabBar()
    {
        bool secondary = IsSecondaryView(_view);
        SecondaryPanel.Visibility = secondary ? Visibility.Visible : Visibility.Collapsed;
        SecondaryPanel.IsHitTestVisible = secondary;

        bool shelf = _view == ShelfView;
        bool tools = _view == ToolsView;
        bool audio = _view == MenuView;

        TabShelfBtn.Background = shelf ? TabActiveBg : Brushes.Transparent;
        TabShelfBtn.Foreground = shelf ? Brushes.White : TabInactiveFg;
        TabToolsBtn.Background = tools ? TabActiveBg : Brushes.Transparent;
        TabToolsBtn.Foreground = tools ? Brushes.White : TabInactiveFg;
        TabAudioBtn.Background = audio ? TabActiveBg : Brushes.Transparent;
        TabAudioBtn.Foreground = audio ? Brushes.White : TabInactiveFg;
    }

    private void SecondaryBack_Click(object sender, RoutedEventArgs e) =>
        ShowView(Idle ? HomeView : PlayerView);

    private void TabShelf_Click(object sender, RoutedEventArgs e)
    {
        SetLyricsOpen(false);
        ShowView(ShelfView);
    }

    private void TabTools_Click(object sender, RoutedEventArgs e)
    {
        SetLyricsOpen(false);
        _customOpen = false;
        ShowView(ToolsView);
    }

    private void AudioMenu_Click(object sender, RoutedEventArgs e)
    {
        SetLyricsOpen(false);
        RefreshMenu();
        ShowView(MenuView);
    }

    private void ShowView(FrameworkElement enter, bool animate = true)
    {
        var leave = _view ?? PlayerView;
        if (enter != ToolsView) _customOpen = false;
        _view = enter;
        UpdateTabBar();
        if (enter == ToolsView) UpdateTools();
        if (enter == HomeView) UpdateHome();
        if (enter == ShelfView) RenderShelf();
        if (enter == PlayerView && leave != PlayerView)
            Dispatcher.InvokeAsync(() => { UpdateProgress(animate: false); UpdateVolumeUi(); }, DispatcherPriority.Loaded);

        foreach (var view in new FrameworkElement[] { PlayerView, HomeView, ToolsView, MenuView, ShelfView })
        {
            view.IsHitTestVisible = view == enter;
            if (animate && (view == enter || view == leave)) continue;
            view.BeginAnimation(OpacityProperty, null);
            view.Opacity = 1;
            var still = Slide(view);
            still.BeginAnimation(TranslateTransform.XProperty, null);
            still.X = 0;
            view.Visibility = view == enter ? Visibility.Visible : Visibility.Collapsed;
        }
        if (!animate || enter == leave) return;

        if (IsSecondaryView(leave) && !IsSecondaryView(enter)) SecondaryPanel.Visibility = Visibility.Visible;

        double dir = ViewOrder(enter) >= ViewOrder(leave) ? 1 : -1;
        var slideIn = Slide(enter);
        var slideOut = Slide(leave);

        if (enter.Visibility != Visibility.Visible)
        {
            enter.BeginAnimation(OpacityProperty, null);
            enter.Opacity = 0;
            enter.Visibility = Visibility.Visible;
            slideIn.BeginAnimation(TranslateTransform.XProperty, null);
            slideIn.X = 36 * dir;
        }

        var fadeOut = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150));
        fadeOut.Completed += (_, _) =>
        {
            if (_view != leave) leave.Visibility = Visibility.Collapsed;
            if (!IsSecondaryView(_view)) SecondaryPanel.Visibility = Visibility.Collapsed;
        };
        leave.BeginAnimation(OpacityProperty, fadeOut);
        slideOut.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-36 * dir, TimeSpan.FromMilliseconds(170))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        });

        Fade(enter, 1, 240, 100);
        slideIn.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(320))
        {
            BeginTime = TimeSpan.FromMilliseconds(90),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private static TranslateTransform Slide(UIElement view)
    {
        if (view.RenderTransform is TranslateTransform { IsFrozen: false } slide) return slide;
        var created = new TranslateTransform();
        view.RenderTransform = created;
        return created;
    }

    private const double BubbleMenuW = 264;
    private bool _bubbleMenuOpen;
    private DispatcherTimer? _bubbleMenuLeave;

    private void SetBubbleMenu(bool open)
    {
        _bubbleMenuLeave?.Stop();
        if (open == _bubbleMenuOpen) return;
        _bubbleMenuOpen = open;
        BubbleMenu.IsHitTestVisible = open;

        var pop = new DoubleAnimation(open ? 1 : 0.9, TimeSpan.FromMilliseconds(open ? 320 : 140))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = open ? 0.4 : 0 }
        };
        BubbleMenuPop.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        BubbleMenuPop.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        if (open)
        {
            UpdateBubbleMenu();
            BubbleMenu.Visibility = Visibility.Visible;
            Fade(BubbleMenu, 1, 160, 0);
        }
        else
        {
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140));
            fade.Completed += (_, _) => { if (!_bubbleMenuOpen) BubbleMenu.Visibility = Visibility.Collapsed; };
            BubbleMenu.BeginAnimation(OpacityProperty, fade);
        }
    }

    private void PlaceBubbleMenu(bool beside)
    {
        double sc = S.Scale, gap = 8, bw = TimerBubbleWidth;
        BubbleMenuZoom.ScaleX = BubbleMenuZoom.ScaleY = sc;
        double top = 6 + (CompactH + 6) * sc;
        double side = Math.Max(0, 12 + ((beside ? (CompactW + gap) * (_lyricSideShown ? 2 : 1) : 0) + bw - BubbleMenuW) * sc);
        double shift = beside ? (CompactW / 2 + gap + bw - BubbleMenuW / 2) * sc : 0;
        BubbleMenu.HorizontalAlignment = TimerBubble.HorizontalAlignment;
        BubbleMenu.Margin = S.Position switch
        {
            "Left" => new Thickness(side, top, 0, 0),
            "Right" => new Thickness(0, top, side, 0),
            _ when _lyricsSide => new Thickness(0, top, 2 * (shift - _islandShift), 0),
            _ => new Thickness(2 * shift, top, 0, 0),
        };
    }

    private void UpdateBubbleMenu()
    {
        bool timing = TimerRunning;
        MenuTimerRow.Visibility = timing ? Visibility.Visible : Visibility.Collapsed;
        MenuChronoRow.Visibility = ChronoActive ? Visibility.Visible : Visibility.Collapsed;
        MenuSeparator.Visibility = timing && ChronoActive ? Visibility.Visible : Visibility.Collapsed;
        if (timing)
        {
            MenuTimerText.Text = FormatTimer(TimerRemaining());
            MenuTimerPauseIcon.Data = (Geometry)FindResource(TimerPaused ? "PlayGeo" : "PauseGeo");
            MenuTimerPauseBtn.ToolTip = TimerPaused ? Loc.T("Reanudar", "Resume") : Loc.T("Pausar", "Pause");
        }
        MenuChronoText.Text = FormatChrono(_chrono.Elapsed);
        MenuChronoIcon.Data = (Geometry)FindResource(_chrono.IsRunning ? "PauseGeo" : "PlayGeo");
        MenuChronoToggle.ToolTip = _chrono.IsRunning ? Loc.T("Pausar", "Pause") : Loc.T("Seguir", "Resume");
    }

    private void BubbleArea_MouseEnter(object sender, MouseEventArgs e) => _bubbleMenuLeave?.Stop();

    private void BubbleArea_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_bubbleMenuOpen) return;
        if (_bubbleMenuLeave == null)
        {
            _bubbleMenuLeave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _bubbleMenuLeave.Tick += (_, _) => SetBubbleMenu(false);
        }
        _bubbleMenuLeave.Stop();
        _bubbleMenuLeave.Start();
    }

    private void TimerAdd5_Click(object sender, RoutedEventArgs e) => AddToTimer(TimeSpan.FromMinutes(5));

    private void ToolsSettings_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void Tuck_Click(object sender, RoutedEventArgs e)
    {
        SetLyricsOpen(false);
        _collapseTimer.Stop();
        _peekTimer.Stop();
        _mouseOver = false;
        _tuckedByUser = true;
        SetExpanded(false);
        SetTucked(true);
        e.Handled = true;
    }

    private void UpdateTools()
    {
        bool timing = TimerRunning;
        if (timing) _customOpen = false;
        TimerChoices.Visibility = timing ? Visibility.Collapsed : Visibility.Visible;
        TimerPickerView.Visibility = _customOpen ? Visibility.Visible : Visibility.Collapsed;
        ToolsMain.Visibility = _customOpen ? Visibility.Collapsed : Visibility.Visible;
        TimerActive.Visibility = timing ? Visibility.Visible : Visibility.Collapsed;
        if (timing)
        {
            ToolsTimerText.Text = FormatTimer(TimerRemaining());
            TimerPauseBtn.Content = TimerPaused ? Loc.T("Seguir", "Resume") : Loc.T("Pausar", "Pause");
        }

        var t = _chrono.Elapsed;
        ChronoText.Text = $"{FormatChrono(t)},{t.Milliseconds / 100}";
        ChronoStartBtn.Content = _chrono.IsRunning ? Loc.T("Pausar", "Pause") : ChronoActive ? Loc.T("Seguir", "Resume") : Loc.T("Iniciar", "Start");
        AwakeBtn.Foreground = _keepAwake ? ModeOn : Brushes.White;
    }

    internal static string FormatChrono(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    private void TimerChoice_Click(object sender, RoutedEventArgs e)
    {
        StartTimerAndDeploy(TimeSpan.FromMinutes(int.Parse((string)((Button)sender).Tag)));
    }

    private bool _customOpen, _wheelsReady;

    private bool CustomPickerLocked => _expanded && _view == ToolsView && _customOpen;

    private TimeSpan CustomDuration => new(HoursWheel.Value, MinutesWheel.Value, SecondsWheel.Value);

    private void TimerCustomOpen_Click(object sender, RoutedEventArgs e)
    {
        if (!_wheelsReady)
        {
            _wheelsReady = true;
            MinutesWheel.Value = 15;
        }
        _collapseTimer.Stop();
        _peekTimer.Stop();
        _customOpen = true;
        UpdateTools();
    }

    private void TimerCustomClose_Click(object sender, RoutedEventArgs e)
    {
        _customOpen = false;
        UpdateTools();
        if (!_mouseOver)
        {
            _collapseTimer.Stop();
            _collapseTimer.Start();
        }
    }

    private void TimerWheel_ValueChanged(object? sender, EventArgs e) =>
        TimerCustomStartBtn.IsEnabled = HoursWheel?.Value + MinutesWheel?.Value + SecondsWheel?.Value > 0;

    private void TimerPicker_MouseWheel(object sender, MouseWheelEventArgs e) => e.Handled = true;

    private void TimerCustomStart_Click(object sender, RoutedEventArgs e)
    {
        _customOpen = false;
        StartTimerAndDeploy(CustomDuration);
    }

    private void StartTimerAndDeploy(TimeSpan duration)
    {
        StartTimer(duration, announce: false);
        _mouseOver = false;
        _collapseTimer.Stop();
        _peekTimer.Stop();
        _lastActivity = Environment.TickCount64;
        SetExpanded(false);
    }

    private void TimerPause_Click(object sender, RoutedEventArgs e) => ToggleTimerPause();

    private void TimerAdd_Click(object sender, RoutedEventArgs e) => AddToTimer(TimeSpan.FromMinutes(1));

    private void TimerCancel_Click(object sender, RoutedEventArgs e) => CancelTimer();

    private void ChronoStart_Click(object sender, RoutedEventArgs e) => ToggleChrono();

    private void ChronoReset_Click(object sender, RoutedEventArgs e) => ResetChrono();

    private void ToggleChrono()
    {
        if (_chronoTick == null)
        {
            _chronoTick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _chronoTick.Tick += (_, _) =>
            {
                if (ToolsView.IsVisible && _expanded) UpdateTools();
                RefreshBubbleText();
            };
        }
        if (_chrono.IsRunning) { _chrono.Stop(); _chronoTick.Stop(); }
        else { _chrono.Start(); _chronoTick.Start(); }
        UpdateTools();
        UpdateBubble();
    }

    private void ResetChrono()
    {
        _chrono.Reset();
        _chronoTick?.Stop();
        UpdateTools();
        UpdateBubble();
    }

    private void RefreshBubbleText()
    {
        bool timing = TimerRunning;
        string text = timing ? FormatTimer(TimerRemaining()) : FormatChrono(_chrono.Elapsed);
        if (TimerText.Text != text) TimerText.Text = text;
        BubbleGlyph.Data = (Geometry)FindResource(timing && TimerPaused ? "PauseGeo" : "TimerGeo");
        var brush = timing ? OrangeBrush : Brushes.White;
        if (!ReferenceEquals(TimerText.Foreground, brush))
        {
            TimerText.Foreground = brush;
            BubbleGlyph.Stroke = brush;
        }
        if (_bubbleMenuOpen) UpdateBubbleMenu();
    }
}
