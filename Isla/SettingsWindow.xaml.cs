using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace Isla;

public partial class SettingsWindow : Window
{
    private sealed record ComboOption(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    private bool _loading;
    private readonly DispatcherTimer _saveDebounce = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _resetConfirmTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _clearLyricsConfirmTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private bool _confirmingReset;
    private bool _confirmingClearLyrics;
    private int _savedLyricsCount;
    private bool _dirtyWrite;
    private double _scrollTarget;
    private bool _scrollAnimating;
    private long _lastScrollFrame;

    public SettingsWindow(string? initialSection = null)
    {
        InitializeComponent();
        Icon = MainWindow.AppIconImage;
        InitPanel();
        _saveDebounce.Tick += (_, _) =>
        {
            _saveDebounce.Stop();
            if (_dirtyWrite) { _dirtyWrite = false; Settings.Write(); }
        };
        _resetConfirmTimer.Tick += (_, _) => CancelResetConfirm();
        _clearLyricsConfirmTimer.Tick += (_, _) => CancelClearLyricsConfirm();
        Closed += (_, _) =>
        {
            StopSmoothScroll();
            _saveDebounce.Stop();
            _resetConfirmTimer.Stop();
            _clearLyricsConfirmTimer.Stop();
            if (_dirtyWrite) { _dirtyWrite = false; Settings.Write(); }
        };
        Activated += (_, _) =>
        {
            RefreshDynamicVisibility();
            SyncExternalStates();
            _ = RefreshSavedLyricsInfoAsync();
        };

        var v = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = v != null ? $"{v.Major}.{v.Minor}.{v.Build} · by ARKAN" : "by ARKAN";

        LoadValues();
        Hook();
        RefreshDynamicVisibility();
        RefreshFeedbackUi();
        _ = RefreshSavedLyricsInfoAsync();

        if (string.Equals(initialSection, "feedback", StringComparison.OrdinalIgnoreCase))
            NavFeedback.IsChecked = true;
        else if (_lastPage.Length > 0 && FindName(_lastPage) is RadioButton last)
            last.IsChecked = true;
    }

    private static Settings S => Settings.Current;

    private static bool HasSystemBattery()
    {
        var st = WF.SystemInformation.PowerStatus.BatteryChargeStatus;
        return !st.HasFlag(WF.BatteryChargeStatus.NoSystemBattery) && st != WF.BatteryChargeStatus.Unknown;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (Keyboard.FocusedElement is TextBoxBase)
            {
                Keyboard.ClearFocus();
                e.Handled = true;
                return;
            }
            ClosePanel_Click(this, e);
            e.Handled = true;
        }
    }

