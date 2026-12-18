using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Isla;

public partial class MainWindow
{
    private int _menuRefreshSeq;
    private long _suppressAudioNoticeUntil;
    private bool _micMuted;

    private bool MenuOpen => _expanded && IsSecondaryView(_view);

    private void OpenSecondary_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        OpenSecondaryPanel();
    }

    private void OpenSecondaryPanel()
    {
        SetLyricsOpen(false);
        _peekTimer.Stop();
        _collapseTimer.Stop();
        _customOpen = false;
        bool wasExpanded = _expanded;
        SetExpanded(true);
        ShowView(_shelfFiles.Count > 0 ? ShelfView : ToolsView, animate: wasExpanded);
    }

    private void Island_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_shown) return;
        if (MenuOpen)
        {
            if (_hasMedia) ShowView(PlayerView);
            else if (Idle) ShowView(HomeView);
            else SetExpanded(false);
            return;
        }
        OpenSecondaryPanel();
        GuideDid(GuideStep.Tools);
    }

    private void OutputScroll_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer sv)
        {
            sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta * 0.5);
            e.Handled = true;
        }
    }

    private void RefreshMenu()
    {
        UpdateVolumeUi();
        _ = RefreshAudioMenuAsync();
    }

    private async Task RefreshAudioMenuAsync()
    {
        int seq = ++_menuRefreshSeq;
        var (outputs, muted) = await Task.Run(() => (AudioDevices.Outputs(), AudioDevices.MicMuted()));
        if (seq != _menuRefreshSeq) return;
        RenderOutputs(outputs);
        ApplyMicUi(muted);
    }

    private void RenderOutputs(List<AudioDevices.Output> outputs)
    {
        OutputList.Children.Clear();
        foreach (var output in outputs)
            OutputList.Children.Add(OutputRow(output));
        if (OutputList.Children.Count == 0)
            OutputList.Children.Add(new TextBlock
            {
                Text = "No hay salidas disponibles", FontSize = 12, Foreground = SourceDim, Margin = new Thickness(8, 6, 0, 0)
            });
    }

    private UIElement VectorIcon(string key, double size, Brush stroke, double thickness = 2.0) => new Viewbox
    {
        Width = size,
        Height = size,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new Canvas
        {
            Width = 24,
            Height = 24,
            Children =
            {
                new Path
                {
                    Data = (Geometry)FindResource(key),
                    Stroke = stroke,
                    StrokeThickness = thickness,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                }
            }
        }
    };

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

        grid.Children.Add(VectorIcon(OutputIconKey(output.Name), 15, Brushes.White, 1.9));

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
            var check = VectorIcon("CheckGeo", 13, ModeOn, 2.4);
            Grid.SetColumn(check, 2);
            grid.Children.Add(check);
        }

        var row = new Button { Style = (Style)FindResource("OutputButton"), Content = grid, ToolTip = output.Name };
        if (output.IsDefault) row.Background = OutputSelected;
        row.Click += async (_, _) =>
        {
            if (output.IsDefault) return;
            try
            {
                _suppressAudioNoticeUntil = Environment.TickCount64 + 1500;
                await Task.Run(() => AudioDevices.SetDefaultOutput(output.Id));
                await RefreshAudioMenuAsync();
            }
            catch { }
        };
        return row;
    }

    private static readonly Brush OutputSelected = Frozen(new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255)));

    private static string OutputIconKey(string name)
    {
        bool Has(string word) => name.Contains(word, StringComparison.OrdinalIgnoreCase);
        if (Has("auricular") || Has("headphone") || Has("headset") || Has("buds") || Has("cascos") || Has("airpod")) return "HeadphonesGeo";
        if (Has("hdmi") || Has("monitor") || Has("display") || Has("TV")) return "MonitorGeo";
        return "SpeakerOutGeo";
    }

    private static string ShortOutputName(string name)
    {
        int open = name.IndexOf(" (", StringComparison.Ordinal);
        return open > 0 && name.EndsWith(')') ? name[..open] : name;
    }

    private void ApplyMicUi(bool? muted)
    {
        _micMuted = muted == true;
        MenuMicBtn.IsEnabled = muted != null;
        MenuMicIcon.Data = (Geometry)FindResource(muted == true ? "MicOffGeo" : "MicGeo");
        MenuMicText.Text = Loc.T("Micrófono", "Microphone");
        MenuMicSub.Text = muted == null ? Loc.T("No detectado", "Not detected") : muted == true ? Loc.T("Silenciado", "Muted") : Loc.T("Activo", "Active");
        MenuMicBtn.Foreground = muted == true ? RedBrush : Brushes.White;
        MenuMicBtn.ToolTip = muted == null ? Loc.T("No hay micrófono", "No microphone found") : muted == true ? Loc.T("Activar el micrófono", "Unmute microphone") : Loc.T("Silenciar el micrófono", "Mute microphone");
        UpdateLiveIndicators();
    }

    private async void MenuMic_Click(object sender, RoutedEventArgs e)
    {
        try { await ToggleMicWithFeedbackAsync(showNotice: false); }
        catch { }
    }

    private async Task ToggleMicWithFeedbackAsync(bool showNotice)
    {
        bool? muted = await Task.Run(AudioDevices.ToggleMic);
        ApplyMicUi(muted);
        if (showNotice && muted != null)
            ShowNotice(muted == true ? "MicOffGeo" : "MicGeo", -1, false, muted == true ? Red : Green,
                Loc.T("Micrófono", "Microphone"), muted == true ? Loc.T("Silenciado", "Muted") : Loc.T("Activo", "Active"), 2.2);
    }
}
