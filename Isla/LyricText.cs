using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Isla;

/// <summary>
/// Una línea de letra dibujada como figura en vez de como texto. Windows "ajusta" cada letra
/// a la cuadrícula de píxeles (hinting) y con SF Pro a este tamaño deja un píxel suelto encima
/// de las letras redondas (e, n, o, d). Como figura se dibuja con su forma real, sin ese ajuste.
/// Con tiempos por palabra, la línea se va llenando de blanco a medida que se canta; en los
/// tramos sin voz se dibujan tres puntos que se llenan hasta que vuelve la letra.
/// </summary>
public sealed class LyricText : FrameworkElement
{
    private readonly string _text;
    private readonly Typeface _typeface;
    private readonly double _size;
    private Geometry? _geometry;
    private double _builtWidth = double.NaN;
    private Size _textSize;

    private readonly LyricLine? _line;                 // solo si la línea se llena (palabras o puntos)
    private readonly List<(int Start, int Length)> _ranges = new();
    private readonly List<Rect> _wordRects = new();
    private TimeSpan? _sung;                           // por dónde va el canto; null = sin relleno
    private double _fill;

    /// <summary>La línea tiene un avance propio: no se pinta entera de blanco al activarse.</summary>
    public bool Fills => _line != null;

    public LyricText(string text, FontFamily family, FontWeight weight, double size, Color color, LyricLine? timed = null)
    {
        if (timed is { Words: { } words })
        {
            // El texto se arma con las propias palabras para que las posiciones cuadren
            var joined = new System.Text.StringBuilder();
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
    }

    private Color _target; // color hacia el que va la línea (el actual puede estar a medio camino)

    /// <summary>
    /// Cambia el color con un desvanecido. Se compara con el color de destino y no con el que se ve
    /// ahora: si no, una línea que apenas empezaba a apagarse parecía "ya blanca", no se le pedía
    /// nada y terminaba en gris aunque fuera la que estaba sonando.
    /// </summary>
    public void FadeTo(Color color, TimeSpan duration)
    {
        if (_target == color) return;
        _target = color;
        BeginAnimation(ColorProperty, new ColorAnimation(color, duration));
    }

    /// <summary>Marca hasta dónde se ha cantado. Solo redibuja si el avance cambió a la vista.</summary>
    public void Sing(TimeSpan position)
    {
        if (_line == null) return;
        double fill = FillAt(position);
        if (_sung != null && Math.Abs(fill - _fill) < 0.004) return;
        _sung = position;
        _fill = fill;
        InvalidateVisual();
    }

    /// <summary>La línea dejó de sonar: se apaga desde blanco.</summary>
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

    /// <summary>Un número que crece con el avance: palabras cantadas más la fracción de la actual.</summary>
    private double FillAt(TimeSpan pos) => _line!.Words is { } words
        ? words.Sum(w => Part(pos, w.Start, w.End))
        : Part(pos, _line.Time, _line.End);

    /// <summary>
    /// Color de la línea. Es una propiedad que "obliga a redibujar" (AffectsRender): cada cambio,
    /// también durante una animación, vuelve a pintar la línea. Antes se animaba un pincel ya
    /// entregado al dibujo y Windows no siempre se enteraba del cambio hasta un rato después.
    /// </summary>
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
        foreach (var (start, length) in _ranges)
            _wordRects.Add(length > 0 && ft.BuildHighlightGeometry(new Point(0, 0), start, length) is { } g ? g.Bounds : Rect.Empty);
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
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // para poder hacer clic entre letras
        var brush = new SolidColorBrush(Color);
        brush.Freeze();
        if (_line is { Gap: true }) { DrawDots(dc, brush); return; }
        dc.DrawGeometry(brush, null, _geometry);
        if (_sung is not { } pos || _line?.Words is not { } words) return;

        for (int i = 0; i < words.Count && i < _wordRects.Count; i++)
        {
            double p = Part(pos, words[i].Start, words[i].End);
            var rect = _wordRects[i];
            if (p <= 0 || rect.IsEmpty) continue;
            Brush white = Brushes.White;
            if (p < 1)
            {
                // Borde suave que recorre la palabra: se ve avanzar letra por letra
                double edge = p * 1.3;
                var g = new LinearGradientBrush
                {
                    MappingMode = BrushMappingMode.Absolute,
                    StartPoint = new Point(rect.Left, 0),
                    EndPoint = new Point(rect.Right, 0),
                };
                g.GradientStops.Add(new GradientStop(Colors.White, edge - 0.3));
                g.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), edge));
                g.Freeze();
                white = g;
            }
            dc.PushClip(new RectangleGeometry(rect));
            dc.DrawGeometry(white, null, _geometry);
            dc.Pop();
        }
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
            dc.DrawEllipse(Brushes.White, null, center, radius, radius);
            dc.Pop();
        }
    }
}
