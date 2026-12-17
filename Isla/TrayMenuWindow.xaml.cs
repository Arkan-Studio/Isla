using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WF = System.Windows.Forms;

namespace Isla;

public partial class TrayMenuWindow : Window
{
    private readonly Action _onShowPill;
    private readonly Action _onOpenSettings;
    private readonly Action<TimeSpan> _onStartTimer;
    private readonly Action _onCancelTimer;
    private readonly Action _onQuit;
    private bool _closing;

    public TrayMenuWindow(
        bool timerRunning,
        Action onShowPill,
        Action onOpenSettings,
        Action<TimeSpan> onStartTimer,
        Action onCancelTimer,
        Action onQuit)
    {
        _onShowPill = onShowPill;
        _onOpenSettings = onOpenSettings;
        _onStartTimer = onStartTimer;
        _onCancelTimer = onCancelTimer;
        _onQuit = onQuit;

        InitializeComponent();

        ShowPillText.Text = Loc.T("Mostrar la píldora", "Show the pill");
        SettingsText.Text = Loc.T("Ajustes…", "Settings…");
        TimerTitleText.Text = Loc.T("Temporizador", "Timer");
        CancelTimerBtn.Content = Loc.T("Cancelar", "Cancel");
        CancelTimerBtn.Visibility = timerRunning ? Visibility.Visible : Visibility.Collapsed;
        QuitText.Text = Loc.T("Salir", "Quit");
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        PositionNearCursor();
        Activate();
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
        CardY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(7, 0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
    }

    private void PositionNearCursor()
    {
        var cursor = WF.Control.MousePosition;
        var screen = WF.Screen.FromPoint(cursor);
        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        double cx = cursor.X / dpiX;
        double cy = cursor.Y / dpiY;
        var wa = screen.WorkingArea;
        double waLeft = wa.Left / dpiX;
        double waTop = wa.Top / dpiY;
        double waRight = wa.Right / dpiX;
        double waBottom = wa.Bottom / dpiY;

        double w = ActualWidth;
        double h = ActualHeight;

        double left = cx - w / 2.0;
        double top = cy - h - 8;
        if (top < waTop) top = cy + 8;

        left = Math.Clamp(left, waLeft + 4, waRight - w - 4);
        top = Math.Clamp(top, waTop + 4, waBottom - h - 4);

        Left = left;
        Top = top;
    }

    private void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        try { Close(); } catch { }
    }

    private void Window_Deactivated(object? sender, EventArgs e) => Dismiss();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Dismiss();
        }
    }

    private void ShowPill_Click(object sender, RoutedEventArgs e) { Dismiss(); _onShowPill(); }
    private void Settings_Click(object sender, RoutedEventArgs e) { Dismiss(); _onOpenSettings(); }

    private void TimerPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && int.TryParse(b.Tag?.ToString(), out int min))
        {
            Dismiss();
            _onStartTimer(TimeSpan.FromMinutes(min));
        }
    }

    private void CancelTimer_Click(object sender, RoutedEventArgs e) { Dismiss(); _onCancelTimer(); }

    private void Quit_Click(object sender, RoutedEventArgs e) { Dismiss(); _onQuit(); }
}
