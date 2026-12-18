using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Isla;

/// <summary>
/// Los ajustes son una extensión de la isla: el panel crece desde la píldora, que queda viva como
/// cabecera, y se recoge en ella al cerrar. MainWindow decide dónde va; aquí se anima.
/// </summary>
public partial class SettingsWindow
{
    // Espacio alrededor del panel para la sombra y el rebote de la animación.
    internal const double Side = 48, Above = 16, Below = 64;
    internal const double PanelRadius = 30;

    private static readonly DependencyProperty MorphProperty = DependencyProperty.Register(
        "Morph", typeof(double), typeof(SettingsWindow), new PropertyMetadata(0.0, (d, _) => ((SettingsWindow)d).ApplyMorph()));

    private Rect _pill, _panel;
    private double _room;
    private double _x = double.NaN, _y = double.NaN, _header = double.NaN;
    private long _openedAt;
    private static string _lastPage = "";

    internal bool IsOpen { get; private set; }
    /// <summary>Sitio del panel en pantalla, sin sombra.</summary>
    internal Rect PanelRect => new(_x, _y, _panel.Width, _panel.Height);
    private bool _covered;

    /// <summary>Funde el panel a la escena «Actualizando Isla», que continúa en la ventana de la versión nueva.</summary>
    internal void CoverForUpdate(bool cover)
    {
        _covered = cover;
        if (cover)
        {
            UpdateCover.Reset();
            UpdateCoverHost.Visibility = Visibility.Visible;
        }
        var fade = new DoubleAnimation(cover ? 1 : 0, TimeSpan.FromMilliseconds(280));
        if (!cover) fade.Completed += (_, _) => { if (!_covered) UpdateCoverHost.Visibility = Visibility.Collapsed; };
        UpdateCoverHost.BeginAnimation(OpacityProperty, fade);
    }
    internal IntPtr Handle => new WindowInteropHelper(this).Handle;

    /// <summary>Hay un comentario a medio escribir o enviándose: al recoger el panel no se pierde.</summary>
    private bool HasDraft => _fbSending || (FbFormPanel.Visibility == Visibility.Visible &&
        FbMessageBox.Text.Trim().Length > 0);

    /// <summary>Coloca el panel (coordenadas de pantalla). <paramref name="header"/> es el hueco que ocupa la isla arriba.</summary>
    internal void Place(double x, double y, double width, double height, double header, double room, bool brand, bool closeOnLeft, bool centerBrand)
    {
        _room = room;
        UpdateBar.HorizontalAlignment = CheckUpdatesBtn.HorizontalAlignment = closeOnLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        RenderUpdateBar();
        BrandBtn.HorizontalAlignment = centerBrand ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        if (brand != BrandBtn.IsHitTestVisible)
        {
            BrandBtn.IsHitTestVisible = brand;
            BrandBtn.BeginAnimation(OpacityProperty, new DoubleAnimation(brand ? 1 : 0, TimeSpan.FromMilliseconds(200)));
        }
        bool animate = IsOpen && IsVisible;
        _panel = new Rect(Side, Above, width, height);
        Body.Width = width;
        Body.Height = height;
        Width = width + 2 * Side;
        Height = height + Above + Below;
        CloseBtn.HorizontalAlignment = closeOnLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;

        if (!x.Equals(_x))
        {
            _x = x;
            Move(LeftProperty, x - Side, animate, 420);
        }
        if (!y.Equals(_y))
        {
            _y = y;
            BeginAnimation(TopProperty, null);
            Top = y - Above;
        }
        if (!header.Equals(_header))
        {
            _header = header;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            HeaderSpace.BeginAnimation(HeightProperty, animate ? new DoubleAnimation(header, TimeSpan.FromMilliseconds(360)) { EasingFunction = ease } : null);
            if (!animate) HeaderSpace.Height = header;
        }
        ApplyMorph();
    }

