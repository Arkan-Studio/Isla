using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Isla;

public partial class MainWindow
{
    private readonly List<string> _shelfFiles = new();
    private readonly Dictionary<string, ImageSource?> _shelfThumbs = new(StringComparer.OrdinalIgnoreCase);
    private Point _shelfDragStart;
    private string? _shelfDragPath;
    private bool _shelfDraggingOut;

    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".tif", ".tiff"
    };

    private static readonly Brush ShelfDropNormal = Frozen(new SolidColorBrush(Color.FromArgb(0x12, 255, 255, 255)));
    private static readonly Brush ShelfDropActive = Frozen(new SolidColorBrush(Color.FromArgb(0x2E, 0x0A, 0x84, 0xFF)));
    private static readonly Brush ShelfBorderNormal = Frozen(new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255)));
    private static readonly Brush ShelfBorderActive = Frozen(new SolidColorBrush(Color.FromArgb(0xCC, 0x0A, 0x84, 0xFF)));
    private static readonly Brush ShelfCardBg = Frozen(new SolidColorBrush(Color.FromArgb(0x18, 255, 255, 255)));
    private static readonly Brush ShelfCardHoverBg = Frozen(new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)));
    private static readonly Brush ShelfCardBorder = Frozen(new SolidColorBrush(Color.FromArgb(0x20, 255, 255, 255)));
    private static readonly Brush ShelfThumbBorder = Frozen(new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255)));
    private static readonly Brush ShelfBadgeBg = Frozen(new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)));
    private static readonly Brush ShelfSubFg = Frozen(new SolidColorBrush(Color.FromArgb(0x8C, 255, 255, 255)));
    private static readonly Brush ShelfRemoveBg = Frozen(new SolidColorBrush(Color.FromArgb(0xD9, 0x1C, 0x1C, 0x1E)));

    private void ShelfScroll_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (ShelfScroll.ScrollableWidth > 0)
            ShelfScroll.ScrollToHorizontalOffset(ShelfScroll.HorizontalOffset - e.Delta * 0.5);
        e.Handled = true;
    }

    private void ShelfClear_Click(object sender, RoutedEventArgs e)
    {
        _shelfFiles.Clear();
        _shelfThumbs.Clear();
        _appIcons.Clear();
        RenderShelf();
        UpdateLiveIndicators();
    }

    private bool CanAutoOpenShelfForDrop() => S.ShelfDragOpen || (_expanded && _view == ShelfView);

    private void RevealZone_DragEnter(object sender, DragEventArgs e)
    {
        if (_shelfDraggingOut || !CanAutoOpenShelfForDrop() || !HasDroppedFiles(e)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        _tuckedByUser = false;
        SetTucked(false);
        OpenShelfForDrop();
        SetShelfDropHighlight(true);
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void RevealZone_DragOver(object sender, DragEventArgs e)
    {
        if (_shelfDraggingOut || !CanAutoOpenShelfForDrop() || !HasDroppedFiles(e)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        _collapseTimer.Stop();
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void Island_DragEnter(object sender, DragEventArgs e)
    {
        if (_shelfDraggingOut || !CanAutoOpenShelfForDrop() || !HasDroppedFiles(e)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        _collapseTimer.Stop();
        _peekTimer.Stop();
        OpenShelfForDrop();
        SetShelfDropHighlight(true);
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void Island_DragOver(object sender, DragEventArgs e)
    {
        if (_shelfDraggingOut || !CanAutoOpenShelfForDrop() || !HasDroppedFiles(e)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        _collapseTimer.Stop();
        SetShelfDropHighlight(true);
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void Island_DragLeave(object sender, DragEventArgs e)
    {
        SetShelfDropHighlight(false);
    }

    private void Island_Drop(object sender, DragEventArgs e)
    {
        SetShelfDropHighlight(false);
        if (_shelfDraggingOut || !CanAutoOpenShelfForDrop() || !HasDroppedFiles(e)) return;
        _collapseTimer.Stop();
        _lastActivity = Environment.TickCount64;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            int added = 0;
            foreach (var f in files)
            {
                if (string.IsNullOrWhiteSpace(f) || (!File.Exists(f) && !Directory.Exists(f))) continue;
                if (!_shelfFiles.Any(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase)))
                {
                    _shelfFiles.Add(f);
                    added++;
                }
            }
            if (added > 0)
            {
                OpenShelfForDrop();
                RenderShelf();
                UpdateLiveIndicators();
                PulseShelfDrop();
            }
            GuideDid(GuideStep.Shelf);
        }
        e.Handled = true;
    }

    private static bool HasDroppedFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);

    private void OpenShelfForDrop()
    {
        if (_tucked) SetTucked(false);
        if (!_shown) UpdateVisibility();
        SetLyricsOpen(false);
        bool wasExpanded = _expanded;
        if (!_expanded) SetExpanded(true);
        if (_view != ShelfView) ShowView(ShelfView, animate: wasExpanded);
    }

    private void PulseShelfDrop()
    {
        var anim = new DoubleAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(1.025, TimeSpan.FromMilliseconds(110), new CubicEase { EasingMode = EasingMode.EaseOut }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, TimeSpan.FromMilliseconds(360), new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 }));
        ShelfDropScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        ShelfDropScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private void SetShelfDropHighlight(bool active)
    {
        ShelfDropBox.Background = active ? ShelfDropActive : ShelfDropNormal;
        ShelfDropBox.BorderBrush = active ? ShelfBorderActive : ShelfBorderNormal;
    }

    private void RenderShelf()
    {
        _shelfFiles.RemoveAll(f => !File.Exists(f) && !Directory.Exists(f));
        ShelfList.Children.Clear();

        bool hasFiles = _shelfFiles.Count > 0;
        ShelfHeaderBar.Visibility = hasFiles ? Visibility.Visible : Visibility.Collapsed;
        ShelfEmpty.Visibility = hasFiles ? Visibility.Collapsed : Visibility.Visible;
        ShelfScroll.Visibility = hasFiles ? Visibility.Visible : Visibility.Collapsed;
        ShelfCountText.Text = _shelfFiles.Count == 1 ? Loc.T("1 archivo", "1 file") : Loc.T($"{_shelfFiles.Count} archivos", $"{_shelfFiles.Count} files");

        foreach (var path in _shelfFiles)
            ShelfList.Children.Add(BuildShelfCard(path));
    }

    private Border BuildShelfCard(string path)
    {
        bool isDir = Directory.Exists(path);
        string name = System.IO.Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(name)) name = path;
        string ext = isDir ? "" : System.IO.Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        string meta = isDir ? "Carpeta" : DescribeFileSize(path);

        UIElement preview = BuildShelfPreview(path, isDir, ext);

        var title = new TextBlock
        {
            Text = name,
            Foreground = Brushes.White,
            FontSize = 10.5,
            LineHeight = 13,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            MaxWidth = 98,
            MaxHeight = 26,
            Margin = new Thickness(0, 6, 0, 0)
        };

        var sub = new TextBlock
        {
            Text = meta,
            Foreground = ShelfSubFg,
            FontSize = 9.5,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0)
        };

        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 6, 4, 4) };
        body.Children.Add(preview);
        body.Children.Add(title);
        body.Children.Add(sub);

        var card = new Border
        {
            Width = 106,
            Height = 100,
            CornerRadius = new CornerRadius(12),
            Background = ShelfCardBg,
            BorderBrush = ShelfCardBorder,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(3),
            Cursor = Cursors.Hand,
            ToolTip = $"{path}\nArrastra hacia afuera o haz doble clic para abrir"
        };

        var removeStyle = new Style(typeof(Button), (Style)FindResource("SmallIconButton"));
        removeStyle.Setters.Add(new Setter(BackgroundProperty, ShelfRemoveBg));
        removeStyle.Setters.Add(new Setter(VisibilityProperty, Visibility.Hidden));
        var hoverTrigger = new DataTrigger
        {
            Binding = new Binding(nameof(IsMouseOver)) { Source = card },
            Value = true
        };
        hoverTrigger.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible));
        removeStyle.Triggers.Add(hoverTrigger);

        var remove = new Button
        {
            Style = removeStyle,
            Width = 20,
            Height = 20,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 2, 0),
            ToolTip = Loc.T("Quitar del estante", "Remove from shelf"),
            Content = VectorIcon("CloseGeo", 9.5, Brushes.White, 2.6)
        };
        remove.Click += (_, ev) =>
        {
            ev.Handled = true;
            _shelfFiles.Remove(path);
            _shelfThumbs.Remove(path);
            _appIcons.Remove(path);
            RenderShelf();
            UpdateLiveIndicators();
        };

        var grid = new Grid();
        grid.Children.Add(body);
        grid.Children.Add(remove);
        card.Child = grid;

        card.MouseEnter += (_, _) => card.Background = ShelfCardHoverBg;
        card.MouseLeave += (_, _) => card.Background = ShelfCardBg;

        card.MouseLeftButtonDown += (_, ev) =>
        {
            if (ev.ClickCount == 2) { Launch(path); ev.Handled = true; return; }
            _shelfDragStart = ev.GetPosition(card);
            _shelfDragPath = path;
        };

        card.MouseMove += (_, ev) =>
        {
            if (ev.LeftButton != MouseButtonState.Pressed || _shelfDragPath != path) return;
            var pos = ev.GetPosition(card);
            if (Math.Abs(pos.X - _shelfDragStart.X) < 6 && Math.Abs(pos.Y - _shelfDragStart.Y) < 6) return;

            _shelfDragPath = null;
            _shelfDraggingOut = true;
            _collapseTimer.Stop();
            try
            {
                var data = new DataObject(DataFormats.FileDrop, new[] { path });
                DragDrop.DoDragDrop(card, data, DragDropEffects.Copy | DragDropEffects.Move);
            }
            catch (Exception error) { Log.Error("Estante: arrastrar archivo", error); }
            finally { _shelfDraggingOut = false; }
        };

        card.MouseLeftButtonUp += (_, _) => _shelfDragPath = null;
        return card;
    }

    private UIElement BuildShelfPreview(string path, bool isDir, string ext)
    {
        if (!isDir && LoadImageThumbnail(path) is { } thumb)
        {
            return new Border
            {
                Width = 80,
                Height = 40,
                CornerRadius = new CornerRadius(7),
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = new ImageBrush(thumb) { Stretch = Stretch.UniformToFill },
                BorderBrush = ShelfThumbBorder,
                BorderThickness = new Thickness(1)
            };
        }

        var box = new Grid { Height = 40, HorizontalAlignment = HorizontalAlignment.Center };
        if (isDir)
        {
            var folder = new Viewbox
            {
                Width = 34,
                Height = 34,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new Canvas
                {
                    Width = 24,
                    Height = 24,
                    Children =
                    {
                        new System.Windows.Shapes.Path
                        {
                            Data = (Geometry)FindResource("FolderGeo"),
                            Fill = ModeOn
                        }
                    }
                }
            };
            box.Children.Add(folder);
        }
        else if (AppIcon(path) is { } icon)
        {
            box.Children.Add(new Image
            {
                Source = icon,
                Width = 34,
                Height = 34,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        else
        {
            box.Children.Add(VectorIcon("FileGeo", 28, Brushes.White, 1.8));
        }

        if (!isDir && ext.Length is > 0 and <= 5)
        {
            box.Children.Add(new Border
            {
                Background = ShelfBadgeBg,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4, 1, 4, 1),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -10, 2),
                Child = new TextBlock
                {
                    Text = ext,
                    Foreground = Brushes.White,
                    FontSize = 8.5,
                    FontFamily = (FontFamily)FindResource("SFBold"),
                    FontWeight = FontWeights.Bold
                }
            });
        }
        return box;
    }

    private ImageSource? LoadImageThumbnail(string path)
    {
        if (!ImageExts.Contains(System.IO.Path.GetExtension(path))) return null;
        if (_shelfThumbs.TryGetValue(path, out var cached)) return cached;
        ImageSource? result = null;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 144;
            bmp.StreamSource = fs;
            bmp.EndInit();
            bmp.Freeze();
            result = bmp;
        }
        catch { }
        return _shelfThumbs[path] = result;
    }

    private static string DescribeFileSize(string path)
    {
        try { return FormatFileSize(new FileInfo(path).Length); }
        catch { return ""; }
    }

    internal static string FormatFileSize(long bytes)
    {
        var c = Loc.Culture;
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{(bytes / 1024.0).ToString("0.#", c)} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{(bytes / (1024.0 * 1024)).ToString("0.#", c)} MB";
        return $"{(bytes / (1024.0 * 1024 * 1024)).ToString("0.##", c)} GB";
    }
}
