using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Isla;

/// <summary>
/// Tarjeta que cuelga debajo de la píldora (guía rápida y actualizaciones). Es una ventana aparte para
/// no tapar nunca la isla; MainWindow la recoloca cuando la isla se despliega o cambia de sitio.
/// </summary>
public partial class IslandCard : Window
{
    private const double SideMargin = 28, TopMargin = 8;
    private Action? _quiet, _secondary, _primary;
    private bool _closing;
    private double _top = double.NaN;

    /// <summary>Se pulsó Esc con la tarjeta enfocada.</summary>
    public event Action? Dismissed;

    public IslandCard()
    {
        InitializeComponent();
        Loaded += (_, _) => Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)));
    }

    public void Describe(string iconKey, string title, string body)
    {
        IconPath.Data = (Geometry)FindResource(iconKey);
        TitleText.Text = title;
        BodyText.Text = body;
    }

    /// <summary>Línea «pruébalo ahora»: punto azul mientras está pendiente, visto bueno verde al lograrlo.</summary>
    public void Hint(string? text, bool done = false)
    {
        HintBox.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        HintText.Text = text ?? "";
        HintText.Foreground = new SolidColorBrush(done ? Color.FromRgb(0x6E, 0xE7, 0x8F) : Color.FromRgb(0xE4, 0xE4, 0xE7));
        HintDot.Visibility = done ? Visibility.Collapsed : Visibility.Visible;
        HintCheck.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Notas de la versión: admite los títulos, viñetas y negritas del CHANGELOG.</summary>
    public void Notes(string? markdown) =>
        NotesBox.Visibility = FillNotes(NotesText, markdown) ? Visibility.Visible : Visibility.Collapsed;

    internal static bool FillNotes(TextBlock target, string? markdown)
    {
        target.Inlines.Clear();
        bool any = false;
        foreach (string raw in (markdown ?? "").Replace("\r", "").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (any) target.Inlines.Add(new LineBreak());
            any = true;
            bool heading = line.StartsWith('#');
            if (heading) line = line.TrimStart('#').Trim();
            else if (line.StartsWith("- ") || line.StartsWith("* ")) line = "•  " + line[2..];
            string[] parts = line.Replace("`", "").Split("**");
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].Length > 0)
                    target.Inlines.Add(new Run(parts[i]) { FontWeight = heading || i % 2 == 1 ? FontWeights.SemiBold : FontWeights.Normal });
        }
        return any;
    }

    public void Progress(double? value)
    {
        ProgressTrack.Visibility = value.HasValue ? Visibility.Visible : Visibility.Collapsed;
        if (value is { } v) ProgressFill.Width = Math.Max(0, ProgressTrack.ActualWidth * Math.Clamp(v, 0, 1));
    }

    public void Dots(int count, int current)
    {
        DotsPanel.Children.Clear();
        for (int i = 0; i < count; i++)
            DotsPanel.Children.Add(new Border
            {
                Width = i == current ? 16 : 5, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(2.5, 0, 2.5, 0),
                Background = new SolidColorBrush(i == current ? Colors.White : Color.FromArgb(0x38, 255, 255, 255))
            });
    }

    public void Buttons((string Text, Action Run)? quiet, (string Text, Action Run)? secondary, (string Text, Action Run)? primary)
    {
        _quiet = Set(QuietBtn, quiet);
        _secondary = Set(SecondaryBtn, secondary);
        _primary = Set(PrimaryBtn, primary);

        static Action? Set(Button button, (string Text, Action Run)? option)
        {
            button.Visibility = option.HasValue ? Visibility.Visible : Visibility.Collapsed;
            button.Content = option?.Text;
            return option?.Run;
        }
    }

    private void Quiet_Click(object sender, RoutedEventArgs e) => _quiet?.Invoke();
    private void Secondary_Click(object sender, RoutedEventArgs e) => _secondary?.Invoke();
    private void Primary_Click(object sender, RoutedEventArgs e) => _primary?.Invoke();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Dismissed?.Invoke();
    }

    /// <summary>Coloca la tarjeta con su borde visible en las coordenadas dadas (sin contar la sombra).</summary>
    public void Place(double anchorX, double top, string align)
    {
        Left = align switch
        {
            "Left" => anchorX - SideMargin,
            "Right" => anchorX - Width + SideMargin,
            _ => anchorX - Width / 2,
        };
        double target = top - TopMargin;
        if (_top.Equals(target)) return;
        bool first = double.IsNaN(_top);
        _top = target;
        if (first) { Top = target; return; }
        BeginAnimation(TopProperty, new DoubleAnimation(Top, target, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    public void FadeOut()
    {
        if (_closing) return;
        _closing = true;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) => Close();
        Root.IsHitTestVisible = false;
        Root.BeginAnimation(OpacityProperty, fade);
    }
}
