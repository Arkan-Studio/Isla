using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Isla;

public partial class MainWindow
{
    private CancellationTokenSource? _lyricsCts;

    private void CancelLyricsLoad()
    {
        if (_lyricsCts == null) return;
        try { _lyricsCts.Cancel(); } catch { }
        _lyricsCts.Dispose();
        _lyricsCts = null;
    }

    private void Lyrics_Click(object sender, RoutedEventArgs e)
    {
        if (_lyricsOpen) _lyricsSide = false;
        SetLyricsOpen(!_lyricsOpen);
    }

    private void Collapse_Click(object sender, RoutedEventArgs e)
    {
        _lyricsSide = true;
        SetLyricsOpen(false);
        _mouseOver = false;
        SetExpanded(false);
    }

    private void SetLyricsOpen(bool open)
    {
        if (_lyricsOpen == open) return;
        _lyricsOpen = open;

        LyricsPane.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        LyricsBtn.Foreground = open ? ModeOn : LyricsBtnOffFg;
        LyricsDot.Visibility = open ? Visibility.Visible : Visibility.Hidden;

        FitWindow();

        if (open)
        {
            _peekTimer.Stop();
            _collapseTimer.Stop();
            SetExpanded(true, force: true);
            UpdateRenderLoop();
            _ = LoadLyricsAsync();
        }
        else
        {
            SetExpanded(_expanded, force: true);
            UpdateRenderLoop();
            if (!_mouseOver) { _collapseTimer.Stop(); _collapseTimer.Start(); }
        }
    }

    private async Task LoadLyricsAsync()
    {
        string key = _trackKey;
        if (key == _lyricsKey && _lyrics != null) { _activeLine = -2; return; }
        CancelLyricsLoad();
        var cts = _lyricsCts = new CancellationTokenSource();
        var ct = cts.Token;

        _lyricsKey = key;
        _lyrics = null;
        _scrollHoldUntil = 0;
        OffsetBox.Visibility = Visibility.Collapsed;
        _lyricBlocks.Clear();
        LyricsStack.Children.Clear();
        LyricsShift.BeginAnimation(TranslateTransform.YProperty, null);
        LyricsShift.Y = 0;
        _activeLine = -2;
        UpdateBubble();
        LyricsStatus.Text = Loc.T("Buscando letra…", "Searching lyrics…");
        LyricsRetryBtn.Visibility = Visibility.Collapsed;
        LyricsStatusBox.Visibility = Visibility.Visible;

        if (!LyricsService.IsStored(_title, _artist, _album))
        {
            try { await Task.Delay(700, ct); }
            catch (OperationCanceledException) { return; }
            if (ct.IsCancellationRequested || key != _trackKey || key != _lyricsKey) return;
            RefreshTimeline();
        }

        var result = await LyricsService.GetAsync(_title, _artist, _album, _duration.TotalSeconds, ct);
        if (ct.IsCancellationRequested || key != _trackKey) return;

        if (result == null)
        {
            LyricsStatus.Text = S.OnlineLyrics
                ? Loc.T("No encontré la letra de esta canción", "Lyrics not found for this track")
                : Loc.T("La búsqueda de letras está desactivada en Ajustes", "Lyrics search is turned off in Settings");
            LyricsRetryBtn.Visibility = S.OnlineLyrics ? Visibility.Visible : Visibility.Collapsed;
            _lyricsKey = "";
            return;
        }
        if (result.Instrumental || result.Lines.Count == 0)
        {
            LyricsStatus.Text = "♪  Instrumental  ♪";
            LyricsRetryBtn.Visibility = Visibility.Collapsed;
            return;
        }

        if (result.Synced)
            result = new LyricsResult { Lines = LyricsService.WithGaps(result.Lines), Synced = true };
        _lyrics = result;
        _lyricsByWord = result.Lines.Any(l => l.Words != null);
        _lyricBlocks.Clear();
        LyricsStack.Children.Clear();
        LyricsStatusBox.Visibility = Visibility.Collapsed;
        _trackOffset = TrackOffsets.Get(key);
        OffsetBox.Visibility = Visibility.Visible;
        OffsetControls.Visibility = result.Synced ? Visibility.Visible : Visibility.Collapsed;
        ShowTrackOffset();

        foreach (var line in result.Lines)
        {
            bool empty = string.IsNullOrWhiteSpace(line.Text);
            var tb = new LyricText(
                empty ? (result.Synced ? "♪" : "") : line.Text,
                (FontFamily)FindResource(result.Synced ? "SFBold" : "SFSemibold"),
                result.Synced ? FontWeights.Bold : FontWeights.SemiBold,
                result.Synced ? S.LyricsSize : S.LyricsSize - 1.5,
                result.Synced ? LyricDim : Color.FromArgb(0xD9, 255, 255, 255),
                result.Synced ? line : null)
            {
                Margin = new Thickness(0, result.Synced ? 4 : 2, 0, result.Synced ? 4 : 2),
            };
            if (result.Synced)
            {
                var t = line.Time;
                tb.Cursor = Cursors.Hand;
                tb.MouseLeftButtonUp += async (_, _) =>
                {
                    try { _scrollHoldUntil = 0; await SeekAsync(t); }
                    catch { }
                };
            }
            _lyricBlocks.Add(tb);
            LyricsStack.Children.Add(tb);
        }

        LyricsShift.Y = SnapY(result.Synced ? LyricsArea.ActualHeight * 0.4 : 10);
        UpdateBubble();
    }

