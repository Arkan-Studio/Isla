using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Isla;

public partial class MainWindow
{
    private const double LyricSideView = 214;
    private const double LyricSideSize = 15;

    private bool _lyricsSide
    {
        get => S.LyricsSide;
        set
        {
            if (S.LyricsSide == value) return;
            S.LyricsSide = value;
            Settings.Write();
        }
    }

    private bool _lyricSideShown;
    private LyricText? _sideText;
    private LyricsResult? _sideSource;
    private int _sideLine = -2, _sideChunk;
    private readonly List<LyricLine> _sideChunks = new();
    private double _sideX;
    private long _lastSideTick;

    private bool LyricSideReady => _lyricsSide && _hasMedia && _lyrics is { Synced: true } && _lyricsKey == _trackKey;

    private void UpdateLyricSide()
    {
        bool visible = LyricSideReady && _compactPlaying == true && _shown && !Idle && !_fullscreen && !_expanded && !_tucked &&
                       !_noticeActive && !_volumeMiniTimer.IsEnabled && !HeaderBusy;

        SetIslandShift(visible && S.Position == "Center" ? -PairShift : 0);
        double sc = S.Scale, off = (CompactW + 8) * sc;
        LyricSideZoom.ScaleX = LyricSideZoom.ScaleY = sc;
        LyricSide.HorizontalAlignment = Island.HorizontalAlignment;
        LyricSide.Margin = S.Position switch
        {
            "Left" => new Thickness(12 + off, 6, 0, 0),
            "Right" => new Thickness(0, 6, 12 + off, 0),
            _ => new Thickness(off, 6, 0, 0),
        };

        if (visible)
        {
            LyricSide.Visibility = Visibility.Visible;
            UpdateLyricSideLine();
        }
        if (visible == _lyricSideShown) return;
        _lyricSideShown = visible;
        LyricSide.IsHitTestVisible = visible;
        RefitSettings();
        if (visible)
        {
            Fade(LyricSide, 1, 260, 160);
        }
        else
        {
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            fade.Completed += (_, _) => { if (!_lyricSideShown) LyricSide.Visibility = Visibility.Collapsed; };
            LyricSide.BeginAnimation(OpacityProperty, fade);
        }
    }

    private double PairShift => (CompactW + 8) / 2 * S.Scale;

    private double _islandShift;

