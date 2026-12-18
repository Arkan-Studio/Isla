using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Isla;

public sealed class LyricText : FrameworkElement
{
    private readonly string _text;
    private readonly Typeface _typeface;
    private readonly double _size;
    private Geometry? _geometry;
    private double _builtWidth = double.NaN;
    private Size _textSize;

    private readonly LyricLine? _line;
    private readonly List<(int Start, int Length)> _ranges = new();
    private readonly List<Rect> _wordRects = new();
    private readonly Dictionary<int, Geometry> _wordShapes = new();
    private TimeSpan? _sung;
    private double _fill;
    private ulong _wordStates;

    // La palabra que se canta va en su propia capa: así cada cuadro repinta solo esa palabra.
    private readonly DrawingVisual _activeLayer = new();

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _activeLayer;

    private Color _cachedColor;
    private SolidColorBrush _colorBrush = Brushes.White;
    private SolidColorBrush _highlightBrush = Brushes.White;

    public bool Fills => _line != null;
    public bool Lift { get; init; }

    private Color _highlight = Colors.White;

    public Color Highlight
    {
        get => _highlight;
        set
        {
            if (_highlight == value) return;
            _highlight = value;
            var b = new SolidColorBrush(value);
            b.Freeze();
            _highlightBrush = b;
            InvalidateVisual();
        }
    }

    public double SungX(TimeSpan position)
    {
        double x = 0;
        if (_line?.Words is not { } words) return x;
        for (int i = 0; i < words.Count && i < _wordRects.Count; i++)
        {
            double p = Part(position, words[i].Start, words[i].End);
            if (p > 0 && !_wordRects[i].IsEmpty) x = _wordRects[i].Left + p * _wordRects[i].Width;
        }
        return x;
    }

