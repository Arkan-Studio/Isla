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
}
