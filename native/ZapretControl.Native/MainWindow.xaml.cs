using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using ZapretControl.Native.Models;
using ZapretControl.Native.Services;

namespace ZapretControl.Native;

public partial class MainWindow : Window
{
    private readonly string _root;
    private readonly SettingsStore _settings;
    private readonly ZapretRunner _runner;
    private readonly Forms.NotifyIcon _tray;
    private readonly Forms.ToolStripMenuItem _trayState;
    private readonly Forms.ToolStripMenuItem _trayToggle;
    private readonly DispatcherTimer _stateTimer;
    private bool _initializing = true;
    private bool _busy;
    private bool _allowExit;

    public MainWindow(string root, SettingsStore settings, ZapretRunner runner, string[] arguments)
    {
        _root = root;
        _settings = settings;
        _runner = runner;
        InitializeComponent();

        _trayState = new Forms.ToolStripMenuItem("Состояние: отключено") { Enabled = false };
        _trayToggle = new Forms.ToolStripMenuItem("Включить", null, async (_, _) => await ToggleFromTrayAsync());
        var open = new Forms.ToolStripMenuItem("Открыть Zapret Control", null, (_, _) => Dispatcher.Invoke(ShowAndActivate));
        var exit = new Forms.ToolStripMenuItem("Выход", null, async (_, _) => await ExitFromTrayAsync());
        var menu = new Forms.ContextMenuStrip();
        menu.Items.AddRange([open, new Forms.ToolStripSeparator(), _trayState, _trayToggle, new Forms.ToolStripSeparator(), exit]);

        _tray = new Forms.NotifyIcon
        {
            Text = "Zapret Control",
            Icon = Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => Dispatcher.Invoke(ShowAndActivate);

        LoadSettingsIntoControls();
        ReloadStrategies();
        _initializing = false;
        RefreshState();

        _runner.StateChanged += (_, _) => Dispatcher.Invoke(RefreshState);
        _stateTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => RefreshState(), Dispatcher);
        _stateTimer.Start();

    }

    public async Task ApplyStartupBehaviorAsync()
    {
        if (_settings.Current.AutoStartStrategyOnLaunch && !_runner.IsRunning)
            await StartSelectedAsync();
    }

    private void LoadSettingsIntoControls()
    {
        AutoStartCheck.IsChecked = _settings.Current.AutoStartStrategyOnLaunch;
        StartMinimizedCheck.IsChecked = _settings.Current.StartMinimizedToTray;
        MinimizeOnCloseCheck.IsChecked = _settings.Current.MinimizeToTrayOnClose;
        ShowConsoleCheck.IsChecked = _settings.Current.ShowWinwsConsole;
        DataPathText.Text = $"Общие настройки: {Path.Combine(_root, "app", "data")}\nРезервная копия перед миграцией: {Path.Combine(_root, "app", "data", "native-migration-backup")}";

        foreach (var item in EnginePicker.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), _settings.Current.PacketEngine, StringComparison.Ordinal))
            {
                EnginePicker.SelectedItem = item;
                break;
            }
        }
    }

    private void ReloadStrategies()
    {
        var strategies = StrategyCatalog.Read(_settings.Current.ZapretDir, _settings.Current.PacketEngine);
        StrategyPicker.ItemsSource = strategies;
        StrategyPicker.SelectedItem = strategies.FirstOrDefault(item =>
            item.FileName.Equals(_settings.Current.SelectedStrategy, StringComparison.OrdinalIgnoreCase)) ?? strategies.FirstOrDefault();
    }

    private async void StartClicked(object sender, RoutedEventArgs e) => await StartSelectedAsync();
    private async void StopClicked(object sender, RoutedEventArgs e) => await StopAsync();
    private void RefreshClicked(object sender, RoutedEventArgs e) => RefreshState();

    private async Task StartSelectedAsync()
    {
        if (_busy || StrategyPicker.SelectedItem is not StrategyItem strategy) return;
        await RunBusyAsync(async () =>
        {
            _settings.Save(value => value.SelectedStrategy = strategy.FileName);
            await _runner.StartAsync(strategy.FullPath, _settings.Current.ShowWinwsConsole);
        });
    }

    private async Task StopAsync()
    {
        if (_busy) return;
        await RunBusyAsync(() => _runner.StopAsync());
    }

    private async Task RunBusyAsync(Func<Task> action)
    {
        _busy = true;
        RefreshState();
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            System.Windows.MessageBox.Show(exception.Message, "Zapret Control", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _busy = false;
            RefreshState();
        }
    }

    private void RefreshState()
    {
        var running = _runner.IsRunning;
        StatusTitle.Text = _busy ? "Выполняется…" : running ? "Подключено" : "Отключено";
        StatusDescription.Text = running
            ? $"Активен движок {_settings.Current.PacketEngine}"
            : "Выберите стратегию и включите подключение";
        StatusDot.Background = new System.Windows.Media.SolidColorBrush(
            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(running ? "#64D98B" : "#747A86"));
        StartButton.IsEnabled = !_busy && !running && StrategyPicker.SelectedItem is not null;
        StopButton.IsEnabled = !_busy && running;
        StrategyPicker.IsEnabled = !_busy && !running;
        EnginePicker.IsEnabled = !_busy && !running;
        _trayState.Text = running ? "Состояние: подключено" : "Состояние: отключено";
        _trayToggle.Text = running ? "Остановить" : "Включить";
        _tray.Text = running ? "Zapret Control — подключено" : "Zapret Control — отключено";
    }

    private void StrategyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || StrategyPicker.SelectedItem is not StrategyItem strategy) return;
        _settings.Save(value => value.SelectedStrategy = strategy.FileName);
    }

    private void EngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || EnginePicker.SelectedItem is not ComboBoxItem item || item.Tag is not string engine) return;
        _settings.Save(value => value.PacketEngine = engine);
        ReloadStrategies();
    }

    private void SettingChanged(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _settings.Save(value =>
        {
            value.AutoStartStrategyOnLaunch = AutoStartCheck.IsChecked == true;
            value.StartMinimizedToTray = StartMinimizedCheck.IsChecked == true;
            value.MinimizeToTrayOnClose = MinimizeOnCloseCheck.IsChecked == true;
            value.ShowWinwsConsole = ShowConsoleCheck.IsChecked == true;
        });
    }

    private void ShowConnection(object sender, RoutedEventArgs e)
    {
        ConnectionPage.Visibility = Visibility.Visible;
        SettingsPage.Visibility = Visibility.Collapsed;
        ConnectionNavigation.Background = (System.Windows.Media.Brush)FindResource("SurfaceRaisedBrush");
        SettingsNavigation.Background = (System.Windows.Media.Brush)FindResource("SurfaceRaisedBrush");
    }

    private void ShowSettings(object sender, RoutedEventArgs e)
    {
        ConnectionPage.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Visible;
    }

    private void ShowAndActivate()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private async Task ToggleFromTrayAsync()
    {
        await Dispatcher.InvokeAsync(async () =>
        {
            if (_runner.IsRunning) await StopAsync();
            else await StartSelectedAsync();
        }).Task.Unwrap();
    }

    private async Task ExitFromTrayAsync()
    {
        await Dispatcher.InvokeAsync(async () =>
        {
            _allowExit = true;
            _stateTimer.Stop();
            await _runner.ShutdownAsync();
            _tray.Visible = false;
            _tray.Dispose();
            System.Windows.Application.Current.Shutdown();
        }).Task.Unwrap();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowExit && _settings.Current.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        _tray.Visible = false;
        _tray.Dispose();
        base.OnClosing(e);
    }
}