    public LyricText(string text, FontFamily family, FontWeight weight, double size, Color color, LyricLine? timed = null)
    {
        if (timed is { Words: { } words })
        {
            var joined = new StringBuilder();
            foreach (var w in words)
            {
                string part = joined.Length == 0 ? w.Text.TrimStart() : w.Text;
                _ranges.Add((joined.Length, part.TrimEnd().Length));
                joined.Append(part);
            }
            text = joined.ToString().TrimEnd();
            _line = timed;
        }
        else if (timed is { Gap: true }) _line = timed;
        _text = text;
        _typeface = new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal);
        _size = size;
        Color = color;
        _target = color;
        AddVisualChild(_activeLayer);
    }

    private Color _target;

    public void FadeTo(Color color, TimeSpan duration)
    {
        if (_target == color) return;
        _target = color;
        BeginAnimation(ColorProperty, new ColorAnimation(color, duration));
    }

    public void Sing(TimeSpan position)
    {
        if (_line == null) return;
        double fill = FillAt(position);
        if (_sung != null && Math.Abs(fill - _fill) < 0.004) return;
        bool wasSung = _sung != null;
        _sung = position;
        _fill = fill;
        ulong states = StatesAt(position);
        bool sameWords = wasSung && _line.Words != null && states == _wordStates;
        _wordStates = states;
        if (sameWords) DrawActiveLayer();
        else InvalidateVisual();
    }

    public void StopSinging(Color dim, TimeSpan duration)
    {
        if (_sung == null) { FadeTo(dim, duration); return; }
        _sung = null;
        _target = dim;
        BeginAnimation(ColorProperty, new ColorAnimation(Colors.White, dim, duration));
        InvalidateVisual();
    }

    private static double Part(TimeSpan pos, TimeSpan from, TimeSpan to) =>
        to <= from ? (pos >= from ? 1 : 0) : Math.Clamp((pos - from) / (to - from), 0, 1);

    private ulong StatesAt(TimeSpan pos)
    {
        ulong states = 1;
        if (_line?.Words is { } words)
            foreach (var w in words)
            {
                double p = Part(pos, w.Start, w.End);
                states = states * 3 + (p <= 0 ? 0ul : p >= 1 ? 1ul : 2ul);
            }
        return states;
    }

    private double FillAt(TimeSpan pos) => _line!.Words is { } words
        ? words.Sum(w => Part(pos, w.Start, w.End))
        : Part(pos, _line.Time, _line.End);

    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(Color), typeof(LyricText),
        new FrameworkPropertyMetadata(Colors.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public Color Color
    {
        get => (Color)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    private void Build(double maxWidth)
    {
        if (_geometry != null && _builtWidth.Equals(maxWidth)) return;
        var ft = new FormattedText(_text.Length == 0 ? " " : _text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            _typeface, _size, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (!double.IsInfinity(maxWidth) && maxWidth > 0) ft.MaxTextWidth = maxWidth;
        _geometry = ft.BuildGeometry(new Point(0, 0));
        _geometry.Freeze();
        _wordRects.Clear();
        _wordShapes.Clear();
        foreach (var (start, length) in _ranges)
        {
            var r = length > 0 && ft.BuildHighlightGeometry(new Point(0, 0), start, length) is { } g ? g.Bounds : Rect.Empty;
            _wordRects.Add(r);
        }
        _textSize = new Size(Math.Min(ft.WidthIncludingTrailingWhitespace, double.IsInfinity(maxWidth) ? double.MaxValue : maxWidth), ft.Height);
        _builtWidth = maxWidth;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Build(availableSize.Width);
        return _line is { Gap: true } ? new Size(Math.Min(_size * 2.2, availableSize.Width), _textSize.Height) : _textSize;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        _geometry = null;
        InvalidateMeasure();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_geometry == null) return;
        DrawStill(dc);
        DrawActiveLayer();
    }

    private void DrawActiveLayer()
    {
        using var dc = _activeLayer.RenderOpen();
        if (_geometry == null || _sung is not { } pos || _line?.Words is not { } words) return;
        for (int i = 0; i < words.Count && i < _wordRects.Count; i++)
        {
            double p = Part(pos, words[i].Start, words[i].End);
            if (p > 0 && p < 1 && !_wordRects[i].IsEmpty) DrawActiveWord(dc, WordShape(i), _wordRects[i], p, Lift, _colorBrush);
        }
    }

    private void DrawStill(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var c = Color;
        if (c != _cachedColor)
        {
            _cachedColor = c;
            var b = new SolidColorBrush(c);
            b.Freeze();
            _colorBrush = b;
        }
        var brush = _colorBrush;
        if (_line is { Gap: true }) { DrawDots(dc, brush); return; }
        bool apart = Lift && _sung != null && _line?.Words != null;
        if (!apart) dc.DrawGeometry(brush, null, _geometry);
        if (_sung is not { } pos || _line?.Words is not { } words) return;

        // Las palabras quietas y vecinas se dibujan juntas: cada dibujo rasteriza la frase entera.
        var run = Rect.Empty;
        bool runSung = false;
        for (int i = 0; i < words.Count && i < _wordRects.Count; i++)
        {
            double p = Part(pos, words[i].Start, words[i].End);
            var rect = _wordRects[i];
            if (rect.IsEmpty) continue;
            if (p > 0 && p < 1)
            {
                DrawRun(dc, run, runSung, apart, brush);
                run = Rect.Empty;
                continue;
            }
            bool sung = p >= 1;
            if (!run.IsEmpty && sung == runSung && Adjoins(run, rect)) { run.Union(rect); continue; }
            DrawRun(dc, run, runSung, apart, brush);
            run = rect;
            runSung = sung;
        }
        DrawRun(dc, run, runSung, apart, brush);
    }

    private bool Adjoins(Rect run, Rect next)
    {
        if (Math.Abs(run.Top - next.Top) > 0.5) return false;
        double gap = next.Left >= run.Left ? next.Left - run.Right : run.Left - next.Right;
        return gap > -1 && gap < _size * 0.5;
    }

    private void DrawRun(DrawingContext dc, Rect rect, bool sung, bool apart, Brush dim)
    {
        if (rect.IsEmpty) return;
        if (apart) DrawClipped(dc, _geometry!, dim, new Rect(rect.X, rect.Y - 3, rect.Width, rect.Height + 6));
        if (sung) DrawClipped(dc, _geometry!, _highlightBrush, rect);
    }

    private void DrawActiveWord(DrawingContext dc, Geometry shape, Rect rect, double p, bool apart, Brush dim)
    {
        if (apart)
        {
            var hop = new TranslateTransform(0, -Math.Sin(p * Math.PI) * 2.5);
            hop.Freeze();
            dc.PushTransform(hop);
            DrawClipped(dc, shape, dim, new Rect(rect.X, rect.Y - 3, rect.Width, rect.Height + 6));
        }
        double edge = p * 1.3;
        var paint = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(rect.Left, 0),
            EndPoint = new Point(rect.Right, 0),
        };
        paint.GradientStops.Add(new GradientStop(_highlight, edge - 0.3));
        paint.GradientStops.Add(new GradientStop(Color.FromArgb(0, _highlight.R, _highlight.G, _highlight.B), edge));
        paint.Freeze();
        DrawClipped(dc, shape, paint, rect);
        if (apart) dc.Pop();
    }

    // Solo las letras que tocan la palabra, con su trazo original.
    private Geometry WordShape(int index)
    {
        if (_wordShapes.TryGetValue(index, out var known)) return known;
        var area = _wordRects[index];
        area.Inflate(1, 4);
        var shape = Only(_geometry!, area, Matrix.Identity) ?? Geometry.Empty;
        if (shape.CanFreeze) shape.Freeze();
        return _wordShapes[index] = shape;
    }

    private static Geometry? Only(Geometry source, Rect area, Matrix outer)
    {
        var bounds = source.Bounds;
        if (bounds.IsEmpty) return null;
        bounds.Transform(outer);
        if (!bounds.IntersectsWith(area)) return null;
        if (source is not GeometryGroup group) return source;

        var inner = (group.Transform?.Value ?? Matrix.Identity) * outer;
        var kept = new GeometryGroup { FillRule = group.FillRule, Transform = group.Transform };
        foreach (var child in group.Children)
            if (Only(child, area, inner) is { } part) kept.Children.Add(part);
        return kept.Children.Count == 0 ? null : kept;
    }

    private static void DrawClipped(DrawingContext dc, Geometry shape, Brush paint, Rect area)
    {
        var clip = new RectangleGeometry(area);
        clip.Freeze();
        dc.PushClip(clip);
        dc.DrawGeometry(paint, null, shape);
        dc.Pop();
    }

    private void DrawDots(DrawingContext dc, Brush dim)
    {
        double radius = _size * 0.24, step = _size * 0.82, y = RenderSize.Height / 2;
        double done = _sung is { } pos ? Part(pos, _line!.Time, _line.End) * 3 : 0;
        for (int i = 0; i < 3; i++)
        {
            var center = new Point(radius + i * step, y);
            dc.DrawEllipse(dim, null, center, radius, radius);
            double p = Math.Clamp(done - i, 0, 1);
            if (p <= 0) continue;
            dc.PushOpacity(p);
            dc.DrawEllipse(_highlightBrush, null, center, radius, radius);
            dc.Pop();
        }
    }
}
