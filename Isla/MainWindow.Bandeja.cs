using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Media.Control;
using Windows.Storage.Streams;
using IAsyncOperationBool = Windows.Foundation.IAsyncOperation<bool>;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace Isla;

using Session = GlobalSystemMediaTransportControlsSession;
using SessionManager = GlobalSystemMediaTransportControlsSessionManager;
using PlaybackStatus = GlobalSystemMediaTransportControlsSessionPlaybackStatus;

public partial class MainWindow
{
    // ───────────────────────── Bandeja y menú ─────────────────────────

    private void SetupTray()
    {
        var menu = new WF.ContextMenuStrip();
        var settingsItem = new WF.ToolStripMenuItem("Ajustes…");
        settingsItem.Font = new SD.Font(settingsItem.Font, SD.FontStyle.Bold);
        settingsItem.Click += (_, _) => OpenSettings();
        menu.Items.Add(settingsItem);
        var timerMenu = new WF.ToolStripMenuItem("Temporizador");
        foreach (int m in new[] { 1, 5, 10, 15, 25, 30, 45, 60 })
        {
            int minutes = m;
            timerMenu.DropDownItems.Add(minutes == 1 ? "1 minuto" : $"{minutes} minutos", null, (_, _) => StartTimer(TimeSpan.FromMinutes(minutes)));
        }
        timerMenu.DropDownItems.Add(new WF.ToolStripSeparator());
        var cancelTimer = new WF.ToolStripMenuItem("Cancelar temporizador");
        cancelTimer.Click += (_, _) => CancelTimer();
        timerMenu.DropDownItems.Add(cancelTimer);
        timerMenu.DropDownOpening += (_, _) => cancelTimer.Enabled = TimerRunning;
        menu.Items.Add(timerMenu);
        menu.Items.Add(new WF.ToolStripSeparator());
        _autoStartItem = new WF.ToolStripMenuItem("Iniciar con Windows") { CheckOnClick = true, Checked = IsAutoStart() };
        _autoStartItem.Click += (_, _) => SetAutoStart(_autoStartItem.Checked);
        menu.Items.Add(_autoStartItem);
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add("Salir", null, (_, _) => Close());

        _tray = new WF.NotifyIcon
        {
            Text = "Isla",
            Icon = MakeTrayIcon(),
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.MouseClick += (_, e) => { if (e.Button == WF.MouseButtons.Left) OpenSettings(); };
    }

    private void Island_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_tray?.ContextMenuStrip == null) return;
        _autoStartItem!.Checked = IsAutoStart();
        _tray.ContextMenuStrip.Show(WF.Cursor.Position);
        e.Handled = true;
    }

    private static SD.Icon MakeTrayIcon()
    {
        using var bmp = new SD.Bitmap(32, 32);
        using (var g = SD.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
            using var path = new SD.Drawing2D.GraphicsPath();
            var rect = new SD.RectangleF(1, 9, 30, 14);
            path.AddArc(rect.Left, rect.Top, 14, 14, 90, 180);
            path.AddArc(rect.Right - 14, rect.Top, 14, 14, 270, 180);
            path.CloseFigure();
            using var fill = new SD.SolidBrush(SD.Color.Black);
            using var pen = new SD.Pen(SD.Color.FromArgb(200, 255, 255, 255), 1.5f);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
            using var dot = new SD.SolidBrush(SD.Color.White);
            g.FillEllipse(dot, 21, 13, 6, 6);
        }
        IntPtr h = bmp.GetHicon();
        try { using var tmp = SD.Icon.FromHandle(h); return (SD.Icon)tmp.Clone(); }
        finally { Native.DestroyIcon(h); }
    }

    internal static bool IsAutoStart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(AutoStartKey);
        return key?.GetValue(AutoStartName) != null;
    }

    internal static void SetAutoStart(bool enable)
    {
        using var key = Registry.CurrentUser.OpenSubKey(AutoStartKey, writable: true);
        if (key == null) return;
        if (enable && Environment.ProcessPath != null)
            key.SetValue(AutoStartName, $"\"{Environment.ProcessPath}\"");
        else
            key.DeleteValue(AutoStartName, throwOnMissingValue: false);
    }
}