    private void SetIslandShift(double x)
    {
        if (x == _islandShift) return;
        _islandShift = x;
        IslandShift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(x, TimeSpan.FromMilliseconds(360)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private bool CursorOnShiftedPill()
    {
        if (!_expanded || !_lyricsSide || S.Position != "Center") return false;
        var cursor = System.Windows.Forms.Cursor.Position;
        var p = PointFromScreen(new Point(cursor.X, cursor.Y));
        double center = ActualWidth / 2 - PairShift, half = CompactW / 2 * S.Scale;
        return p.X >= center - half && p.X <= center + half && p.Y >= 0 && p.Y <= 6 + CompactH * S.Scale;
    }

    private void UpdateLyricSideLine()
    {
        if (_lyrics is not { Synced: true } lyrics) return;

        var pos = LyricsPosition();
        var lines = lyrics.Lines;
        int idx = -1;
        for (int i = 0; i < lines.Count && lines[i].Time <= pos; i++) idx = i;

        bool newLine = idx != _sideLine || !ReferenceEquals(_sideSource, lyrics);
        if (newLine)
        {
            _sideSource = lyrics;
            _sideLine = idx;
            SplitSideLine(lyrics, Math.Max(idx, 0));
        }

        int chunk = 0;
        while (chunk + 1 < _sideChunks.Count && _sideChunks[chunk + 1].Words![0].Start <= pos) chunk++;
        bool entering = newLine || chunk != _sideChunk;
        if (entering)
        {
            _sideChunk = chunk;
            ShowSideLine(_sideChunks[chunk]);
        }

        if (_sideText is not { } text) return;
        text.Highlight = Readable(WaveColor());
        text.Sing(pos);

        double target = text.DesiredSize.Width <= LyricSideView
            ? (LyricSideView - text.DesiredSize.Width) / 2
            : -Math.Clamp(text.SungX(pos) - LyricSideView * 0.5, 0, text.DesiredSize.Width - LyricSideView);
        long now = Stopwatch.GetTimestamp();
        double dt = _lastSideTick == 0 ? 1.0 / 60.0 : Math.Clamp((double)(now - _lastSideTick) / Stopwatch.Frequency, 0.001, 0.1);
        _lastSideTick = now;
        double alpha = 1.0 - Math.Exp(-dt * 8.0);
        _sideX = entering || Math.Abs(target - _sideX) < 0.05 ? target : _sideX + (target - _sideX) * alpha;
        ((TranslateTransform)((TransformGroup)text.RenderTransform).Children[0]).X = _sideX;
    }

    private void ShowSideLine(LyricLine line)
    {
        var dur = TimeSpan.FromMilliseconds(320);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        if (_sideText is { } old)
        {
            var slideOld = (TranslateTransform)((TransformGroup)old.RenderTransform).Children[1];
            slideOld.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-24, dur) { EasingFunction = ease });
            var gone = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
            gone.Completed += (_, _) => LyricSideHost.Children.Remove(old);
            old.BeginAnimation(OpacityProperty, gone);
        }

        var text = new LyricText(
            string.IsNullOrWhiteSpace(line.Text) ? "♪" : line.Text,
            (FontFamily)FindResource("SFBold"), FontWeights.Bold, LyricSideSize, LyricDim, line)
        { Lift = true };

        var slide = new TranslateTransform();
        text.RenderTransform = new TransformGroup { Children = { new TranslateTransform(), slide } };
        LyricSideHost.Children.Add(text);
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetTop(text, SnapY((CompactH - text.DesiredSize.Height) / 2));

        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(24, 0, dur) { EasingFunction = ease });
        text.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur));
        _sideText = text;
    }

    private void SplitSideLine(LyricsResult lyrics, int idx)
    {
        _sideChunks.Clear();
        var line = lyrics.Lines[idx];
        if (line.Gap) { _sideChunks.Add(line); return; }
        line = WithWords(lyrics, idx);
        if (line.Words!.Count == 0) { _sideChunks.Add(line); return; }

        var units = new List<List<LyricWord>>();
        bool open = false;
        foreach (var word in line.Words!)
        {
            if (!open) units.Add(new List<LyricWord>());
            units[^1].Add(word);
            open = !word.Text.EndsWith(' ');
        }

        var typeface = new Typeface((FontFamily)FindResource("SFBold"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var widths = units.Select(u => new FormattedText(string.Concat(u.Select(w => w.Text)), CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, typeface, LyricSideSize, Brushes.White, dip).WidthIncludingTrailingWhitespace).ToList();

        double total = widths.Sum();
        double target = total / Math.Max(1, Math.Ceiling(total / LyricSideView));
        var words = new List<LyricWord>();
        double width = 0;
        for (int i = 0; i < units.Count; i++)
        {
            if (words.Count > 0 && total > LyricSideView &&
                (width + widths[i] > LyricSideView || width + widths[i] / 2 > target))
            {
                Add();
                words = new List<LyricWord>();
                width = 0;
            }
            words.AddRange(units[i]);
            width += widths[i];
        }
        if (words.Count > 0 || _sideChunks.Count == 0) Add();

        void Add() => _sideChunks.Add(line with { Words = words });
    }

    private static Color Readable(Color c)
    {
        double light = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
        const double min = 0.46;
        if (light >= min) return c;
        double mix = (min - light) / (1 - light);
        byte Lift(byte v) => (byte)Math.Round(v + (255 - v) * mix);
        return Color.FromRgb(Lift(c.R), Lift(c.G), Lift(c.B));
    }

    private static LyricLine WithWords(LyricsResult lyrics, int idx)
    {
        var line = lyrics.Lines[idx];
        if (line.Words != null) return line;

        var parts = line.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) parts = new[] { "♪" };
        int letters = parts.Sum(p => p.Length + 1);

        double seconds = 1.2 + letters * 0.11;
        if (idx + 1 < lyrics.Lines.Count)
            seconds = Math.Min(seconds, (lyrics.Lines[idx + 1].Time - line.Time).TotalSeconds * 0.92);

        var words = new List<LyricWord>();
        var start = line.Time;
        foreach (var part in parts)
        {
            var end = start + TimeSpan.FromSeconds(seconds * (part.Length + 1) / letters);
            words.Add(new LyricWord(start, end, part + " "));
            start = end;
        }
        return line with { Words = words };
    }

    private void LyricSide_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        SetLyricsOpen(true);
    }

    private void LyricSideClose_Click(object sender, RoutedEventArgs e)
    {
        _lyricsSide = false;
        UpdateBubble();
        FitWindow();
    }

    private void FitWindow()
    {
        double width = (_lyricsOpen ? WindowLyricsW : _lyricsSide ? WindowSideW : WindowW) * S.Scale;
        _shrinkTimer.Stop();
        if (width < Width) _shrinkTimer.Start();
        else if (width > Width) { Width = width; PlaceWindow(); }
    }
}