    private void UpdateLyrics()
    {
        if (!_lyricsOpen || _lyrics == null || !_lyrics.Synced || _lyricBlocks.Count == 0) return;

        var pos = LyricsPosition();
        int idx = -1;
        var lines = _lyrics.Lines;
        for (int i = 0; i < lines.Count && lines[i].Time <= pos; i++) idx = i;
        if (idx != _activeLine)
        {
            for (int i = 0; i < _lyricBlocks.Count; i++)
            {
                var line = _lyricBlocks[i];
                if (i != idx) line.StopSinging(LyricDim, TimeSpan.FromMilliseconds(350));
                else if (line.Fills) { line.FadeTo(LyricDim, TimeSpan.FromMilliseconds(220)); line.Sing(pos); }
                else line.FadeTo(Colors.White, TimeSpan.FromMilliseconds(220));
            }
            _activeLine = idx;
            _needScroll = true;
        }

        if (!_needScroll || Environment.TickCount64 < _scrollHoldUntil) return;
        _needScroll = false;

        var target = _lyricBlocks[Math.Max(idx, 0)];

        LyricsStack.UpdateLayout();
        double top = target.TranslatePoint(new Point(0, 0), LyricsStack).Y;
        double y = SnapY(LyricsArea.ActualHeight * 0.4 - (top + target.ActualHeight / 2));
        ScrollLyricsTo(y);
    }

    private TimeSpan LyricsPosition() => CurrentPosition() + TimeSpan.FromSeconds(
        (_lyricsByWord ? S.WordLyricsOffset : S.LyricsOffset) + _trackOffset);

    private void SingActiveLine()
    {
        if (_lyrics is { Synced: true } && _activeLine >= 0 && _activeLine < _lyricBlocks.Count)
            _lyricBlocks[_activeLine].Sing(LyricsPosition());
    }

    private DispatcherTimer? _lyricsCopiedReset;

    private void LyricsRetry_Click(object sender, RoutedEventArgs e)
    {
        LyricsService.Forget(_title, _artist, _album);
        _lyricsKey = "";
        _ = LoadLyricsAsync();
    }

    private void LyricsCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_lyrics == null || _lyrics.Lines.Count == 0) return;
        string full = string.Join(Environment.NewLine,
            _lyrics.Lines.Where(l => !l.Gap && !string.IsNullOrWhiteSpace(l.Text)).Select(l => l.Text));
        if (string.IsNullOrWhiteSpace(full)) return;
        try { Clipboard.SetText(full); }
        catch (Exception error) { Log.Error("Letra: copiar", error); return; }

        LyricsCopyIcon.Data = (Geometry)FindResource("CheckGeo");
        if (_lyricsCopiedReset == null)
        {
            _lyricsCopiedReset = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _lyricsCopiedReset.Tick += (_, _) => { _lyricsCopiedReset.Stop(); LyricsCopyIcon.Data = (Geometry)FindResource("CopyGeo"); };
        }
        _lyricsCopiedReset.Stop();
        _lyricsCopiedReset.Start();
    }

    private void OffsetUp_Click(object sender, RoutedEventArgs e) => SetTrackOffset(_trackOffset + 0.1);
    private void OffsetDown_Click(object sender, RoutedEventArgs e) => SetTrackOffset(_trackOffset - 0.1);
    private void OffsetReset_Click(object sender, RoutedEventArgs e) => SetTrackOffset(0);

    private void SetTrackOffset(double seconds)
    {
        _trackOffset = Math.Round(Math.Clamp(seconds, -15, 15), 1);
        TrackOffsets.Set(_lyricsKey, _trackOffset);
        _scrollHoldUntil = 0;
        _activeLine = -2;
        ShowTrackOffset();
    }

    private void ShowTrackOffset() =>
        OffsetText.Text = (_trackOffset > 0 ? "+" : "") + _trackOffset.ToString("0.0") + "s";

    private void LyricsArea_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.HeightChanged) return;
        LyricsMask.EndPoint = new Point(0, e.NewSize.Height);
        _activeLine = -2;
    }

    private double SnapY(double y)
    {
        double s = VisualTreeHelper.GetDpi(this).DpiScaleY * S.Scale;
        return Math.Round(y * s) / s;
    }

    private void ScrollLyricsTo(double y)
    {
        var anim = new DoubleAnimation(y, TimeSpan.FromMilliseconds(500))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        anim.Completed += (_, _) =>
        {
            if (LyricsShift.HasAnimatedProperties && Math.Abs(LyricsShift.Y - y) > 0.01) return;
            LyricsShift.BeginAnimation(TranslateTransform.YProperty, null);
            LyricsShift.Y = y;
        };
        LyricsShift.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    private double? _lyricWheelTarget;

    private void Lyrics_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_lyricBlocks.Count == 0) return;
        double minY = Math.Min(0, LyricsArea.ActualHeight * 0.5 - LyricsStack.ActualHeight);
        double maxY = LyricsArea.ActualHeight * 0.4;
        double baseY = _lyricWheelTarget ?? LyricsShift.Y;
        double target = SnapY(Math.Clamp(baseY + e.Delta * 0.55, minY, maxY));
        _lyricWheelTarget = target;
        _scrollHoldUntil = Environment.TickCount64 + 4000;
        _needScroll = true;

        var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        anim.Completed += (_, _) =>
        {
            if (_lyricWheelTarget == target)
            {
                LyricsShift.BeginAnimation(TranslateTransform.YProperty, null);
                LyricsShift.Y = target;
                _lyricWheelTarget = null;
            }
        };
        LyricsShift.BeginAnimation(TranslateTransform.YProperty, anim);
    }
}
