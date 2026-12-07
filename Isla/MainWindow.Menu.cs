using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Isla;

public partial class MainWindow
{
    // ───────────────────────── Menú de clic derecho ─────────────────────────

    private DispatcherTimer? _copiedReset;

    private bool MenuOpen => _expanded && _view == MenuView;

    /// <summary>La píldora se abre convertida en menú; otro clic derecho vuelve a la canción.</summary>
    private void Island_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_shown) return;
        if (MenuOpen)
        {
            if (_hasMedia) ShowView(PlayerView);
            else SetExpanded(false);
            return;
        }

        SetLyricsOpen(false);
        _peekTimer.Stop();
        _collapseTimer.Stop();
        RefreshMenu();
        bool wasExpanded = _expanded;
        SetExpanded(true);
        ShowView(MenuView, animate: wasExpanded);
    }

    private void RefreshMenu()
    {
        ResetCopyTile();
        MenuCopyBtn.IsEnabled = _hasMedia && !string.IsNullOrWhiteSpace(_title);
        MenuAppBtn.IsEnabled = _hasMedia && !string.IsNullOrEmpty(_session?.SourceAppUserModelId);
        MenuAppBtn.ToolTip = SourceText.ToolTip;
        RefreshOutputs();
        RefreshMic();
    }

    private void RefreshOutputs()
    {
        OutputList.Children.Clear();
        foreach (var output in AudioDevices.Outputs())
            OutputList.Children.Add(OutputRow(output));
        if (OutputList.Children.Count == 0)
            OutputList.Children.Add(new TextBlock
            {
                Text = "No hay salidas disponibles", FontSize = 12, Foreground = SourceDim, Margin = new Thickness(8, 6, 0, 0)
            });
    }

    /// <summary>"Altavoces (Realtek Audio)" se muestra como "Altavoces" y debajo "Realtek Audio".</summary>
    private Button OutputRow(AudioDevices.Output output)
    {
        string name = output.Name, detail = "";
        int open = name.IndexOf(" (", StringComparison.Ordinal);
        if (open > 0 && name.EndsWith(')'))
        {
            detail = name[(open + 2)..^1];
            name = name[..open];
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });

        var icons = (FontFamily)FindResource("Icons");
        grid.Children.Add(new TextBlock
        {
            Text = OutputGlyph(output.Name), FontFamily = icons, FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        });

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        texts.Children.Add(new TextBlock { Text = name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        if (detail.Length > 0)
            texts.Children.Add(new TextBlock
            {
                Text = detail, FontSize = 10, Opacity = 0.55, TextTrimming = TextTrimming.CharacterEllipsis,
                FontFamily = (FontFamily)FindResource("SFRegular"), FontWeight = FontWeights.Normal
            });
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        if (output.IsDefault)
        {
            var check = new TextBlock
            {
                Text = "", FontFamily = icons, FontSize = 12, Foreground = ModeOn,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(check, 2);
            grid.Children.Add(check);
        }

        var row = new Button { Style = (Style)FindResource("OutputButton"), Content = grid, ToolTip = output.Name };
        if (output.IsDefault) row.Background = OutputSelected;
        row.Click += (_, _) =>
        {
            if (output.IsDefault) return;
            AudioDevices.SetDefaultOutput(output.Id);
            RefreshOutputs();
        };
        return row;
    }

    private static readonly Brush OutputSelected = Frozen(new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255)));

    private static string OutputGlyph(string name)
    {
        bool Has(string word) => name.Contains(word, StringComparison.OrdinalIgnoreCase);
        if (Has("auricular") || Has("headphone") || Has("headset") || Has("buds") || Has("cascos")) return "";
        if (Has("hdmi") || Has("monitor") || Has("display") || Has("TV")) return "";
        return "";
    }

    private void RefreshMic()
    {
        bool? muted = AudioDevices.MicMuted();
        MenuMicBtn.IsEnabled = muted != null;
        MenuMicIcon.Text = muted == true ? "" : "";
        MenuMicText.Text = muted == true ? "Silenciado" : "Micrófono";
        MenuMicBtn.Foreground = muted == true ? new SolidColorBrush(Red) : Brushes.White;
        MenuMicBtn.ToolTip = muted == null ? "No hay micrófono" : muted == true ? "Activar el micrófono" : "Silenciar el micrófono";
    }

    private void MenuMic_Click(object sender, RoutedEventArgs e)
    {
        AudioDevices.ToggleMic();
        RefreshMic();
    }

    private void MenuCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(string.IsNullOrWhiteSpace(_artist) ? _title : $"{_title} — {_artist}");
        }
        catch (Exception error)
        {
            Log.Error("Menú: copiar la canción", error); // otra app tiene el portapapeles ocupado
            return;
        }
        MenuCopyIcon.Text = "";
        MenuCopyText.Text = "Copiado";
        if (_copiedReset == null)
        {
            _copiedReset = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _copiedReset.Tick += (_, _) => ResetCopyTile();
        }
        _copiedReset.Stop();
        _copiedReset.Start();
    }

    private void ResetCopyTile()
    {
        _copiedReset?.Stop();
        MenuCopyIcon.Text = "";
        MenuCopyText.Text = "Copiar";
    }

    private void MenuQuit_Click(object sender, RoutedEventArgs e) => Close();
}
