using System;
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

        // Desinstalar (desde "Aplicaciones" de Windows)
        if (e.Args.Length > 0 && e.Args[0] == "--uninstall")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Installer.Uninstall();
            Shutdown();
            return;
        }

        // Aviso entre instancias: abrir Isla otra vez (menú Inicio) muestra sus Ajustes
        _openSettings = new EventWaitHandle(false, EventResetMode.AutoReset, "Isla.DynamicIsland.OpenSettings");

        // Solo una isla a la vez
        _mutex = new Mutex(true, "Isla.DynamicIsland.SingleInstance", out bool isNew);
        if (!isNew)
        {
            _openSettings.Set();
            Shutdown();
            return;
        }

        base.OnStartup(e);
        Installer.RegisterIfInstalled();
        var w = new MainWindow();
        MainWindow = w;
        w.Show();

        _wait = ThreadPool.RegisterWaitForSingleObject(_openSettings,
            (_, _) => Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.OpenSettings()),
            null, Timeout.Infinite, executeOnlyOnce: false);
        _started = true;
    }

    /// <summary>Apunta en el registro los errores que nadie atrapó.</summary>
    private void HookErrorLog()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Error no controlado (interfaz)", args.Exception);
            // Con la isla ya en marcha se sigue; si falla al arrancar se cierra, para no quedar invisible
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
