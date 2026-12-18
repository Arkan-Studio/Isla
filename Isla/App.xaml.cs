using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Isla;

public partial class App : Application
{
    private Mutex? _mutex;
    private EventWaitHandle? _openSettings;
    private RegisteredWaitHandle? _wait;
    private bool _started;

    protected override void OnStartup(StartupEventArgs e)
    {
        HookErrorLog();
        Loc.Apply(Settings.Current.Language);

        if (e.Args.Length > 0 && e.Args[0] == Installer.ElevatedInstallArg)
        {
            // Copia elevada lanzada por el instalador: sin ventana, devuelve 0 si todo salió bien.
            int installerPid = e.Args.Length > 1 && int.TryParse(e.Args[1], out int pid) ? pid : -1;
            Shutdown(Installer.RunElevatedInstall(installerPid));
            return;
        }

        if (e.Args.Length > 0 && e.Args[0] == "--uninstall")
        {
            base.OnStartup(e);
            var uninstall = new InstallerWindow(InstallerMode.Uninstall);
            MainWindow = uninstall;
            uninstall.Show();
            _started = true;
            return;
        }

        if (e.Args.Length > 0 && e.Args[0] == "--preview-installer")
        {
            base.OnStartup(e);
            var preview = new InstallerWindow(InstallerMode.PreviewInstall);
            MainWindow = preview;
            preview.Show();
            _started = true;
            return;
        }

        if (e.Args.Length > 0 && e.Args[0] == "--preview-uninstall")
        {
            base.OnStartup(e);
            var preview = new InstallerWindow(InstallerMode.PreviewUninstall);
            MainWindow = preview;
            preview.Show();
            _started = true;
            return;
        }

        if (e.Args.Length > 0 && e.Args[0] == "--preview-feedback")
        {
            base.OnStartup(e);
            var preview = new SettingsWindow("feedback");
            MainWindow = preview;
            preview.Show();
            _started = true;
            return;
        }

        if (Installer.ShouldRunInstaller(e.Args, Environment.ProcessPath))
        {
            base.OnStartup(e);
            Window setup = e.Args.Contains(Installer.UpdateArg) && Installer.IsAlreadyInstalled()
                ? new UpdaterWindow(e.Args)
                : new InstallerWindow(InstallerMode.Install);
            MainWindow = setup;
            setup.Show();
            _started = true;
            return;
        }

        if (e.Args.Length > 1 && e.Args[0] == "--watch" && int.TryParse(e.Args[1], out int watched))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Watchdog.Run(watched);
            Shutdown();
            return;
        }

        _openSettings = new EventWaitHandle(false, EventResetMode.AutoReset, "Isla.DynamicIsland.OpenSettings");

        _mutex = new Mutex(true, "Isla.DynamicIsland.SingleInstance", out bool isNew);
        if (!isNew)
        {
            // Esta copia la abrió el usuario: cede a la que ya corre el permiso para traer los ajustes al frente.
            Native.AllowSetForegroundWindow(Native.ASFW_ANY);
            _openSettings.Set();
            Shutdown();
            return;
        }

        base.OnStartup(e);
        Installer.RegisterIfInstalled();
        _ = Task.Run(Installer.CleanStaleBundleExtractions);
        var w = new MainWindow();
        MainWindow = w;
        w.Show();
        Watchdog.Start();

        _wait = ThreadPool.RegisterWaitForSingleObject(_openSettings,
            (_, _) => Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.OpenSettings()),
            null, Timeout.Infinite, executeOnlyOnce: false);
        _started = true;
    }

    private void HookErrorLog()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Error no controlado (interfaz)", args.Exception);
            args.Handled = _started;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception error) Log.Error("Error no controlado", error);
        };
        TaskScheduler.UnobservedTaskException += (_, args) => Log.Error("Error en una tarea", args.Exception);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _wait?.Unregister(null);
        _openSettings?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
