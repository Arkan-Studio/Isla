using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Isla;

public partial class MainWindow
{
    private readonly List<string> _history = new();
    private long _lastSkipAnimation = -10000;
    private DispatcherTimer? _restartConfirm;
    private string _restartKey = "";
    private bool _lastSkipWasRestart;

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
        _wentBackAt = back ? now : -10000;
    }

    private void ConfirmRestart()
    {
        if (_restartConfirm == null)
        {
            _restartConfirm = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _restartConfirm.Tick += async (_, _) =>
            {
                _restartConfirm.Stop();
                var s = _session;
                if (s == null) return;
                try
                {
                    var p = await s.TryGetMediaPropertiesAsync();
                    if (!ReferenceEquals(s, _session) || p == null) return;
                    var (artist, _) = SplitArtist(p);
                    if (p.Title + "|" + artist == _restartKey && _restartKey == _trackKey)
                        AnimateSkip(restart: true);
                }
                catch (Exception error)
                {
                    Log.Error("Medios: confirmar vuelta al inicio", error);
                }
            };
        }
        _restartKey = _trackKey;
        _restartConfirm.Stop();
        _restartConfirm.Start();
    }

    private void AnimateSkip(bool restart)
    {
        if (!_shown || _expanded || _tucked || _noticeActive || _volumeMiniTimer.IsEnabled) return;
        long now = Environment.TickCount64;
        if (now - _lastSkipAnimation < 900 && (restart || !_lastSkipWasRestart)) return;
        _lastSkipAnimation = now;
        _lastSkipWasRestart = restart;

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
