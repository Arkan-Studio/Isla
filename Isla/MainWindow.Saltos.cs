using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Isla;

public partial class MainWindow
{
    // ───────────────────────── Cambio de canción en la píldora cerrada ─────────────────────────

    private readonly List<string> _history = new(); // canciones dejadas atrás, la última al final
    private long _lastSkipAnimation = -10000;
    private DispatcherTimer? _restartConfirm;
    private string _restartKey = "";

    private void NoteDirection(string newKey)
    {
        long now = Environment.TickCount64;
        bool back = now - _wentBackAt < 1500;
        if (_history.Count > 0 && _history[^1] == newKey)
        {
            back = true;
            _history.RemoveAt(_history.Count - 1);
        }
        else if (!back)
        {
            _history.Add(_trackKey);
            if (_history.Count > 30) _history.RemoveAt(0);
        }
        _wentBackAt = back ? now : -10000; // los textos se deslizan hacia el mismo lado
    }

    /// <summary>
    /// Al cambiar de canción la posición también cae a cero: se espera un momento y, si la canción
    /// sigue siendo la misma, es que se volvió al inicio.
    /// </summary>
    private void ConfirmRestart()
    {
        if (_restartConfirm == null)
        {
            _restartConfirm = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _restartConfirm.Tick += (_, _) =>
            {
                _restartConfirm.Stop();
                if (_restartKey == _trackKey) AnimateSkip(restart: true);
            };
        }
        _restartKey = _trackKey;
        _restartConfirm.Stop();
        _restartConfirm.Start();
    }

    /// <summary>
    /// La píldora da un empujón hacia donde se va y la carátula entra girando; al volver al inicio,
    /// la carátula da una vuelta completa hacia atrás. Abierta tiene sus propias animaciones.
    /// </summary>
    private void AnimateSkip(bool restart)
    {
        if (!_shown || _expanded || _tucked || _noticeActive || _volumeMiniTimer.IsEnabled) return;
        long now = Environment.TickCount64;
        if (now - _lastSkipAnimation < 900) return; // algunas apps mandan el título y el artista por separado
        _lastSkipAnimation = now;

        double dir = restart || now - _wentBackAt < 1500 ? -1 : 1;

        var push = new DoubleAnimationUsingKeyFrames();
        push.KeyFrames.Add(new EasingDoubleKeyFrame(16 * dir, TimeSpan.FromMilliseconds(150),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        push.KeyFrames.Add(new EasingDoubleKeyFrame(0, TimeSpan.FromMilliseconds(600),
            new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.9 }));
        IslandSlide.BeginAnimation(TranslateTransform.XProperty, push);

        var stretch = new DoubleAnimationUsingKeyFrames();
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1.07, TimeSpan.FromMilliseconds(160),
            new SineEase { EasingMode = EasingMode.EaseInOut }));
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1, TimeSpan.FromMilliseconds(560),
            new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 }));
        IslandScale.BeginAnimation(ScaleTransform.ScaleXProperty, stretch);

        // La carátula: transformaciones propias, para no pisar el encogido de la pausa
        if (ArtSmallSlot.RenderTransform is not TransformGroup group || group.IsFrozen)
        {
            group = new TransformGroup();
            group.Children.Add(new ScaleTransform());
            group.Children.Add(new RotateTransform());
            ArtSmallSlot.RenderTransformOrigin = new Point(0.5, 0.5);
            ArtSmallSlot.RenderTransform = group;
        }
        var duration = TimeSpan.FromMilliseconds(restart ? 650 : 520);
        var turn = new DoubleAnimation(restart ? 360 : -35 * dir, 0, duration)
        {
            EasingFunction = restart
                ? new CubicEase { EasingMode = EasingMode.EaseInOut }
                : new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 },
            FillBehavior = FillBehavior.Stop
        };
        group.Children[1].BeginAnimation(RotateTransform.AngleProperty, turn);
        var grow = new DoubleAnimation(0.55, 1, duration)
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 }
        };
        group.Children[0].BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        group.Children[0].BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }
}
