using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Isla;

/// <summary>
/// Rueda de números como la del temporizador del iPhone: da la vuelta sin fin y se gira
/// con la rueda del ratón, arrastrando (con inercia) o pulsando un número vecino.
/// </summary>
public sealed class WheelPicker : FrameworkElement
{
    private const double RowAngle = 0.5, Radius = 58, FontSize = 21;
    private const double RowHeight = 28; // distancia entre el número central y el siguiente

    private static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        "Position", typeof(double), typeof(WheelPicker),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private int _target;          // fila elegida, sin dar la vuelta
    private bool _dragging, _moved;
    private double _startY, _startPos, _lastY, _speed; // _speed en filas por segundo
    private long _lastTime;
    private int _wheelRest;

    public int Count { get; set; } = 60;
    public string Unit { get; set; } = "";

    public event EventHandler? ValueChanged;

    public int Value
    {
        get => Wrap(_target);
        set
        {
            _target = value;
            BeginAnimation(PositionProperty, null);
            Position = value;
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private double Position
    {
        get => (double)GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    public WheelPicker()
    {
        Cursor = Cursors.Hand;
        ClipToBounds = true;
    }

    private int Wrap(int row) => (row % Count + Count) % Count;

    private void ScrollTo(int row, int ms = 220)
    {
        bool changed = Wrap(row) != Value;
        _target = row;
        BeginAnimation(PositionProperty, new DoubleAnimation(row, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        if (changed) ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        _wheelRest += e.Delta; // los paneles táctiles mandan pasos más pequeños que una muesca
        int steps = _wheelRest / Mouse.MouseWheelDeltaForOneLine;
        _wheelRest -= steps * Mouse.MouseWheelDeltaForOneLine;
        if (steps != 0 && !_dragging) ScrollTo(_target - steps);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        double now = Position;
        BeginAnimation(PositionProperty, null);
        Position = now;
        _startPos = now;
        _startY = _lastY = e.GetPosition(this).Y;
        _lastTime = Environment.TickCount64;
        _speed = 0;
        _moved = false;
        _dragging = CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_dragging) return;
        double y = e.GetPosition(this).Y;
        if (Math.Abs(y - _startY) > 3) _moved = true;
        if (!_moved) return;
        Position = _startPos - (y - _startY) / RowHeight;

        long time = Environment.TickCount64;
        if (time > _lastTime)
        {
            _speed = -(y - _lastY) / RowHeight / (time - _lastTime) * 1000;
            _lastY = y;
            _lastTime = time;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();

        if (!_moved) // un clic: ir al número pulsado
        {
            double offset = e.GetPosition(this).Y - ActualHeight / 2;
            ScrollTo((int)Math.Round(Position + offset / RowHeight));
            return;
        }
        // Si se soltó en movimiento, sigue girando un poco más
        double fling = Environment.TickCount64 - _lastTime < 80 ? Math.Clamp(_speed * 0.18, -15, 15) : 0;
        ScrollTo((int)Math.Round(Position + fling), Math.Abs(fling) > 1 ? 550 : 220);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ScrollTo((int)Math.Round(Position));
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, pos = Position;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // para recibir el ratón en toda la columna

        var face = new Typeface((FontFamily)FindResource("SFSemibold"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Make(string text, double size) => new(text, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, face, size, Brushes.White, dpi);

        double numberRight = w / 2 + 4;
        int first = (int)Math.Floor(pos) - 2;
        for (int row = first; row <= first + 5; row++)
        {
            double d = row - pos, angle = d * RowAngle;
            double far = Math.Abs(d);
            double opacity = far < 1 ? 1 - 0.6 * far : 0.4 - 0.22 * (far - 1);
            if (opacity <= 0) continue;

            var text = Make(Wrap(row).ToString(CultureInfo.CurrentCulture), FontSize);
            double y = h / 2 + Radius * Math.Sin(angle);
            dc.PushOpacity(opacity);
            dc.PushTransform(new ScaleTransform(1, Math.Cos(angle), numberRight, y)); // aplastado, como en un cilindro
            dc.DrawText(text, new Point(numberRight - text.Width, y - text.Height / 2));
            dc.Pop();
            dc.Pop();
        }

        var unit = Make(Unit, 12);
        dc.DrawText(unit, new Point(numberRight + 6, h / 2 - unit.Height / 2 + 1));
    }
}
