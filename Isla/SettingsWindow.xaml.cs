using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Isla;

public partial class SettingsWindow : Window
{
    private bool _loading;

    public SettingsWindow()
    {
        InitializeComponent();
        Icon = MainWindow.AppIconImage;
        SourceInitialized += (_, _) =>
        {
            // Barra de título oscura, como el resto de la ventana
            var hwnd = new WindowInteropHelper(this).Handle;
            int on = 1;
            DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));
        };
        LoadValues();
        Hook();
    }

    private static Settings S => Settings.Current;

    private void LoadValues()
    {
        _loading = true;
        SizeS.IsChecked = S.Scale < 0.95;
        SizeL.IsChecked = S.Scale > 1.05;
        SizeM.IsChecked = !(SizeS.IsChecked == true || SizeL.IsChecked == true);
        PosLeft.IsChecked = S.Position == "Left";
        PosRight.IsChecked = S.Position == "Right";
        PosCenter.IsChecked = S.Position is not ("Left" or "Right");
        TopOffset.Value = S.TopOffset;
        ArtBackground.IsChecked = S.ArtBackground;
        BackdropDim.Value = S.BackdropDim;
        WavesArt.IsChecked = S.WavesFromArt;
        WavesWhite.IsChecked = !S.WavesFromArt;
        OpenHover.IsChecked = S.OpenOnHover;
        OpenClick.IsChecked = !S.OpenOnHover;
        CollapseDelay.Value = S.CollapseDelay;
        PeekOnTrackChange.IsChecked = S.PeekOnTrackChange;
        PeekSeconds.Value = S.PeekSeconds;
        HideInFullscreen.IsChecked = S.HideInFullscreen;
        WheelVolume.IsChecked = S.WheelVolume;
        HideWindowsVolume.IsChecked = S.HideWindowsVolume;
        WheelStep.Value = S.WheelStep;
        LyricsSize.Value = S.LyricsSize;
        LyricsOffset.Value = S.LyricsOffset;
        WordOffset.Value = S.WordLyricsOffset;
        TuckNever.IsChecked = S.TuckMode == "Never";
        TuckAlways.IsChecked = S.TuckMode == "Always";
        TuckMax.IsChecked = S.TuckMode is not ("Never" or "Always");
        BatteryNotices.IsChecked = S.BatteryNotices;
        AutoStart.IsChecked = MainWindow.IsAutoStart();
        _loading = false;
        RefreshLabels();
    }

    private void Hook()
    {
        foreach (var rb in new[] { SizeS, SizeM, SizeL, PosLeft, PosCenter, PosRight, WavesArt, WavesWhite, OpenHover, OpenClick, TuckNever, TuckMax, TuckAlways })
            rb.Checked += (_, _) => Commit();
        foreach (var cb in new[] { ArtBackground, PeekOnTrackChange, HideInFullscreen, HideWindowsVolume, WheelVolume, BatteryNotices })
        {
            cb.Checked += (_, _) => Commit();
            cb.Unchecked += (_, _) => Commit();
        }
        foreach (var sl in new[] { TopOffset, BackdropDim, CollapseDelay, PeekSeconds, WheelStep, LyricsSize, LyricsOffset, WordOffset })
            sl.ValueChanged += (_, _) => Commit();

        AutoStart.Checked += (_, _) => MainWindow.SetAutoStart(true);
        AutoStart.Unchecked += (_, _) => MainWindow.SetAutoStart(false);
    }

    private void Commit()
    {
        if (_loading) return;
        S.Scale = SizeS.IsChecked == true ? 0.9 : SizeL.IsChecked == true ? 1.15 : 1.0;
        S.Position = PosLeft.IsChecked == true ? "Left" : PosRight.IsChecked == true ? "Right" : "Center";
        S.TopOffset = Math.Round(TopOffset.Value);
        S.ArtBackground = ArtBackground.IsChecked == true;
        S.BackdropDim = Math.Round(BackdropDim.Value);
        S.WavesFromArt = WavesArt.IsChecked == true;
        S.OpenOnHover = OpenHover.IsChecked == true;
        S.CollapseDelay = Math.Round(CollapseDelay.Value, 1);
        S.PeekOnTrackChange = PeekOnTrackChange.IsChecked == true;
        S.PeekSeconds = Math.Round(PeekSeconds.Value * 2) / 2;
        S.HideInFullscreen = HideInFullscreen.IsChecked == true;
        S.WheelVolume = WheelVolume.IsChecked == true;
        S.HideWindowsVolume = HideWindowsVolume.IsChecked == true;
        S.WheelStep = Math.Round(WheelStep.Value);
        S.LyricsSize = Math.Round(LyricsSize.Value);
        S.LyricsOffset = Math.Round(LyricsOffset.Value, 1);
        S.WordLyricsOffset = Math.Round(WordOffset.Value, 1);
        S.TuckMode = TuckNever.IsChecked == true ? "Never" : TuckAlways.IsChecked == true ? "Always" : "Maximized";
        S.BatteryNotices = BatteryNotices.IsChecked == true;
        RefreshLabels();
        Settings.Save();
    }

    private void RefreshLabels()
    {
        var c = CultureInfo.GetCultureInfo("es-ES");
        TopOffsetVal.Text = $"{Math.Round(TopOffset.Value)} px";
        BackdropDimVal.Text = $"{Math.Round(BackdropDim.Value)} %";
        CollapseDelayVal.Text = Math.Round(CollapseDelay.Value, 1).ToString("0.0", c) + " s";
        PeekSecondsVal.Text = (Math.Round(PeekSeconds.Value * 2) / 2).ToString("0.#", c) + " s";
        WheelStepVal.Text = $"{Math.Round(WheelStep.Value)} %";
        LyricsSizeVal.Text = $"{Math.Round(LyricsSize.Value)} pt";
        double off = Math.Round(LyricsOffset.Value, 1);
        LyricsOffsetVal.Text = (off > 0 ? "+" : "") + off.ToString("0.0", c) + " s";
        double wordOff = Math.Round(WordOffset.Value, 1);
        WordOffsetVal.Text = (wordOff > 0 ? "+" : "") + wordOff.ToString("0.0", c) + " s";

        // Lo que depende de otro interruptor se ve atenuado cuando no aplica
        BackdropDim.IsEnabled = ArtBackground.IsChecked == true;
        PeekSeconds.IsEnabled = PeekOnTrackChange.IsChecked == true;
        WheelStep.IsEnabled = WheelVolume.IsChecked == true;
        CollapseDelay.IsEnabled = true;
        BackdropDim.Opacity = BackdropDim.IsEnabled ? 1 : 0.4;
        var (count, bytes) = LyricsService.SavedInfo();
        SavedLyricsInfo.Text = count == 0 ? "Ninguna todavía"
            : $"{count} {(count == 1 ? "canción" : "canciones")} · {Math.Max(1, bytes / 1024)} KB";
        PeekSeconds.Opacity = PeekSeconds.IsEnabled ? 1 : 0.4;
        WheelStep.Opacity = WheelStep.IsEnabled ? 1 : 0.4;
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        Settings.Reset();
        LoadValues();
    }

    private void Quit_Click(object sender, RoutedEventArgs e) => Application.Current.MainWindow?.Close();

    private static MainWindow? Island => Application.Current.MainWindow as MainWindow;

    private void ShowIsland_Click(object sender, RoutedEventArgs e) => Island?.ShowIsland();

    private void Timer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string t } && int.TryParse(t, out int minutes))
            Island?.StartTimer(TimeSpan.FromMinutes(minutes));
    }

    private void CancelTimer_Click(object sender, RoutedEventArgs e) => Island?.CancelTimer();

    private void ClearLyrics_Click(object sender, RoutedEventArgs e)
    {
        LyricsService.ClearSaved();
        RefreshLabels();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