    private void ContentScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (ContentScroll.ScrollableHeight <= 0) return;
        e.Handled = true;
        double current = _scrollAnimating ? _scrollTarget : ContentScroll.VerticalOffset;
        _scrollTarget = Math.Clamp(current - e.Delta * 0.42, 0, ContentScroll.ScrollableHeight);
        if (!_scrollAnimating)
        {
            _scrollAnimating = true;
            _lastScrollFrame = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += OnSmoothScrollFrame;
        }
    }

    private void OnSmoothScrollFrame(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = Math.Clamp((double)(now - _lastScrollFrame) / Stopwatch.Frequency, 0.001, 0.05);
        _lastScrollFrame = now;

        double current = ContentScroll.VerticalOffset;
        double diff = _scrollTarget - current;
        if (Math.Abs(diff) < 0.4)
        {
            ContentScroll.ScrollToVerticalOffset(_scrollTarget);
            StopSmoothScroll();
            return;
        }
        double alpha = 1.0 - Math.Exp(-dt * 14.0);
        ContentScroll.ScrollToVerticalOffset(current + diff * alpha);
    }

    private void StopSmoothScroll()
    {
        if (!_scrollAnimating) return;
        _scrollAnimating = false;
        CompositionTarget.Rendering -= OnSmoothScrollFrame;
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageAppearance == null) return;
        StopSmoothScroll();
        ContentScroll?.ScrollToTop();
        _scrollTarget = 0;
        CancelResetConfirm();
        CancelClearLyricsConfirm();

        MoveNavGlow(animate: IsLoaded);

        FrameworkElement active = NavBehavior.IsChecked == true ? PageBehavior
            : NavLyrics.IsChecked == true ? PageLyrics
            : NavActivities.IsChecked == true ? PageActivities
            : NavSystem.IsChecked == true ? PageSystem
            : NavFeedback.IsChecked == true ? PageFeedback
            : NavAbout.IsChecked == true ? PageAbout
            : PageAppearance;

        foreach (var page in new FrameworkElement[] { PageAppearance, PageBehavior, PageLyrics, PageActivities, PageSystem, PageFeedback, PageAbout })
        {
            if (page == active)
            {
                page.Visibility = Visibility.Visible;
                var slide = new TranslateTransform(0, 14);
                page.RenderTransform = slide;
                var dur = TimeSpan.FromMilliseconds(260);
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
                slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, dur) { EasingFunction = ease });
            }
            else
            {
                page.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void PopulateCombos()
    {
        var monitors = new List<ComboOption>
        {
            new("Primary", Loc.T("Monitor principal", "Primary display")),
            new("Cursor", Loc.T("Seguir al ratón", "Follow cursor")),
        };
        var screens = WF.Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var sc = screens[i];
            string primaryTag = sc.Primary ? Loc.T(" · Principal", " · Primary") : "";
            string label = $"{Loc.T("Pantalla", "Display")} {i + 1} ({sc.Bounds.Width}×{sc.Bounds.Height}){primaryTag}";
            monitors.Add(new ComboOption(sc.DeviceName, label));
        }
        MonitorCombo.ItemsSource = monitors;
        MonitorCombo.SelectedValue = monitors.Exists(x => x.Key == S.Monitor) ? S.Monitor : "Primary";

        var tuckItems = new List<ComboOption>
        {
            new("Never", Loc.T("Nunca", "Never")),
            new("Maximized", Loc.T("Con ventana maximizada", "With maximized window")),
            new("Always", Loc.T("Siempre", "Always")),
        };
        TuckCombo.ItemsSource = tuckItems;
        TuckCombo.SelectedValue = S.TuckMode is "Never" or "Always" ? S.TuckMode : "Maximized";

        var ytItems = new List<ComboOption>
        {
            new("Always", Loc.T("Siempre", "Always")),
            new("MusicOnly", Loc.T("Solo música", "Music only")),
            new("Ignore", Loc.T("Ignorar", "Ignore")),
        };
        YouTubeCombo.ItemsSource = ytItems;
        YouTubeCombo.SelectedValue = S.YouTubeMode is "Always" or "Ignore" ? S.YouTubeMode : "MusicOnly";
    }

    private void RefreshDynamicVisibility()
    {
        bool multiMonitor = WF.Screen.AllScreens.Length > 1;
        MonitorRow.Visibility = MonitorSep.Visibility = multiMonitor ? Visibility.Visible : Visibility.Collapsed;

        bool win10Flyout = WindowsVolumeFlyout.IsSupported;
        HideWindowsVolumeRow.Visibility = HideWindowsVolumeSep.Visibility = win10Flyout ? Visibility.Visible : Visibility.Collapsed;

        bool hasBattery = HasSystemBattery();
        BatteryNoticesRow.Visibility = BatteryNoticesSep.Visibility = hasBattery ? Visibility.Visible : Visibility.Collapsed;

        bool installed = Installer.IsAlreadyInstalled();
        UninstallRow.Visibility = UninstallSep.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;

        RefreshHotkeysWarning();
    }

    private void RefreshHotkeysWarning()
    {
        bool warn = S.GlobalHotkeys && Island?.HotkeysPartialFailure == true;
        HotkeysWarnText.Visibility = warn ? Visibility.Visible : Visibility.Collapsed;
        if (warn)
            HotkeysWarnText.Text = Loc.T(
                "Uno o más atajos ya están en uso por otra aplicación.",
                "One or more shortcuts are already in use by another app.");
    }

    private void SyncExternalStates()
    {
        _loading = true;
        LyricsSide.IsChecked = S.LyricsSide;
        AutoStart.IsChecked = MainWindow.IsAutoStart();
        _loading = false;
    }

    private void LoadValues()
    {
        _loading = true;
        PopulateCombos();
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
        Clock24.IsChecked = S.Clock24h;
        Clock12.IsChecked = !S.Clock24h;
        OpenHover.IsChecked = S.OpenOnHover;
        OpenClick.IsChecked = !S.OpenOnHover;
        CollapseDelay.Value = S.CollapseDelay;
        PeekOnTrackChange.IsChecked = S.PeekOnTrackChange;
        PeekSeconds.Value = S.PeekSeconds;
        HideInFullscreen.IsChecked = S.HideInFullscreen;
        IgnoreVideoPlatforms.IsChecked = S.IgnoreVideoPlatforms;
        WheelVolume.IsChecked = S.WheelVolume;
        VolumeNotice.IsChecked = S.VolumeNotice;
        HideWindowsVolume.IsChecked = S.HideWindowsVolume;
        ShelfDragOpen.IsChecked = S.ShelfDragOpen;
        WheelStep.Value = S.WheelStep;
        LyricsSize.Value = S.LyricsSize;
        LyricsSide.IsChecked = S.LyricsSide;
        LyricsOffset.Value = S.LyricsOffset;
        WordOffset.Value = S.WordLyricsOffset;
        BatteryNotices.IsChecked = S.BatteryNotices;
        AudioDeviceNotices.IsChecked = S.AudioDeviceNotices;
        TimerSound.IsChecked = S.TimerSound;
        AlwaysPresent.IsChecked = S.AlwaysPresent;
        GlobalHotkeys.IsChecked = S.GlobalHotkeys;
        LangEn.IsChecked = Loc.IsEn;
        LangEs.IsChecked = !Loc.IsEn;
        AutoStart.IsChecked = MainWindow.IsAutoStart();
        CheckUpdates.IsChecked = S.CheckUpdates;
        OnlineLyrics.IsChecked = S.OnlineLyrics;
        SiteIcons.IsChecked = S.SiteIcons;
        RefreshUpdateRow();
        _loading = false;
        RefreshLabels();
    }

    private void Hook()
    {
        // La píldora está a la vista en la cabecera: solo se despliega para lo que se aprecia abierta
        foreach (var rb in new[] { SizeS, SizeM, SizeL, PosLeft, PosCenter, PosRight, WavesArt, WavesWhite, Clock24, Clock12 })
            rb.Checked += (_, _) => Commit(immediateWrite: true, previewVisual: false);
        ArtBackground.Checked += (_, _) => Commit(immediateWrite: true, previewVisual: true);
        ArtBackground.Unchecked += (_, _) => Commit(immediateWrite: true, previewVisual: true);
        MonitorCombo.SelectionChanged += (_, _) => Commit(immediateWrite: true, previewVisual: false);
        foreach (var sl in new[] { TopOffset, BackdropDim })
            sl.ValueChanged += (_, _) => Commit(immediateWrite: false, previewVisual: ReferenceEquals(sl, BackdropDim));

        // Non-visual controls: apply immediately without popping open the island
        foreach (var rb in new[] { OpenHover, OpenClick })
            rb.Checked += (_, _) => Commit(immediateWrite: true, previewVisual: false);
        TuckCombo.SelectionChanged += (_, _) => Commit(immediateWrite: true, previewVisual: false);
        YouTubeCombo.SelectionChanged += (_, _) => Commit(immediateWrite: true, previewVisual: false);
        foreach (var cb in new[]
        {
            PeekOnTrackChange, HideInFullscreen, VolumeNotice, HideWindowsVolume,
            WheelVolume, ShelfDragOpen, LyricsSide, BatteryNotices, AudioDeviceNotices,
            TimerSound, AlwaysPresent, GlobalHotkeys, IgnoreVideoPlatforms, CheckUpdates,
            OnlineLyrics, SiteIcons
        })
        {
            cb.Checked += (_, _) => Commit(immediateWrite: true, previewVisual: false);
            cb.Unchecked += (_, _) => Commit(immediateWrite: true, previewVisual: false);
        }
        foreach (var sl in new[] { CollapseDelay, PeekSeconds, WheelStep, LyricsSize, LyricsOffset, WordOffset })
            sl.ValueChanged += (_, _) => Commit(immediateWrite: false, previewVisual: false);

        AutoStart.Checked += (_, _) => { if (!_loading) MainWindow.SetAutoStart(true); };
        AutoStart.Unchecked += (_, _) => { if (!_loading) MainWindow.SetAutoStart(false); };
        LangEs.Checked += (_, _) => SwitchLanguage("es");
        LangEn.Checked += (_, _) => SwitchLanguage("en");
    }

    private void SwitchLanguage(string lang)
    {
        if (_loading || string.Equals(S.Language, lang, StringComparison.OrdinalIgnoreCase)) return;
        S.Language = lang;
        Settings.Write();
        Loc.Apply(lang);
        _loading = true;
        PopulateCombos();
        _loading = false;
        CancelResetConfirm();
        CancelClearLyricsConfirm();
        RefreshLabels();
        RefreshUpdateRow();
        RenderUpdateBar();
        RefreshHotkeysWarning();
        RefreshFeedbackUi();
        _ = RefreshSavedLyricsInfoAsync();
    }

    private void Commit(bool immediateWrite, bool previewVisual)
    {
        if (_loading) return;
        S.Scale = SizeS.IsChecked == true ? 0.9 : SizeL.IsChecked == true ? 1.15 : 1.0;
        S.Position = PosLeft.IsChecked == true ? "Left" : PosRight.IsChecked == true ? "Right" : "Center";
        S.Monitor = MonitorCombo.SelectedValue as string ?? "Primary";
        S.TopOffset = Math.Round(TopOffset.Value);
        S.ArtBackground = ArtBackground.IsChecked == true;
        S.BackdropDim = Math.Round(BackdropDim.Value);
        S.WavesFromArt = WavesArt.IsChecked == true;
        S.Clock24h = Clock24.IsChecked == true;
        S.OpenOnHover = OpenHover.IsChecked == true;
        S.CollapseDelay = Math.Round(CollapseDelay.Value, 1);
        S.PeekOnTrackChange = PeekOnTrackChange.IsChecked == true;
        S.PeekSeconds = Math.Round(PeekSeconds.Value * 2) / 2;
        S.HideInFullscreen = HideInFullscreen.IsChecked == true;
        S.IgnoreVideoPlatforms = IgnoreVideoPlatforms.IsChecked == true;
        S.YouTubeMode = YouTubeCombo.SelectedValue as string ?? "MusicOnly";
        S.WheelVolume = WheelVolume.IsChecked == true;
        S.VolumeNotice = VolumeNotice.IsChecked == true;
        S.HideWindowsVolume = HideWindowsVolume.IsChecked == true;
        S.ShelfDragOpen = ShelfDragOpen.IsChecked == true;
        S.WheelStep = Math.Round(WheelStep.Value);
        S.LyricsSize = Math.Round(LyricsSize.Value);
        S.LyricsSide = LyricsSide.IsChecked == true;
        S.LyricsOffset = Math.Round(LyricsOffset.Value, 1);
        S.WordLyricsOffset = Math.Round(WordOffset.Value, 1);
        S.TuckMode = TuckCombo.SelectedValue as string ?? "Never";
        S.BatteryNotices = BatteryNotices.IsChecked == true;
        S.AudioDeviceNotices = AudioDeviceNotices.IsChecked == true;
        S.TimerSound = TimerSound.IsChecked == true;
        S.AlwaysPresent = AlwaysPresent.IsChecked == true;
        S.GlobalHotkeys = GlobalHotkeys.IsChecked == true;
        S.CheckUpdates = CheckUpdates.IsChecked == true;
        S.OnlineLyrics = OnlineLyrics.IsChecked == true;
        S.SiteIcons = SiteIcons.IsChecked == true;

        RefreshLabels();
        Settings.NotifyChanged(previewVisual);
        RefreshHotkeysWarning();

        if (immediateWrite)
        {
            _saveDebounce.Stop();
            _dirtyWrite = false;
            Settings.Write();
        }
        else
        {
            _dirtyWrite = true;
            _saveDebounce.Stop();
            _saveDebounce.Start();
        }
    }

    private void RefreshLabels()
    {
        var c = Loc.Culture;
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

        ShowSubRow(BackdropDimRow, ArtBackground.IsChecked == true);
        ShowSubRow(PeekSecondsRow, PeekOnTrackChange.IsChecked == true);
        ShowSubRow(WheelStepRow, WheelVolume.IsChecked == true);
    }

    /// <summary>Una opción que depende de otra solo aparece cuando sirve de algo.</summary>
    private static void ShowSubRow(FrameworkElement row, bool show)
    {
        if (show == (row.Visibility == Visibility.Visible)) return;
        row.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) row.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
    }

    private async Task RefreshSavedLyricsInfoAsync()
    {
        var (count, bytes) = await Task.Run(LyricsService.SavedInfo);
        _savedLyricsCount = count;
        SavedLyricsInfo.Text = count == 0
            ? Loc.T("Ninguna todavía", "None yet")
            : $"{count} {(count == 1 ? Loc.T("canción", "song") : Loc.T("canciones", "songs"))} · {MainWindow.FormatFileSize(bytes)}";
        ClearLyricsBtn.IsEnabled = count > 0;
        if (count == 0) CancelClearLyricsConfirm();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (!_confirmingReset)
        {
            _confirmingReset = true;
            ResetBtn.Content = Loc.T("¿Seguro? Confirmar", "Sure? Confirm");
            _resetConfirmTimer.Stop();
            _resetConfirmTimer.Start();
            return;
        }
        CancelResetConfirm();
        Settings.Reset();
        LoadValues();
        RefreshHotkeysWarning();
    }

    private void CancelResetConfirm()
    {
        _resetConfirmTimer.Stop();
        if (!_confirmingReset) return;
        _confirmingReset = false;
        ResetBtn.SetResourceReference(ContentProperty, "S_ResetBtn");
    }

    private void ClearLyrics_Click(object sender, RoutedEventArgs e)
    {
        if (_savedLyricsCount == 0) return;
        if (!_confirmingClearLyrics)
        {
            _confirmingClearLyrics = true;
            ClearLyricsBtn.Content = Loc.T("Confirmar borrado", "Confirm clear");
            ClearLyricsBtn.Style = (Style)FindResource("DestructiveButton");
            _clearLyricsConfirmTimer.Stop();
            _clearLyricsConfirmTimer.Start();
            return;
        }
        CancelClearLyricsConfirm();
        LyricsService.ClearSaved();
        _ = RefreshSavedLyricsInfoAsync();
    }

    private void CancelClearLyricsConfirm()
    {
        _clearLyricsConfirmTimer.Stop();
        if (!_confirmingClearLyrics) return;
        _confirmingClearLyrics = false;
        ClearLyricsBtn.SetResourceReference(ContentProperty, "S_Delete");
        ClearLyricsBtn.Style = (Style)FindResource("PlainButton");
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Installer.InstalledExe is not { } exe) return;
            Process.Start(new ProcessStartInfo(exe, "--uninstall") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception error) { Log.Error("Ajustes: abrir desinstalador", error); }
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isla");
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception error) { Log.Error("Ajustes: abrir registro", error); }
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception error) { Log.Error("Ajustes: abrir enlace", error); }
    }

    private void Link_Click(object sender, RoutedEventArgs e) => OpenUrl((sender as FrameworkElement)?.Tag switch
    {
        "LinkNews" => AppLinks.ReleasesUrl,
        "LinkCode" => AppLinks.RepoUrl,
        "LinkIssue" => AppLinks.IssuesUrl,
        "LinkPrivacy" => AppLinks.PrivacyUrl,
        _ => AppLinks.WebUrl
    });

    private void Brand_Click(object sender, RoutedEventArgs e) => OpenUrl(AppLinks.WebUrl);

    private void RefreshUpdateRow()
    {
        var stage = UpdateFlow.Stage;
        bool available = UpdateCheck.UpdateAvailable;
        UpdateTitle.Text = available ? string.Format(Loc.S("S_UpdateAvailable"), UpdateFlow.Version) : $"Isla {Installer.Version}";
        UpdateSub.Text = stage switch
        {
            UpdateStage.Checking => Loc.S("S_UpdateChecking"),
            UpdateStage.Current => Loc.S("S_UpdateNone"),
            UpdateStage.CheckFailed => Loc.S("S_UpdateFailed"),
            UpdateStage.Downloading => Loc.T("Descargando. Puedes cerrar los ajustes mientras tanto.", "Downloading. You can close settings in the meantime."),
            UpdateStage.Ready => Loc.T("Windows te pedirá permiso e Isla se reabrirá sola.", "Windows will ask for permission and Isla will reopen by itself."),
            UpdateStage.Failed => Loc.T("Revisa tu conexión e inténtalo de nuevo.", "Check your connection and try again."),
            _ => Loc.S(available ? "S_UpdateAvailableSub" : "S_UpdateCurrentSub")
        };
        UpdateBtn.Content = UpdateAction(available && stage == UpdateStage.None ? UpdateStage.Available : stage) ?? Loc.S("S_UpdateCheckNow");
        UpdateBtn.IsEnabled = !UpdateFlow.Busy;
        bool notes = available && UpdateCheck.Latest is { Notes.Length: > 0 };
        if (notes) IslandCard.FillNotes(UpdateNotesText, UpdateCheck.Latest!.Notes);
        UpdateNotes.Visibility = notes ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Guide_Click(object sender, RoutedEventArgs e) => Island?.StartGuide(skipIntro: true);
    private void OpenSupport_Click(object sender, RoutedEventArgs e) => OpenUrl(AppLinks.SUPPORT_URL);

    // ─── Comentarios / Feedback ───

    private void FbCategory_Checked(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) RefreshFeedbackUi();
    }

    private void FbMood_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton clicked || clicked.IsChecked != true) return;
        foreach (var btn in new[] { FbMoodGreat, FbMoodGood, FbMoodOk, FbMoodBad })
        {
            if (!ReferenceEquals(btn, clicked)) btn.IsChecked = false;
        }
    }

    private void FbInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        FbMessagePlaceholder.Visibility = FbMessageBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        FbContactPlaceholder.Visibility = FbContactBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        FbCharCount.Text = $"{FbMessageBox.Text.Length} / 1000";
        UpdateFeedbackValidation();
    }

    private void UpdateFeedbackValidation()
    {
        int trimmedLen = FbMessageBox.Text.Trim().Length;
        bool valid = trimmedLen >= 5;
        FbSendBtn.IsEnabled = valid;
        if (trimmedLen > 0 && !valid)
        {
            FbMinHintText.Text = Loc.T("Mín. 5 caracteres", "Min. 5 characters");
            FbMinHintText.Visibility = Visibility.Visible;
        }
        else
        {
            FbMinHintText.Visibility = Visibility.Collapsed;
        }
    }

    private void FbInput_FocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!IsLoaded) return;
        var accent = (Brush)FindResource("AccentBrush");
        var idle = (Brush)FindResource("SurfaceLine");
        FbMessageFrame.BorderBrush = FbMessageBox.IsKeyboardFocusWithin ? accent : idle;
        FbContactFrame.BorderBrush = FbContactBox.IsKeyboardFocusWithin ? accent : idle;
    }

    private void RefreshFeedbackUi()
    {
        if (FbMessagePlaceholder == null) return;

        bool isBug = FbCatBug.IsChecked == true;
        FbLogRow.Visibility = FbLogSep.Visibility = isBug ? Visibility.Visible : Visibility.Collapsed;

        FbMessagePlaceholder.Text = isBug
            ? Loc.T("¿Qué ocurrió y cómo podemos reproducirlo?…", "What happened and how can we reproduce it?…")
            : FbCatDesign.IsChecked == true
                ? Loc.T("¿Qué ajuste visual, de espaciado o animación mejorarías?…", "What visual, spacing, or animation detail would you improve?…")
                : FbCatOther.IsChecked == true
                    ? Loc.T("Escribe aquí tu comentario…", "Write your feedback here…")
                    : Loc.T("Describe la función o mejora que te gustaría ver en Isla…", "Describe the feature or improvement you'd like to see in Isla…");

        var v = Assembly.GetExecutingAssembly().GetName().Version;
        string ver = v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : Installer.Version;
        string win = Environment.OSVersion.Version.Build >= 22000 ? "Windows 11" : "Windows 10";
        string lang = Loc.IsEn ? "English" : "Español";
        FbTechSummaryText.Text = $"Isla {ver} · {win} · {lang}";
        UpdateFeedbackValidation();
    }

    private bool _fbSending;

    private async void FbSend_Click(object sender, RoutedEventArgs e)
    {
        if (_fbSending) return;
        string message = FbMessageBox.Text.Trim();
        if (message.Length < 5) return;

        bool isBug = FbCatBug.IsChecked == true;
        string category = isBug ? "bug"
            : FbCatDesign.IsChecked == true ? "design"
            : FbCatOther.IsChecked == true ? "other"
            : "idea";
        string? mood = FbMoodGreat.IsChecked == true ? "great"
            : FbMoodGood.IsChecked == true ? "good"
            : FbMoodOk.IsChecked == true ? "ok"
            : FbMoodBad.IsChecked == true ? "bad"
            : null;
        bool includeTech = FbIncludeTech.IsChecked == true;
        bool includeLog = isBug && FbIncludeLog.IsChecked == true;

        var payload = new Dictionary<string, object?>
        {
            ["source"] = "app",
            ["app"] = "Isla",
            ["category"] = category,
            ["mood"] = mood,
            ["message"] = message,
            ["contact"] = FbContactBox.Text.Trim(),
        };
        if (includeTech)
        {
            payload["appVersion"] = Installer.Version;
            payload["os"] = FeedbackClient.OsLabel;
            payload["lang"] = Loc.IsEn ? "en" : "es";
        }
        if (includeLog)
        {
            string excerpt = FeedbackClient.ReadLogExcerpt();
            if (excerpt.Length > 0) payload["logExcerpt"] = excerpt;
        }

        _fbSending = true;
        object? prevContent = FbSendBtn.Content;
        FbSendBtn.IsEnabled = false;
        FbSendBtn.Content = Loc.S("S_FbSending");
        FbErrorCard.Visibility = Visibility.Collapsed;

        bool ok = await FeedbackClient.SendAsync(payload, TimeSpan.FromSeconds(15));

        _fbSending = false;
        FbSendBtn.Content = prevContent;
        UpdateFeedbackValidation();

        if (!ok)
        {
            FbErrorCard.Visibility = Visibility.Visible;
            return;
        }

        string catLabel = isBug ? Loc.T("Error", "Bug")
            : FbCatDesign.IsChecked == true ? Loc.T("Diseño", "Design")
            : FbCatOther.IsChecked == true ? Loc.T("Otro", "Other")
            : Loc.T("Sugerencia", "Suggestion");

        var parts = new List<string> { catLabel };
        if (includeTech) parts.Add(Loc.T("Datos técnicos", "Technical info"));
        if (includeLog) parts.Add("isla.log");
        FbSuccessMeta.Text = string.Join(" · ", parts);

        FbFormPanel.Visibility = Visibility.Collapsed;
        FbSuccessCard.Visibility = Visibility.Visible;
        FbSuccessCard.Opacity = 0;
        FbSuccessCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void FbOpenIssue_Click(object sender, RoutedEventArgs e) => OpenUrl(AppLinks.NewBugUrl);

    private void FbReset_Click(object sender, RoutedEventArgs e)
    {
        FbMessageBox.Clear();
        FbContactBox.Clear();
        FbMoodGreat.IsChecked = false;
        FbMoodGood.IsChecked = false;
        FbMoodOk.IsChecked = false;
        FbMoodBad.IsChecked = false;
        FbIncludeLog.IsChecked = false;
        FbCatIdea.IsChecked = true;
        FbSuccessCard.Visibility = Visibility.Collapsed;
        FbErrorCard.Visibility = Visibility.Collapsed;
        FbFormPanel.Visibility = Visibility.Visible;
        FbFormPanel.Opacity = 0;
        FbFormPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        RefreshFeedbackUi();
        FbMessageBox.Focus();
    }

    private void Quit_Click(object sender, RoutedEventArgs e) => Application.Current.MainWindow?.Close();

    private static MainWindow? Island => Application.Current.MainWindow as MainWindow;
}
