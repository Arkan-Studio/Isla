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
    // ───────────────────────── Esconder al ras del borde ─────────────────────────

    private bool ShouldTuck()
    {
        if (!_shown || _expanded || _lyricsOpen || _noticeActive || _volumeMiniTimer.IsEnabled) return false;
        if (_tuckedByUser) return true; // guardada con el botón: vuelve al borde tras mostrar volumen o avisos
        if (_mouseOver || _bubbleMenuOpen) return false;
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
        if (tuck) SetBubbleMenu(false);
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

    private bool _tuckedByUser; // se guardó con el botón: solo baja haciendo clic en el asa

    private void RevealZone_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!_tuckedByUser) SetTucked(false);
    }

    private void RevealZone_Click(object sender, MouseButtonEventArgs e)
    {
        _tuckedByUser = false;
        SetTucked(false);
        e.Handled = true;
    }

    // ───────────────────────── Avisos ─────────────────────────

    /// <summary>
    /// La isla se alarga un momento para mostrar un aviso (aunque no haya música).
    /// Si está desplegada y en uso, crece un poco y le hace sitio arriba sin cerrarse.
    /// glyph = icono de Segoe; battery = porcentaje para dibujar la pila (o -1).
    /// </summary>
    private void ShowNotice(string glyph, int battery, bool charging, Color color, string title, string value, double seconds)
    {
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
        if (_volumeMiniTimer.IsEnabled) CancelVolumePill();
        // Abierta sin nadie usándola (asomo por cambio de canción): se cierra y muestra el aviso
        if (_expanded && !_mouseOver && !_lyricsOpen && !MenuOpen) { _peekTimer.Stop(); SetExpanded(false); }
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

    /// <summary>Cerrada, el aviso ocupa toda la píldora; abierta, es una tarjeta sobre el contenido.</summary>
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

    /// <summary>Abierta: baja el contenido y alarga la píldora mientras haya aviso, y luego lo devuelve.</summary>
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

    internal void StartTimer(TimeSpan duration, bool announce = true)
    {
        _timerEnd = DateTime.Now + duration;
        _timerTick.Start();
        OnTimerTick();
        if (announce) ShowNotice("\uE916", -1, false, Orange, "Temporizador", FormatTimer(duration), 2.5);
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
            PlayAlarm();
            ShowNotice("\uE916", -1, false, Orange, "Tiempo cumplido", "0:00", 8);
            return;
        }
        UpdateTools();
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
        RefreshBubbleText();
        bool visible = (_timerEnd != null || ChronoActive) && !_fullscreen && !_expanded && !_noticeActive && !_volumeMiniTimer.IsEnabled;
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

        PlaceBubbleMenu(beside);
        if (!visible) SetBubbleMenu(false);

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
        SetBubbleMenu(!_bubbleMenuOpen);
    }
}