    private void Move(DependencyProperty property, double to, bool animate, int ms)
    {
        double from = (double)GetValue(property);
        BeginAnimation(property, null);
        SetValue(property, to);
        if (animate && !double.IsNaN(from))
            BeginAnimation(property, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    /// <summary>Despliega el panel desde la píldora.</summary>
    internal void Open(Rect pill)
    {
        _pill = ToWindow(pill);
        IsOpen = true;
        _openedAt = Environment.TickCount64;
        ApplyMorph();
        Show();
        Activate();
        Body.IsHitTestVisible = true;
        BeginAnimation(MorphProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(520))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.16 }
        });
    }

    /// <summary>Recoge el panel en la píldora. Con un comentario a medias, la ventana se conserva oculta.</summary>
    internal void Collapse()
    {
        if (!IsOpen || _covered) return;
        IsOpen = false;
        Body.IsHitTestVisible = false;
        CancelResetConfirm();
        CancelClearLyricsConfirm();
        if (Island is { } island) _pill = ToWindow(island.SettingsClosing());

        var fold = new DoubleAnimation(0, TimeSpan.FromMilliseconds(380))
        {
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseInOut }
        };
        fold.Completed += (_, _) =>
        {
            if (IsOpen) return;
            if (HasDraft && Island != null) { Hide(); Island.SettingsClosed(); }
            else Close();
        };
        BeginAnimation(MorphProperty, fold);
    }

    private Rect ToWindow(Rect screen) => new(screen.X - _x + Side, screen.Y - _y + Above, screen.Width, screen.Height);

    private void ApplyMorph()
    {
        if (_panel.Width <= 0) return;
        double t = (double)GetValue(MorphProperty);
        double w = Math.Max(0, Mix(_pill.Width, _panel.Width, t)), h = Math.Max(0, Mix(_pill.Height, _panel.Height, t));
        var rect = new Rect(Mix(_pill.X, _panel.X, t), Mix(_pill.Y, _panel.Y, t), w, h);
        double radius = Math.Min(Mix(Math.Min(_pill.Height / 2, 32), PanelRadius, t), Math.Min(w, h) / 2);

        foreach (var shape in new[] { Shade, Shell })
        {
            shape.Margin = new Thickness(rect.X, rect.Y, 0, 0);
            shape.Width = w;
            shape.Height = h;
            shape.CornerRadius = new CornerRadius(radius);
        }
        Shade.Opacity = Math.Clamp(t * 1.6, 0, 1);

        double shown = Math.Clamp((t - 0.4) / 0.5, 0, 1);
        Content_.Opacity = shown;
        ContentSlide.Y = (1 - shown) * -18;
        var clip = new RectangleGeometry(new Rect(rect.X - _panel.X, rect.Y - _panel.Y, w, h), radius, radius);
        clip.Freeze();
        Body.Clip = clip;

        static double Mix(double a, double b, double t) => a + (b - a) * t;
    }

    private void InitPanel()
    {
        UpdateFlow.Changed += OnUpdateFlow;
        Closed += (_, _) => UpdateFlow.Changed -= OnUpdateFlow;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW);
            HwndSource.FromHwnd(hwnd)?.AddHook(StayBehindIsland);
        };
        Deactivated += (_, _) =>
        {
            if (Island == null || !IsOpen || Native.GetForegroundWindow() == Island.Handle) return;
            // Al abrir desde el menú de la bandeja, Windows puede devolver el foco a otra ventana.
            if (Environment.TickCount64 - _openedAt < 350) Dispatcher.BeginInvoke(() => { if (IsOpen) Activate(); });
            else Collapse();
        };
        Loaded += (_, _) =>
        {
            MoveNavGlow(animate: false);
            if (IsOpen) return;
            var area = SystemParameters.WorkArea; // Vista previa sin isla
            Place(area.Left + (area.Width - 1040) / 2, area.Top + 6, 1040, Math.Min(760, area.Height - 30), 70, 395, true, false, false);
            Open(new Rect(area.Left + area.Width / 2 - 125, area.Top + 6, 250, 46));
        };
    }

    /// <summary>La píldora siempre se dibuja encima del panel, aunque este tenga el foco.</summary>
    private IntPtr StayBehindIsland(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_WINDOWPOSCHANGING = 0x0046;
        const uint SWP_NOZORDER = 0x0004;
        if (msg != WM_WINDOWPOSCHANGING || Island?.Handle is not { } island || island == IntPtr.Zero) return IntPtr.Zero;
        var pos = Marshal.PtrToStructure<WindowPos>(lParam);
        if ((pos.Flags & SWP_NOZORDER) != 0 || pos.After == island) return IntPtr.Zero;
        pos.After = island;
        Marshal.StructureToPtr(pos, lParam, false);
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos { public IntPtr Hwnd, After; public int X, Y, Cx, Cy; public uint Flags; }

    private RadioButton ActiveNav()
    {
        foreach (var nav in new[] { NavBehavior, NavLyrics, NavActivities, NavSystem, NavFeedback, NavAbout })
            if (nav.IsChecked == true) return nav;
        return NavAppearance;
    }

    private void MoveNavGlow(bool animate)
    {
        var nav = ActiveNav();
        _lastPage = nav.Name;
        if (nav.ActualHeight <= 0) return;
        double y = nav.TranslatePoint(new Point(0, 0), NavHost).Y;
        NavGlow.Height = nav.ActualHeight;
        NavGlowSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(animate ? 380 : 0))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 }
        });
    }

    private void OnUpdateFlow()
    {
        RenderUpdateBar();
        RefreshUpdateRow();
    }

    /// <summary>Estado de la actualización en la cabecera, entre la isla y el botón de cerrar.</summary>
    private void RenderUpdateBar()
    {
        var stage = UpdateFlow.Stage;
        bool downloading = stage == UpdateStage.Downloading;
        UpdateBarText.Text = stage switch
        {
            UpdateStage.Checking => Loc.T("Buscando actualizaciones…", "Checking for updates…"),
            UpdateStage.Current => Loc.T("Ya tienes la última versión", "You have the latest version"),
            UpdateStage.CheckFailed => Loc.T("Sin conexión con GitHub", "Can't reach GitHub"),
            UpdateStage.Available => Loc.T($"Isla {UpdateFlow.Version} disponible", $"Isla {UpdateFlow.Version} available"),
            UpdateStage.Downloading => Loc.T($"Descargando {UpdateFlow.Version}", $"Downloading {UpdateFlow.Version}"),
            UpdateStage.Ready => Loc.T("Lista para instalar", "Ready to install"),
            UpdateStage.Launching => Loc.T("Preparando…", "Preparing…"),
            UpdateStage.Failed => Loc.T("No se pudo descargar", "Download failed"),
            _ => UpdateBarText.Text
        };
        string? action = UpdateAction(stage);
        UpdateBarBtn.Content = action;
        UpdateBarBtn.Visibility = action != null ? Visibility.Visible : Visibility.Collapsed;
        UpdateBarCancel.Visibility = UpdateBarTrack.Visibility = UpdateBarPercent.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        UpdateBarPercent.Text = $"{Math.Round(UpdateFlow.Progress * 100)} %";
        UpdateBarDone.Visibility = stage is UpdateStage.Current or UpdateStage.Ready ? Visibility.Visible : Visibility.Collapsed;
        double full = UpdateBarTrack.Width;
        UpdateBarFill.BeginAnimation(WidthProperty, new DoubleAnimation(full * Math.Clamp(UpdateFlow.Progress, 0, 1), TimeSpan.FromMilliseconds(downloading ? 220 : 0)));

        UpdateBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        bool show = stage != UpdateStage.None && _room >= UpdateBar.DesiredSize.Width - 53; // 61 de margen a un solo lado, 8 de aire
        ShowCheckButton(stage == UpdateStage.None && _room >= 61 + 36 + 8);
        if (show == UpdateBar.IsHitTestVisible) return;
        UpdateBar.IsHitTestVisible = show;
        UpdateBar.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 260 : 140)));
        UpdateBarSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(show ? -10 : 0, show ? 0 : -6, TimeSpan.FromMilliseconds(show ? 380 : 140))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = show ? 0.4 : 0 }
        });
    }

    /// <summary>Sin nada que contar, el hueco lo ocupa el botón de comprobar.</summary>
    private void ShowCheckButton(bool show)
    {
        if (show == CheckUpdatesBtn.IsHitTestVisible) return;
        CheckUpdatesBtn.IsHitTestVisible = CheckUpdatesBtn.Focusable = show;
        CheckUpdatesBtn.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 260 : 120)));
    }

    private void CheckUpdates_Click(object sender, RoutedEventArgs e) => _ = UpdateFlow.CheckAsync();

    /// <summary>Texto del botón principal en cada estado, o null si no hay nada que pulsar.</summary>
    private static string? UpdateAction(UpdateStage stage) => stage switch
    {
        UpdateStage.Available => UpdateCheck.CanInstall ? Loc.T("Actualizar", "Update") : Loc.T("Descargar", "Download"),
        UpdateStage.Ready => Loc.T("Instalar", "Install"),
        UpdateStage.Failed or UpdateStage.CheckFailed => Loc.T("Reintentar", "Retry"),
        _ => null
    };

    private void UpdateAction_Click(object sender, RoutedEventArgs e) => _ = UpdateFlow.Stage switch
    {
        UpdateStage.Available or UpdateStage.Failed => UpdateFlow.DownloadAsync(),
        UpdateStage.Ready => UpdateFlow.InstallAsync(),
        _ => UpdateFlow.CheckAsync()
    };

    private void UpdateCancel_Click(object sender, RoutedEventArgs e) => UpdateFlow.Cancel();

    /// <summary>El contenido se desvanece en los bordes al desplazarse, en lugar de cortarse en seco.</summary>
    private void ContentScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double h = e.NewSize.Height;
        if (h < 80) return;
        var mask = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(0, h) };
        mask.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 14 / h));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 1 - 28 / h));
        mask.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        mask.Freeze();
        ContentScroll.OpacityMask = mask;
    }

    private void ClosePanel_Click(object sender, RoutedEventArgs e)
    {
        if (Island == null) Close();
        else Collapse();
    }
}
