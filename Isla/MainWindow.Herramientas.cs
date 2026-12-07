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
    // ───────────────────────── Opciones dentro de la píldora ─────────────────────────

    private readonly Stopwatch _chrono = new();
    private DispatcherTimer? _chronoTick;

    private bool ChronoActive => _chrono.IsRunning || _chrono.Elapsed > TimeSpan.Zero;

    private FrameworkElement? _view; // la vista abierta: reproductor, opciones o menú

    private void ShowTools(bool show, bool animate = true) => ShowView(show ? ToolsView : PlayerView, animate);

    /// <summary>
    /// Cambia entre reproductor, opciones y menú: la vista que sale se desliza y se apaga, y la otra
    /// entra desde el lado contrario. Sin animar al abrir la píldora.
    /// </summary>
    private void ShowView(FrameworkElement enter, bool animate = true)
    {
        var leave = _view ?? PlayerView;
        _view = enter;
        if (enter == ToolsView) UpdateTools();
        // Con el reproductor oculto sus barras no se miden: se ponen al día al volver
        if (enter == PlayerView && leave != PlayerView)
            Dispatcher.InvokeAsync(() => { UpdateProgress(animate: false); UpdateVolumeUi(); }, DispatcherPriority.Loaded);

        foreach (var view in new FrameworkElement[] { PlayerView, ToolsView, MenuView })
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

        double dir = enter == PlayerView ? -1 : 1;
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
            if (_view != leave) leave.Visibility = Visibility.Collapsed; // salvo que ya se haya vuelto atrás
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

    // ───────── Menú de la burbuja (temporizador y cronómetro) ─────────

    private const double BubbleMenuW = 250;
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

    /// <summary>El menú cuelga de la burbuja sin salirse de la ventana.</summary>
    private void PlaceBubbleMenu(bool beside)
    {
        double sc = S.Scale, gap = 8, bw = TimerBubble.Width;
        BubbleMenuZoom.ScaleX = BubbleMenuZoom.ScaleY = sc;
        double top = 6 + (CompactH + 6) * sc;
        double side = Math.Max(0, 12 + ((beside ? CompactW + gap : 0) + bw - BubbleMenuW) * sc);
        // Centrada: el borde derecho del menú coincide con el de la burbuja
        double shift = beside ? (CompactW / 2 + gap + bw - BubbleMenuW / 2) * sc : 0;
        BubbleMenu.HorizontalAlignment = TimerBubble.HorizontalAlignment;
        BubbleMenu.Margin = S.Position switch
        {
            "Left" => new Thickness(side, top, 0, 0),
            "Right" => new Thickness(0, top, side, 0),
            _ => new Thickness(2 * shift, top, 0, 0),
        };
    }

    private void UpdateBubbleMenu()
    {
        bool timing = _timerEnd != null;
        MenuTimerRow.Visibility = timing ? Visibility.Visible : Visibility.Collapsed;
        MenuChronoRow.Visibility = ChronoActive ? Visibility.Visible : Visibility.Collapsed;
        MenuSeparator.Visibility = timing && ChronoActive ? Visibility.Visible : Visibility.Collapsed;
        if (timing) MenuTimerText.Text = FormatTimer(_timerEnd!.Value - DateTime.Now);
        MenuChronoText.Text = FormatChrono(_chrono.Elapsed);
        MenuChronoIcon.Data = (Geometry)FindResource(_chrono.IsRunning ? "PauseGeo" : "PlayGeo");
        MenuChronoToggle.ToolTip = _chrono.IsRunning ? "Pausar" : "Seguir";
    }

    private void BubbleArea_MouseEnter(object sender, MouseEventArgs e) => _bubbleMenuLeave?.Stop();

    /// <summary>La isla nunca toma el foco, así que el menú se cierra al alejar el ratón.</summary>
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

    private void Tools_Click(object sender, RoutedEventArgs e)
    {
        SetLyricsOpen(false);
        _customOpen = false;
        ShowTools(true);
    }

    private void ToolsBack_Click(object sender, RoutedEventArgs e) => ShowTools(false);

    private void ToolsSettings_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void Tuck_Click(object sender, RoutedEventArgs e)
    {
        SetLyricsOpen(false);
        _collapseTimer.Stop();
        _peekTimer.Stop();
        _mouseOver = false;
        SetExpanded(false);
        _tuckedByUser = true;
        SetTucked(true);
    }

    private void UpdateTools()
    {
        bool timing = _timerEnd != null;
        if (timing) _customOpen = false;
        TimerChoices.Visibility = timing ? Visibility.Collapsed : Visibility.Visible;
        TimerPickerView.Visibility = _customOpen ? Visibility.Visible : Visibility.Collapsed;
        ToolsMain.Visibility = _customOpen ? Visibility.Collapsed : Visibility.Visible;
        TimerActive.Visibility = timing ? Visibility.Visible : Visibility.Collapsed;
        if (timing) ToolsTimerText.Text = FormatTimer(_timerEnd!.Value - DateTime.Now);

        var t = _chrono.Elapsed;
        ChronoText.Text = $"{FormatChrono(t)},{t.Milliseconds / 100}";
        ChronoStartBtn.Content = _chrono.IsRunning ? "Pausar" : ChronoActive ? "Seguir" : "Iniciar";
    }

    private static string FormatChrono(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    private void TimerChoice_Click(object sender, RoutedEventArgs e)
    {
        StartTimer(TimeSpan.FromMinutes(int.Parse((string)((Button)sender).Tag)), announce: false);
        UpdateTools();
    }

    // Duración personalizada: la isla no toma el teclado, así que se elige girando tres ruedas
    private bool _customOpen, _wheelsReady;

    private TimeSpan CustomDuration => new(HoursWheel.Value, MinutesWheel.Value, SecondsWheel.Value);

    private void TimerCustomOpen_Click(object sender, RoutedEventArgs e)
    {
        if (!_wheelsReady) // la primera vez propone 15 minutos; luego recuerda lo último
        {
            _wheelsReady = true;
            MinutesWheel.Value = 15;
        }
        _customOpen = true;
        UpdateTools();
    }

    private void TimerCustomClose_Click(object sender, RoutedEventArgs e)
    {
        _customOpen = false;
        UpdateTools();
    }

    private void TimerWheel_ValueChanged(object? sender, EventArgs e) =>
        TimerCustomStartBtn.IsEnabled = HoursWheel?.Value + MinutesWheel?.Value + SecondsWheel?.Value > 0;

    /// <summary>La rueda del ratón entre columnas no debe cambiar el volumen.</summary>
    private void TimerPicker_MouseWheel(object sender, MouseWheelEventArgs e) => e.Handled = true;

    private void TimerCustomStart_Click(object sender, RoutedEventArgs e)
    {
        _customOpen = false;
        StartTimer(CustomDuration, announce: false);
        UpdateTools();
    }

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

    /// <summary>La burbuja muestra el temporizador; si no hay, el cronómetro.</summary>
    private void RefreshBubbleText()
    {
        bool timing = _timerEnd != null;
        string text = timing ? FormatTimer(_timerEnd!.Value - DateTime.Now) : FormatChrono(_chrono.Elapsed);
        if (TimerText.Text != text) TimerText.Text = text;
        var color = timing ? Orange : Colors.White;
        if (((SolidColorBrush)TimerText.Foreground).Color != color)
            TimerText.Foreground = BubbleGlyph.Foreground = new SolidColorBrush(color);
        if (_bubbleMenuOpen) UpdateBubbleMenu();
    }
}
