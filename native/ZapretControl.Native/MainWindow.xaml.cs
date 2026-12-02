using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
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
    private readonly ListEditorService _listEditor;
    private readonly HostsEditorService _hostsEditor;
    private readonly FilterService _filters;
    private readonly ProfileStore _profiles;
    private readonly DiagnosticService _diagnostics;
    private readonly EventLogService _events;
    private readonly StrategyTestService _testService;
    private readonly UpdateIntegrityService _updates;
    private readonly StartupService _startup;
    private readonly ConfigurationBackupService _configuration;
    private readonly CustomStrategyService _customStrategies;
    private readonly Forms.NotifyIcon _tray;
    private readonly Forms.ToolStripMenuItem _trayState;
    private readonly Forms.ToolStripMenuItem _trayToggle;
    private readonly DispatcherTimer _stateTimer;
    private bool _initializing = true;
    private bool _busy;
    private bool _allowExit;
    private bool _loadingText;
    private bool _listDirty;
    private bool _hostsDirty;
    private ListDefinition? _activeList;
    private CancellationTokenSource? _testCancellation;
    private ReleaseInfo? _appRelease;
    private ReleaseInfo? _zapretRelease;
    private string? _editingCustomStrategy;
    private IReadOnlyList<StrategyItem> _connectionStrategies = [];

    public MainWindow(string root, SettingsStore settings, ZapretRunner runner, string[] arguments)
    {
        _root = root;
        _settings = settings;
        _runner = runner;
        _listEditor = new ListEditorService(settings.Current.ZapretDir);
        _hostsEditor = new HostsEditorService(root, settings.Current.HostsBackupLimit);
        _filters = new FilterService(settings.Current.ZapretDir);
        _profiles = new ProfileStore(root, settings, _filters);
        _diagnostics = new DiagnosticService(settings.Current.ZapretDir);
        _events = new EventLogService(root, settings);
        _testService = new StrategyTestService(settings, runner, _events);
        _updates = new UpdateIntegrityService(root, _events);
        _startup = new StartupService();
        _configuration = new ConfigurationBackupService(settings, _profiles, _listEditor, _filters, _events);
        _customStrategies = new CustomStrategyService(settings.Current.ZapretDir);
        ThemeService.Apply(settings.Current, this);
        InitializeComponent();
        ApplyDensity();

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
        ReloadStrategyEditor();
        ListPicker.ItemsSource = ListEditorService.Definitions;
        ListPicker.SelectedIndex = 0;
        HostsPathText.Text = _hostsEditor.HostsPath;
        ReloadHostsBackups();
        ReloadProfiles();
        LoadFilters();
        ReloadTestStrategies();
        ReloadTestHistory();
        ScanIntegrity();
        _initializing = false;
        RefreshState();

        _runner.StateChanged += (_, _) => Dispatcher.Invoke(RefreshState);
        _stateTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => RefreshState(), Dispatcher);
        _stateTimer.Start();
        SystemEvents.UserPreferenceChanged += SystemAppearanceChanged;

    }

    private void SystemAppearanceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_settings.Current.Theme == "system")
            Dispatcher.Invoke(() => ThemeService.Apply(_settings.Current, this));
    }

    public async Task ApplyStartupBehaviorAsync()
    {
        if (_settings.Current.LaunchOnWindowsStartup)
        {
            try { await _startup.ApplyAsync(true); }
            catch (Exception exception) { _events.Append("settings", "Не удалось обновить задачу автозапуска", new { exception.Message }); }
        }
        if (_settings.Current.AutoStartStrategyOnLaunch && !_runner.IsRunning)
            await StartSelectedAsync();
    }

    private void LoadSettingsIntoControls()
    {
        LaunchOnStartupCheck.IsChecked = _settings.Current.LaunchOnWindowsStartup;
        AutoStartCheck.IsChecked = _settings.Current.AutoStartStrategyOnLaunch;
        StartMinimizedCheck.IsChecked = _settings.Current.StartMinimizedToTray;
        MinimizeOnCloseCheck.IsChecked = _settings.Current.MinimizeToTrayOnClose;
        ShowConsoleCheck.IsChecked = _settings.Current.ShowWinwsConsole;
        AutoRestartFiltersCheck.IsChecked = _settings.Current.AutoRestartOnFilterChange;
        DataPathText.Text = $"Общие настройки: {Path.Combine(_root, "app", "data")}\nРезервная копия перед миграцией: {Path.Combine(_root, "app", "data", "native-migration-backup")}";

        SelectByTag(EnginePicker, _settings.Current.PacketEngine);
        SelectByTag(ThemePicker, _settings.Current.Theme);
        SelectByTag(DensityPicker, _settings.Current.Density);
        UpdateAccentSelection();
    }

    private void ReloadStrategies()
    {
        _connectionStrategies = StrategyCatalog.Read(_settings.Current.ZapretDir, _settings.Current.PacketEngine);
        var selected = _connectionStrategies.FirstOrDefault(item =>
            item.FileName.Equals(_settings.Current.SelectedStrategy, StringComparison.OrdinalIgnoreCase)) ?? _connectionStrategies.FirstOrDefault();
        StrategyPicker.ItemsSource = _connectionStrategies;
        StrategyPicker.SelectedItem = selected;
        ApplyStrategyFilter(selected?.FileName);
    }

    private void ApplyStrategyFilter(string? selectedFile = null)
    {
        var query = StrategySearchText?.Text?.Trim() ?? "";
        var filtered = (string.IsNullOrWhiteSpace(query) ? _connectionStrategies : _connectionStrategies
            .Where(item => item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.FileName.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        ConnectionStrategyList.ItemsSource = filtered;
        ConnectionStrategyList.SelectedItem = filtered.FirstOrDefault(item =>
            item.FileName.Equals(selectedFile ?? _settings.Current.SelectedStrategy, StringComparison.OrdinalIgnoreCase));
        StrategyCountText.Text = $"Показано {filtered.Length} из {_connectionStrategies.Count}";
    }

    private void ReloadStrategyEditor(string? select = null)
    {
        var strategies = StrategyCatalog.Read(_settings.Current.ZapretDir, _settings.Current.PacketEngine);
        StrategyEditorSource.ItemsSource = strategies;
        StrategyEditorSource.SelectedItem = strategies.FirstOrDefault(item => item.FileName.Equals(select ?? _settings.Current.SelectedStrategy, StringComparison.OrdinalIgnoreCase))
            ?? strategies.FirstOrDefault();
    }

    private void StrategyEditorSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StrategyEditorSource.SelectedItem is not StrategyItem strategy) return;
        try
        {
            var source = _customStrategies.Read(strategy.FileName, _settings.Current.PacketEngine);
            StrategyEditorTitle.Text = source.Title;
            StrategyEditorArguments.Text = source.Arguments;
            _editingCustomStrategy = source.IsCustom ? source.FileName : null;
            DeleteCustomStrategyButton.IsEnabled = source.IsCustom;
        }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private void SaveCustomStrategyClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var saved = _customStrategies.Save(StrategyEditorTitle.Text, StrategyEditorArguments.Text,
                _settings.Current.PacketEngine, _editingCustomStrategy);
            _settings.Save(value => value.SelectedStrategy = saved);
            _profiles.SyncActiveSnapshot();
            ReloadStrategies();
            ReloadStrategyEditor(saved);
            ReloadTestStrategies();
            _events.Append("strategy", "Пользовательская стратегия сохранена", new { strategy = saved, engine = _settings.Current.PacketEngine });
        }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private void DeleteCustomStrategyClicked(object sender, RoutedEventArgs e)
    {
        if (_editingCustomStrategy is null) return;
        if (System.Windows.MessageBox.Show($"Удалить {_editingCustomStrategy}?", "Zapret Control", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            var removed = _editingCustomStrategy;
            _customStrategies.Delete(removed);
            var remaining = StrategyCatalog.Read(_settings.Current.ZapretDir, _settings.Current.PacketEngine);
            var fallback = remaining.FirstOrDefault(item => item.FileName.Equals("general (ALT11).bat", StringComparison.OrdinalIgnoreCase))?.FileName
                ?? remaining.FirstOrDefault()?.FileName ?? throw new InvalidOperationException("Не осталось доступных стратегий.");
            _settings.Save(value => value.SelectedStrategy = fallback);
            _profiles.ReplaceStrategyReferences(removed, fallback);
            _editingCustomStrategy = null;
            ReloadStrategies();
            ReloadStrategyEditor(fallback);
            ReloadProfiles();
            ReloadTestStrategies();
            _events.Append("strategy", "Пользовательская стратегия удалена", new { strategy = removed, fallback });
        }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private async void StartClicked(object sender, RoutedEventArgs e) => await StartSelectedAsync();
    private async void StopClicked(object sender, RoutedEventArgs e) => await StopAsync();
    private void RefreshClicked(object sender, RoutedEventArgs e) => RefreshState();

    private async Task StartSelectedAsync()
    {
        if (_busy || ConnectionStrategyList.SelectedItem is not StrategyItem strategy) return;
        await RunBusyAsync(async () =>
        {
            _settings.Save(value => value.SelectedStrategy = strategy.FileName);
            await _runner.StartAsync(strategy.FullPath, _settings.Current.ShowWinwsConsole);
            _events.Append("strategy", "Стратегия запущена", new { strategy = strategy.FileName, engine = _settings.Current.PacketEngine });
        });
    }

    private async Task StopAsync()
    {
        if (_busy) return;
        await RunBusyAsync(async () =>
        {
            await _runner.StopAsync();
            _events.Append("strategy", "Стратегия остановлена");
        });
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
        var testing = _testCancellation is not null;
        StatusTitle.Text = testing ? "Идёт проверка…" : _busy ? "Выполняется…" : running ? "Обход активен" : "Обход остановлен";
        StatusDescription.Text = (ConnectionStrategyList.SelectedItem as StrategyItem)?.DisplayName ?? "Стратегии не найдены";
        StatusDot.Background = (System.Windows.Media.Brush)FindResource(running ? "SuccessBrush" : "MutedBrush");
        PowerButton.IsEnabled = !_busy && !testing && (running || ConnectionStrategyList.SelectedItem is not null);
        PowerButtonRing.Background = (System.Windows.Media.Brush)FindResource(running ? "SuccessContainerBrush" : "SurfaceRaisedBrush");
        PowerButtonRing.CornerRadius = running ? new CornerRadius(62) : new CornerRadius(38);
        ConnectionStrategyList.IsEnabled = !_busy && !testing;
        StrategyPicker.IsEnabled = !_busy && !testing;
        RefreshConnectionSummary();
        EnginePicker.IsEnabled = !_busy && !testing && !running;
        _trayState.Text = running ? "Состояние: подключено" : "Состояние: отключено";
        _trayToggle.Text = testing ? "Идёт тестирование" : running ? "Остановить" : "Включить";
        _trayToggle.Enabled = !testing;
        _tray.Text = testing ? "Zapret Control — тестирование" : running ? "Zapret Control — подключено" : "Zapret Control — отключено";
    }

    private async void PowerClicked(object sender, RoutedEventArgs e)
    {
        if (_runner.IsRunning) await StopAsync();
        else await StartSelectedAsync();
    }

    private void StrategySearchChanged(object sender, TextChangedEventArgs e) => ApplyStrategyFilter();

    private void ConnectionStrategyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ConnectionStrategyList.SelectedItem is not StrategyItem strategy) return;
        StrategyPicker.SelectedItem = _connectionStrategies.FirstOrDefault(item => item.FileName.Equals(strategy.FileName, StringComparison.OrdinalIgnoreCase));
        if (!_initializing) _settings.Save(value => value.SelectedStrategy = strategy.FileName);
        StatusDescription.Text = strategy.DisplayName;
    }

    private async void ConnectionStrategyDoubleClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_runner.IsRunning) await StartSelectedAsync();
    }

    private void OpenFiltersClicked(object sender, RoutedEventArgs e) => ShowFilters(sender, e);
    private void OpenProfilesClicked(object sender, RoutedEventArgs e) => ShowProfiles(sender, e);

    private void RefreshConnectionSummary()
    {
        var game = _filters.ReadGameFilter();
        ConnectionGameFilterText.Text = game.Mode switch { "all" => "TCP + UDP", "tcp" => "TCP", "udp" => "UDP", _ => "Выкл" };
        ConnectionIpsetText.Text = _filters.ReadIpset().Mode switch { "loaded" => "Loaded", "any" => "Any", _ => "None" };
        ConnectionProfileText.Text = _profiles.Profiles.FirstOrDefault(item => item.Id == _settings.Current.ActiveProfileId)?.Name ?? "Основной";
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
        ReloadStrategyEditor();
        ReloadTestStrategies();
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
            value.AutoRestartOnFilterChange = AutoRestartFiltersCheck.IsChecked == true;
        });
    }

    private async void LaunchOnStartupChanged(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        var enabled = LaunchOnStartupCheck.IsChecked == true;
        try
        {
            await _startup.ApplyAsync(enabled);
            _settings.Save(value => value.LaunchOnWindowsStartup = enabled);
            _events.Append("settings", enabled ? "Включён автозапуск Windows" : "Выключен автозапуск Windows");
        }
        catch (Exception exception)
        {
            _initializing = true;
            LaunchOnStartupCheck.IsChecked = !enabled;
            _initializing = false;
            ShowWarning(exception.Message);
        }
    }

    private void ThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || ThemePicker.SelectedItem is not ComboBoxItem item || item.Tag is not string theme) return;
        _settings.Save(value => value.Theme = theme);
        ThemeService.Apply(_settings.Current, this);
        UpdateAccentSelection();
    }

    private void DensityChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || DensityPicker.SelectedItem is not ComboBoxItem item || item.Tag is not string density) return;
        _settings.Save(value => value.Density = density);
        ThemeService.Apply(_settings.Current, this);
        ApplyDensity();
    }

    private void ApplyDensity()
    {
        // Never scale the root visual: LayoutTransform made the viewport clip and
        // caused adjacent controls to overlap at non-default Windows DPI values.
        RootLayout.LayoutTransform = System.Windows.Media.Transform.Identity;
        MinWidth = 900;
        MinHeight = 620;
    }

    private void AccentClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || button.CommandParameter is not string accent) return;
        _settings.Save(value => value.Accent = accent);
        ThemeService.Apply(_settings.Current, this);
        UpdateAccentSelection();
    }

    private void UpdateAccentSelection()
    {
        if (AccentButtons is null) return;
        var selectedBrush = (System.Windows.Media.Brush)FindResource("TextBrush");
        foreach (var button in AccentButtons.Children.OfType<System.Windows.Controls.Button>())
            button.BorderBrush = string.Equals(button.CommandParameter?.ToString(), _settings.Current.Accent, StringComparison.OrdinalIgnoreCase)
                ? selectedBrush
                : System.Windows.Media.Brushes.Transparent;
    }

    private void ExportConfigurationClicked(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.SaveFileDialog
        {
            Filter = "Конфигурация Zapret Control (*.json)|*.json",
            FileName = $"zapret-control-config-{DateTime.Now:yyyy-MM-dd}.json",
            AddExtension = true,
        };
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        try
        {
            _configuration.Export(dialog.FileName);
            System.Windows.MessageBox.Show("Резервная копия конфигурации создана.", "Zapret Control", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private async void ImportConfigurationClicked(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.OpenFileDialog { Filter = "Конфигурация Zapret Control (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        if (System.Windows.MessageBox.Show("Импорт заменит текущие профили и применит настройки из копии. Продолжить?", "Zapret Control",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            if (_runner.IsRunning) await StopAsync();
            var result = _configuration.Import(dialog.FileName);
            _initializing = true;
            LoadSettingsIntoControls();
            ThemeService.Apply(_settings.Current, this);
            ApplyDensity();
            ReloadStrategies();
            ReloadStrategyEditor();
            ReloadProfiles();
            LoadFilters();
            ListPicker.Items.Refresh();
            ReloadTestStrategies();
            _initializing = false;
            System.Windows.MessageBox.Show($"Импорт завершён. Списки: {result.Lists}, профили: {result.Profiles}, пользовательские стратегии: {result.CustomStrategies}.",
                "Zapret Control", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            _initializing = false;
            ShowWarning(exception.Message);
        }
    }

    private void ReloadProfiles(string? selectedId = null)
    {
        var profiles = _profiles.Profiles;
        ProfilePicker.ItemsSource = profiles;
        var targetId = selectedId ?? _settings.Current.ActiveProfileId;
        ProfilePicker.SelectedItem = profiles.FirstOrDefault(item => item.Id == targetId) ?? profiles.FirstOrDefault();
    }

    private void ProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProfilePicker.SelectedItem is not UserProfile profile) return;
        ProfileTitle.Text = profile.Name + (profile.Id == _settings.Current.ActiveProfileId ? " · активен" : "");
        ProfileDescription.Text = string.IsNullOrWhiteSpace(profile.Description) ? "Без описания" : profile.Description;
        ProfileStrategy.Text = profile.Strategy;
        ProfileGameFilter.Text = $"{profile.GameFilterMode} · TCP {profile.GameFilterTcp} · UDP {profile.GameFilterUdp}";
        ProfileIpset.Text = profile.IpsetMode;
        DeleteProfileButton.IsEnabled = !profile.IsDefault;
    }

    private async void ActivateProfileClicked(object sender, RoutedEventArgs e)
    {
        if (ProfilePicker.SelectedItem is not UserProfile profile || _busy) return;
        var shouldRestart = _runner.IsRunning && _settings.Current.AutoRestartOnFilterChange;
        await RunBusyAsync(async () =>
        {
            if (shouldRestart) await _runner.StopAsync();
            var activated = _profiles.Activate(profile.Id);
            ReloadStrategies();
            ReloadProfiles(activated.Id);
            LoadFilters();
            if (shouldRestart && StrategyPicker.SelectedItem is StrategyItem strategy)
                await _runner.StartAsync(strategy.FullPath, _settings.Current.ShowWinwsConsole);
        });
    }

    private void CreateProfileClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var profile = _profiles.CreateFromCurrent(NewProfileName.Text);
            NewProfileName.Clear();
            ReloadProfiles(profile.Id);
        }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private void DeleteProfileClicked(object sender, RoutedEventArgs e)
    {
        if (ProfilePicker.SelectedItem is not UserProfile profile) return;
        if (System.Windows.MessageBox.Show($"Удалить профиль «{profile.Name}»?", "Zapret Control",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            _profiles.Delete(profile.Id);
            ReloadProfiles();
        }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private void LoadFilters()
    {
        var game = _filters.ReadGameFilter();
        SelectByTag(GameModePicker, game.Mode);
        GameTcpText.Text = game.TcpRange;
        GameUdpText.Text = game.UdpRange;
        var ipset = _filters.ReadIpset();
        SelectByTag(IpsetModePicker, ipset.Mode);
        IpsetMetaText.Text = $"Записей: {ipset.EntriesCount} · резервная база: {ipset.BackupEntriesCount}";
        var fakes = _filters.ReadFakes();
        DiscordFakePicker.ItemsSource = fakes.AvailableBins;
        GameFakePicker.ItemsSource = fakes.AvailableBins;
        DiscordFakePicker.SelectedItem = fakes.AvailableBins.FirstOrDefault(item => item.FileName == fakes.DiscordCurrent);
        GameFakePicker.SelectedItem = fakes.AvailableBins.FirstOrDefault(item => item.FileName == fakes.GameCurrent);
        FilterSaveState.Text = "";
    }

    private async void ApplyFiltersClicked(object sender, RoutedEventArgs e)
    {
        if (GameModePicker.SelectedItem is not ComboBoxItem gameItem || gameItem.Tag is not string gameMode ||
            IpsetModePicker.SelectedItem is not ComboBoxItem ipsetItem || ipsetItem.Tag is not string ipsetMode) return;
        if (FilterService.ValidatePorts(GameTcpText.Text) is null || FilterService.ValidatePorts(GameUdpText.Text) is null)
        {
            ShowWarning("Проверьте диапазоны TCP и UDP: допустимы числа 1–65535.");
            return;
        }
        var currentIpset = _filters.ReadIpset();
        if (ipsetMode == "loaded" && currentIpset.Mode != "loaded" && !currentIpset.HasBackup)
        {
            ShowWarning("Не найдена резервная база ipset-all.txt.backup.");
            return;
        }
        var shouldRestart = _runner.IsRunning && _settings.Current.AutoRestartOnFilterChange;
        await RunBusyAsync(async () =>
        {
            if (shouldRestart) await _runner.StopAsync();
            _filters.WriteGameFilter(gameMode, GameTcpText.Text, GameUdpText.Text);
            _filters.SwitchIpset(ipsetMode);
            if (DiscordFakePicker.SelectedItem is FakeBinItem discord) _filters.ReplaceFake("discord", discord.FileName);
            if (GameFakePicker.SelectedItem is FakeBinItem game) _filters.ReplaceFake("game", game.FileName);
            _profiles.SyncActiveSnapshot();
            LoadFilters();
            ReloadProfiles();
            FilterSaveState.Text = "Фильтры применены";
            if (shouldRestart && StrategyPicker.SelectedItem is StrategyItem strategy)
                await _runner.StartAsync(strategy.FullPath, _settings.Current.ShowWinwsConsole);
        });
    }

    private void ReloadFiltersClicked(object sender, RoutedEventArgs e) => LoadFilters();

    private static void SelectByTag(System.Windows.Controls.ComboBox comboBox, string tag)
    {
        comboBox.SelectedItem = comboBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag?.ToString(), tag, StringComparison.Ordinal));
    }

    private void ListChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingText || ListPicker.SelectedItem is not ListDefinition selected) return;
        if (_listDirty && _activeList is not null && !ConfirmDiscard("списка"))
        {
            _loadingText = true;
            ListPicker.SelectedItem = _activeList;
            _loadingText = false;
            return;
        }
        LoadList(selected);
    }

    private void LoadList(ListDefinition definition)
    {
        _loadingText = true;
        _activeList = definition;
        ListTextEditor.Text = _listEditor.Read(definition);
        ListFileName.Text = definition.FileName;
        ListMetaText.Text = $"{definition.Group} · {_listEditor.CountEntries(definition)} записей";
        _listDirty = false;
        SaveListButton.IsEnabled = false;
        ListSaveState.Text = "";
        _loadingText = false;
    }

    private void ListTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingText) return;
        _listDirty = true;
        SaveListButton.IsEnabled = true;
        ListSaveState.Text = "Есть несохранённые изменения";
    }

    private void SaveListClicked(object sender, RoutedEventArgs e)
    {
        if (_activeList is null) return;
        try
        {
            _listEditor.Save(_activeList, ListTextEditor.Text);
            LoadList(_activeList);
            ListSaveState.Text = "Сохранено";
        }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private void ReloadListClicked(object sender, RoutedEventArgs e)
    {
        if (_activeList is null || (_listDirty && !ConfirmDiscard("списка"))) return;
        LoadList(_activeList);
    }

    private void HostsTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingText) return;
        _hostsDirty = true;
        SaveHostsButton.IsEnabled = true;
        HostsSaveState.Text = "Есть несохранённые изменения";
    }

    private void LoadHosts()
    {
        _loadingText = true;
        HostsTextEditor.Text = _hostsEditor.Read();
        _hostsDirty = false;
        SaveHostsButton.IsEnabled = false;
        HostsSaveState.Text = "";
        _loadingText = false;
        ReloadHostsBackups();
    }

    private void SaveHostsClicked(object sender, RoutedEventArgs e)
    {
        var answer = System.Windows.MessageBox.Show(
            "Сохранить изменения системного файла Hosts? Перед записью будет создана резервная копия.",
            "Zapret Control", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            _hostsEditor.Save(HostsTextEditor.Text);
            LoadHosts();
            HostsSaveState.Text = "Сохранено, DNS-кэш очищен";
        }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private void ReloadHostsClicked(object sender, RoutedEventArgs e)
    {
        if (_hostsDirty && !ConfirmDiscard("Hosts")) return;
        LoadHosts();
    }

    private void RestoreHostsClicked(object sender, RoutedEventArgs e)
    {
        if (HostsBackupPicker.SelectedItem is not FileInfo backup) return;
        var answer = System.Windows.MessageBox.Show(
            $"Восстановить Hosts из {backup.Name}? Текущее содержимое также будет сохранено.",
            "Zapret Control", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            _hostsEditor.Restore(backup.Name);
            LoadHosts();
            HostsSaveState.Text = "Резервная копия восстановлена";
        }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private void ReloadHostsBackups()
    {
        HostsBackupPicker.ItemsSource = _hostsEditor.Backups();
        HostsBackupPicker.SelectedIndex = HostsBackupPicker.Items.Count > 0 ? 0 : -1;
    }

    private bool ConfirmDiscard(string section) => System.Windows.MessageBox.Show(
        $"Отменить несохранённые изменения {section}?", "Zapret Control",
        MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private static void ShowWarning(string message) => System.Windows.MessageBox.Show(
        message, "Zapret Control", MessageBoxButton.OK, MessageBoxImage.Warning);

    private void ReloadTestStrategies()
    {
        var strategies = StrategyCatalog.Read(_settings.Current.ZapretDir, _settings.Current.PacketEngine);
        TestStrategiesList.ItemsSource = strategies;
        TestStrategiesList.SelectedItems.Clear();
        var current = strategies.FirstOrDefault(item => item.FileName.Equals(_settings.Current.SelectedStrategy, StringComparison.OrdinalIgnoreCase));
        if (current is not null) TestStrategiesList.SelectedItems.Add(current);
    }

    private void ReloadTestHistory()
    {
        TestHistoryPicker.ItemsSource = _testService.History();
        TestHistoryPicker.SelectedIndex = TestHistoryPicker.Items.Count > 0 ? 0 : -1;
    }

    private async void StartTestsClicked(object sender, RoutedEventArgs e)
    {
        if (_testCancellation is not null) return;
        var selected = TestStrategiesList.SelectedItems.Cast<StrategyItem>().ToArray();
        if (selected.Length == 0) { ShowWarning("Выберите хотя бы одну стратегию."); return; }
        _testCancellation = new CancellationTokenSource();
        RefreshState();
        StartTestsButton.IsEnabled = false;
        StopTestsButton.IsEnabled = true;
        TestStrategiesList.IsEnabled = false;
        TestResultsList.ItemsSource = null;
        var progress = new Progress<StrategyTestProgress>(value =>
        {
            TestProgressBar.Value = value.Percentage;
            TestProgressText.Text = value.Strategy is null
                ? value.Phase
                : $"{value.Phase}: {value.Strategy} · {value.Completed}/{value.Total}";
        });
        try
        {
            var result = await _testService.RunAsync(selected, progress, _testCancellation.Token);
            TestResultsList.ItemsSource = result.Results.OrderByDescending(item => item.Score).ThenBy(item => item.AveragePingMs ?? int.MaxValue);
            TestProgressText.Text = $"Готово. Отчёт: {result.SavedFile}";
            TestProgressBar.Value = 100;
            ReloadTestHistory();
        }
        catch (OperationCanceledException)
        {
            TestProgressText.Text = "Тестирование остановлено";
        }
        catch (Exception exception)
        {
            TestProgressText.Text = "Тестирование завершилось с ошибкой";
            ShowWarning(exception.Message);
        }
        finally
        {
            _testCancellation.Dispose();
            _testCancellation = null;
            StartTestsButton.IsEnabled = true;
            StopTestsButton.IsEnabled = false;
            TestStrategiesList.IsEnabled = true;
            RefreshState();
        }
    }

    private void StopTestsClicked(object sender, RoutedEventArgs e) => _testCancellation?.Cancel();
    private void SelectAllTestsClicked(object sender, RoutedEventArgs e) => TestStrategiesList.SelectAll();
    private void ClearTestSelectionClicked(object sender, RoutedEventArgs e) => TestStrategiesList.UnselectAll();

    private void OpenTestReportClicked(object sender, RoutedEventArgs e)
    {
        if (TestHistoryPicker.SelectedItem is not FileInfo report) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(report.FullName) { UseShellExecute = true }); }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private async void RunDiagnosticsClicked(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        ToolsStatusText.Text = "Выполняется диагностика…";
        await RunBusyAsync(async () =>
        {
            var checks = await _diagnostics.RunAsync();
            DiagnosticsList.ItemsSource = checks;
            ToolsStatusText.Text = $"Проверок выполнено: {checks.Count}. Предупреждений: {checks.Count(item => item.Status != "ok")}.";
            _events.Append("diagnostics", "Выполнена диагностика", new { checks = checks.Count });
        });
    }

    private async void FixWinDivertClicked(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show(
                "Остановить и удалить конфликтующие службы Zapret, GoodbyeDPI и WinDivert? Текущая стратегия также будет остановлена.",
                "Zapret Control", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await RunBusyAsync(async () =>
        {
            ToolsStatusText.Text = await _diagnostics.FixWinDivertConflictsAsync();
            _events.Append("diagnostics", "Выполнено освобождение WinDivert", new { result = ToolsStatusText.Text });
        });
    }

    private async void EnableTimestampsClicked(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync(async () =>
        {
            ToolsStatusText.Text = await _diagnostics.EnableTimestampsAsync();
            _events.Append("system", "Включены TCP Timestamps");
        });
    }

    private async void ClearDiscordCacheClicked(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show("Закрыть Discord и очистить его кэш?", "Zapret Control",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunBusyAsync(async () =>
        {
            ToolsStatusText.Text = await _diagnostics.ClearDiscordCacheAsync();
            _events.Append("system", "Очищен кэш Discord", new { result = ToolsStatusText.Text });
        });
    }

    private void OpenZapretFolderClicked(object sender, RoutedEventArgs e)
    {
        try { _diagnostics.OpenZapretFolder(); }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private void EventLogExpanded(object sender, RoutedEventArgs e) => EventLogList.ItemsSource = _events.Read();

    private async void CheckAppUpdateClicked(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync(async () =>
        {
            AppUpdateText.Text = "Проверка обновления…";
            _appRelease = await _updates.CheckAppUpdateAsync();
            AppUpdateText.Text = $"{_appRelease.Summary}\n{_appRelease.Name}";
            DownloadAppUpdateButton.IsEnabled = true;
            _events.Append("update", "Проверено обновление программы", new { _appRelease.Version, _appRelease.UpdateAvailable });
        });
    }

    private void DownloadAppUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_appRelease is null) return;
        try { _updates.DownloadInstaller(_appRelease); }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private async void CheckZapretUpdateClicked(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync(async () =>
        {
            ZapretUpdateText.Text = "Проверка релиза Flowseal…";
            _zapretRelease = await _updates.CheckZapretUpdateAsync();
            ZapretUpdateText.Text = $"Последний релиз: {_zapretRelease.Version}\n{_zapretRelease.Name}";
            OpenZapretReleaseButton.IsEnabled = true;
            _events.Append("update", "Проверено обновление Zapret", new { _zapretRelease.Version });
        });
    }

    private void OpenZapretReleaseClicked(object sender, RoutedEventArgs e)
    {
        if (_zapretRelease is null) return;
        try { _updates.OpenRelease(_zapretRelease); }
        catch (Exception exception) { ShowWarning(exception.Message); }
    }

    private void ScanIntegrityClicked(object sender, RoutedEventArgs e) => ScanIntegrity();

    private void ScanIntegrity()
    {
        var items = _updates.Scan();
        IntegrityList.ItemsSource = items;
        IntegrityList.SelectedItems.Clear();
        foreach (var missing in items.Where(item => item.Essential && !item.Exists)) IntegrityList.SelectedItems.Add(missing);
        var missingCount = items.Count(item => !item.Exists);
        IntegrityStatusText.Text = missingCount == 0 ? "Все файлы на месте" : $"Отсутствует: {missingCount}";
    }

    private async void RestoreIntegrityClicked(object sender, RoutedEventArgs e)
    {
        var selected = IntegrityList.SelectedItems.Cast<IntegrityItem>().Where(item => !item.Exists).ToArray();
        if (selected.Length == 0) { ShowWarning("Выберите отсутствующие файлы для восстановления."); return; }
        if (System.Windows.MessageBox.Show($"Восстановить выбранные файлы ({selected.Length}) из репозитория?", "Zapret Control",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunBusyAsync(async () =>
        {
            IntegrityStatusText.Text = "Восстановление…";
            var restored = await _updates.RestoreAsync(selected.Select(item => item.RelativePath).ToArray());
            IntegrityStatusText.Text = $"Восстановлено: {restored.Count}";
            ScanIntegrity();
            ReloadStrategies();
            ReloadTestStrategies();
        });
    }

    private void HidePages()
    {
        foreach (var navigation in new[] { ConnectionNavigation, TestsNavigation, FiltersNavigation, ProfilesNavigation, ListsNavigation, HostsNavigation, ToolsNavigation, SettingsNavigation, AboutNavigation })
            navigation.Tag = null;
        ConnectionPage.Visibility = Visibility.Collapsed;
        ProfilesPage.Visibility = Visibility.Collapsed;
        FiltersPage.Visibility = Visibility.Collapsed;
        ListsPage.Visibility = Visibility.Collapsed;
        HostsPage.Visibility = Visibility.Collapsed;
        TestsPage.Visibility = Visibility.Collapsed;
        ToolsPage.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Collapsed;
        AboutPage.Visibility = Visibility.Collapsed;
    }

    private void ShowConnection(object sender, RoutedEventArgs e)
    {
        HidePages();
        ConnectionPage.Visibility = Visibility.Visible;
        ConnectionNavigation.Tag = "active";
    }

    private void ShowProfiles(object sender, RoutedEventArgs e)
    {
        HidePages();
        ProfilesPage.Visibility = Visibility.Visible;
        ProfilesNavigation.Tag = "active";
        ReloadProfiles((ProfilePicker.SelectedItem as UserProfile)?.Id);
    }

    private void ShowFilters(object sender, RoutedEventArgs e)
    {
        HidePages();
        FiltersPage.Visibility = Visibility.Visible;
        FiltersNavigation.Tag = "active";
        LoadFilters();
    }

    private void ShowLists(object sender, RoutedEventArgs e)
    {
        HidePages();
        ListsPage.Visibility = Visibility.Visible;
        ListsNavigation.Tag = "active";
        if (_activeList is null && ListPicker.SelectedItem is ListDefinition selected) LoadList(selected);
    }

    private void ShowHosts(object sender, RoutedEventArgs e)
    {
        HidePages();
        HostsPage.Visibility = Visibility.Visible;
        HostsNavigation.Tag = "active";
        if (!_hostsDirty && string.IsNullOrEmpty(HostsTextEditor.Text)) LoadHosts();
    }

    private void ShowTests(object sender, RoutedEventArgs e)
    {
        HidePages();
        TestsPage.Visibility = Visibility.Visible;
        TestsNavigation.Tag = "active";
        ReloadTestHistory();
    }

    private void ShowTools(object sender, RoutedEventArgs e)
    {
        HidePages();
        ToolsPage.Visibility = Visibility.Visible;
        ToolsNavigation.Tag = "active";
    }

    private void ShowSettings(object sender, RoutedEventArgs e)
    {
        HidePages();
        SettingsPage.Visibility = Visibility.Visible;
        SettingsNavigation.Tag = "active";
    }

    private void ShowAbout(object sender, RoutedEventArgs e)
    {
        HidePages();
        AboutPage.Visibility = Visibility.Visible;
        AboutNavigation.Tag = "active";
        ScanIntegrity();
    }

    private void TitleBarMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) ToggleMaximize();
        else if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed) DragMove();
    }

    private void MinimizeWindowClicked(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeWindowClicked(object sender, RoutedEventArgs e) => ToggleMaximize();
    private void CloseWindowClicked(object sender, RoutedEventArgs e) => Close();
    private void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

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
            if ((_listDirty || _hostsDirty) && System.Windows.MessageBox.Show(
                    "Выйти и отменить несохранённые изменения?", "Zapret Control",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            _allowExit = true;
            _testCancellation?.Cancel();
            _stateTimer.Stop();
            await _runner.ShutdownAsync();
            _tray.Visible = false;
            _tray.Dispose();
            System.Windows.Application.Current.Shutdown();
        }).Task.Unwrap();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowExit)
        {
            e.Cancel = true;
            if (_settings.Current.MinimizeToTrayOnClose) Hide();
            else _ = ExitFromTrayAsync();
            return;
        }
        SystemEvents.UserPreferenceChanged -= SystemAppearanceChanged;
        _tray.Visible = false;
        _tray.Dispose();
        base.OnClosing(e);
    }
}
