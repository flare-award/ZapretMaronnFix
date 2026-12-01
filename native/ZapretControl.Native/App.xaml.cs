using System.Threading;
using System.Windows;

namespace ZapretControl.Native;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstance = new Mutex(true, @"Local\ZapretControlSingleInstanceMutex", out var createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show("Zapret Control уже запущен. Откройте его из системного трея.", "Zapret Control",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            System.Windows.MessageBox.Show($"Непредвиденная ошибка: {args.Exception.Message}", "Zapret Control",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var root = Services.InstallationLocator.FindRoot();
        var compatibility = new Services.DataCompatibilityService(root);
        compatibility.CreateSafetySnapshot();

        var settings = new Services.SettingsStore(root);
        var runner = new Services.ZapretRunner();
        var window = new MainWindow(root, settings, runner, e.Args);
        MainWindow = window;

        if (!settings.Current.StartMinimizedToTray && !e.Args.Any(a => a is "--minimized" or "--startup"))
            window.Show();

        Dispatcher.BeginInvoke(async () => await window.ApplyStartupBehaviorAsync());
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
