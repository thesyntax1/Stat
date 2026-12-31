using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using StatMonitor.Models;
using StatMonitor.Services;
using StatMonitor.Telemetry;

namespace StatMonitor.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly ISystemMonitor _monitor;
    private readonly ISettingsService _settingsService;
    private readonly IAlertHistoryService _alertHistory;
    private readonly ITelemetryRepository _telemetryRepository;
    private readonly DispatcherTimer _timer;
    private readonly CancellationTokenSource _cts = new();
    private readonly HashSet<string> _activeThresholds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _knownListeners = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _knownUnknownConnections = new(StringComparer.OrdinalIgnoreCase);
    private bool _networkBaselineInitialized;
    private DateTime _lastTelemetryStorageAttempt = DateTime.MinValue;
    private DateTime _lastTelemetryPruneAttempt = DateTime.MinValue;

    private SystemSnapshot? _snapshot;
    private SystemInfoSnapshot? _systemInfo;
    private AppSettings _settings = new();
    private int _refreshInProgress;
    private bool _initialized;
    private bool _disposed;

    private string _currentPage = "Dashboard";
    private string _connectionStatus = "Başlatılıyor…";
    private string _statusMessage = "İlk örnek bekleniyor…";
    private string _telemetryStorageStatus = "Kalıcı telemetri hazırlanıyor…";
    private DateTime _lastUpdated = DateTime.Now;
    private double _cpuPercent;
    private int _cpuCoreCount;
    private string _cpuFrequencyText = "Frekans: N/A";
    private double _memoryPercent;
    private string _memorySummary = "RAM verisi bekleniyor";
    private double _diskPercent;
    private string _diskSummary = "Disk verisi bekleniyor";
    private double _temperature = double.NaN;
    private double _networkChartMaximum = 100;
    private string _networkReceiveText = "N/A";
    private string _networkSendText = "N/A";
    private string _networkSummary = "Ağ verisi bekleniyor";
    private int _networkAdapterCount;
    private string _networkLinkSpeedText = "N/A";
    private string _processFilter = string.Empty;
    private bool _backgroundOnly;
    private ProcessSnapshot? _selectedProcess;
    private string _connectionFilter = string.Empty;
    private string _connectionKindFilter = "All";
    private string _connectionProtocolFilter = "All";
    private string _connectionStateFilter = "All";
    private int? _connectionProcessIdFilter;
    private string _alertFilter = string.Empty;
    private string _alertSeverityFilter = "All";

    public MainViewModel()
        : this(
            new WmiSystemMonitor(),
            new SettingsService(),
            new AlertHistoryService(),
            new SqliteTelemetryRepository())
    {
    }

    internal MainViewModel(
        ISystemMonitor monitor,
        ISettingsService settingsService,
        IAlertHistoryService? alertHistoryService = null,
        ITelemetryRepository? telemetryRepository = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _alertHistory = alertHistoryService ?? new AlertHistoryService();
        _telemetryRepository = telemetryRepository ?? new SqliteTelemetryRepository();

        FilteredProcesses = CollectionViewSource.GetDefaultView(Processes);
        FilteredProcesses.Filter = ProcessFilterPredicate;
        FilteredConnections = CollectionViewSource.GetDefaultView(Connections);
        FilteredConnections.Filter = ConnectionFilterPredicate;
        FilteredAlerts = CollectionViewSource.GetDefaultView(Alerts);
        FilteredAlerts.Filter = AlertFilterPredicate;

        _timer = new DispatcherTimer();
        _timer.Tick += OnTimerTick;

        NavigateCommand = new RelayCommand(parameter =>
        {
            if (parameter is string page && IsKnownPage(page))
            {
                CurrentPage = page;
            }
        });
        RefreshCommand = new RelayCommand(_ => _ = RefreshAsync());
        SaveSettingsCommand = new RelayCommand(_ => _ = SaveSettingsAsync());
        ClearAlertsCommand = new RelayCommand(_ => _ = ClearAlertsAsync());
        ExportSnapshotCommand = new RelayCommand(_ => ExportSnapshot());
        ExportAlertsCommand = new RelayCommand(_ => ExportAlerts());
        ExportConnectionsCommand = new RelayCommand(_ => ExportConnections());
        ExportProcessesCommand = new RelayCommand(_ => ExportProcesses());
        ViewProcessConnectionsCommand = new RelayCommand(
            _ => ViewSelectedProcessConnections(),
            _ => SelectedProcess is not null);
        ClearConnectionFiltersCommand = new RelayCommand(_ => ClearConnectionFilters());
        ClearAlertFiltersCommand = new RelayCommand(_ => ClearAlertFilters());
    }

    public ObservableCollection<DiskSnapshot> Disks { get; } = new();
    public ObservableCollection<SensorReading> Sensors { get; } = new();
    public ObservableCollection<ProcessSnapshot> Processes { get; } = new();
    public ObservableCollection<AlertEntry> Alerts { get; } = new();
    public ObservableCollection<CoreSnapshot> CpuCores { get; } = new();
    public ObservableCollection<NetworkSnapshot> Networks { get; } = new();
    public ObservableCollection<NetworkConnectionSnapshot> Connections { get; } = new();
    public ObservableCollection<NetworkConnectionSnapshot> SelectedProcessConnections { get; } = new();
    public ObservableCollection<RemoteEndpointSnapshot> RemoteEndpoints { get; } = new();
    public ObservableCollection<ProcessSnapshot> TopProcesses { get; } = new();
    public ObservableCollection<ProcessTreeNode> ProcessTree { get; } = new();
    public ObservableCollection<ProviderHealthSnapshot> ProviderHealth { get; } = new();
    public ObservableCollection<RemoteEndpointSnapshot> TopRemoteEndpoints { get; } = new();
    public ObservableCollection<double> CpuHistory { get; } = new();
    public ObservableCollection<double> MemoryHistory { get; } = new();
    public ObservableCollection<double> NetworkReceiveHistory { get; } = new();
    public ObservableCollection<double> NetworkSendHistory { get; } = new();

    public ICollectionView FilteredProcesses { get; }
    public ICollectionView FilteredConnections { get; }
    public ICollectionView FilteredAlerts { get; }

    public ICommand NavigateCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand SaveSettingsCommand { get; }
    public ICommand ClearAlertsCommand { get; }
    public ICommand ExportSnapshotCommand { get; }
    public ICommand ExportAlertsCommand { get; }
    public ICommand ExportConnectionsCommand { get; }
    public ICommand ExportProcessesCommand { get; }
    public ICommand ViewProcessConnectionsCommand { get; }
    public ICommand ClearConnectionFiltersCommand { get; }
    public ICommand ClearAlertFiltersCommand { get; }

    public AppSettings Settings => _settings;

    public SystemInfoSnapshot? SystemInfo
    {
        get => _systemInfo;
        private set => SetProperty(ref _systemInfo, value);
    }

    public string ComputerNameText => SystemInfo?.ComputerName ?? Environment.MachineName;
    public string OperatingSystemText => SystemInfo?.OperatingSystem ?? Environment.OSVersion.ToString();
    public string DeviceText => SystemInfo?.DeviceText ?? "N/A";
    public string ProcessorNameText => SystemInfo?.ProcessorName ?? "N/A";
    public string ArchitectureText => SystemInfo?.Architecture ?? "N/A";

    public string OsVersionText
    {
        get
        {
            if (SystemInfo is not { } info)
            {
                return "N/A";
            }

            var version = string.IsNullOrWhiteSpace(info.OsVersion) ? "N/A" : info.OsVersion;
            var build = string.IsNullOrWhiteSpace(info.BuildNumber) ? string.Empty : $" · Build {info.BuildNumber}";
            return $"{version}{build}";
        }
    }

    public string PhysicalMemoryText
    {
        get
        {
            if (SystemInfo is not { } info || info.TotalPhysicalMemoryBytes <= 0)
            {
                return "Bellek N/A";
            }

            var processorCount = info.LogicalProcessorCount > 0
                ? info.LogicalProcessorCount
                : Environment.ProcessorCount;
            return $"{FormatBytes(info.TotalPhysicalMemoryBytes)} · {processorCount} mantıksal işlemci";
        }
    }

    public string SystemUptimeText
    {
        get
        {
            if (SystemInfo is not { } info || info.LastBootTime == default)
            {
                return "Çalışma süresi: N/A";
            }

            var uptime = DateTime.Now - info.LastBootTime;
            if (uptime < TimeSpan.Zero)
            {
                uptime = TimeSpan.Zero;
            }

            return $"Çalışma süresi: {(int)uptime.TotalDays} gün {uptime.Hours:00}:{uptime.Minutes:00}";
        }
    }

    public string CurrentPage
    {
        get => _currentPage;
        set
        {
            if (!SetProperty(ref _currentPage, value))
            {
                return;
            }

            OnPropertyChanged(nameof(PageTitle));
            OnPropertyChanged(nameof(PageSubtitle));
            OnPropertyChanged(nameof(IsDashboardVisible));
            OnPropertyChanged(nameof(IsProcessesVisible));
            OnPropertyChanged(nameof(IsNetworkVisible));
            OnPropertyChanged(nameof(IsConnectionsVisible));
            OnPropertyChanged(nameof(IsSensorsVisible));
            OnPropertyChanged(nameof(IsAlertsVisible));
            OnPropertyChanged(nameof(IsSettingsVisible));
        }
    }

    public string PageTitle => CurrentPage switch
    {
        "Processes" => "Süreçler",
        "Network" => "Ağ",
        "Connections" => "Bağlantılar ve portlar",
        "Sensors" => "Sensörler",
        "Alerts" => "Uyarılar",
        "Settings" => "Ayarlar",
        _ => "Genel Bakış"
    };

    public string PageSubtitle => CurrentPage switch
    {
        "Processes" => "Çalışan süreçlerin CPU ve bellek tüketimini inceleyin.",
        "Network" => "Ağ adaptörlerinin anlık trafiğini ve bağlantı hızlarını izleyin.",
        "Connections" => "TCP/UDP uç noktalarını, dinleme portlarını ve bağlantı sahibi süreçleri inceleyin.",
        "Sensors" => "Donanım sıcaklıkları ve sensör kaynakları.",
        "Alerts" => "Eşik değerlerini aşan olayların geçmişi.",
        "Settings" => "Örnekleme aralığını, eşikleri ve görünümü özelleştirin.",
        _ => "Donanım telemetrisini gerçek zamanlı izleyin."
    };

    public bool IsDashboardVisible => CurrentPage == "Dashboard";
    public bool IsProcessesVisible => CurrentPage == "Processes";
    public bool IsNetworkVisible => CurrentPage == "Network";
    public bool IsConnectionsVisible => CurrentPage == "Connections";
    public bool IsSensorsVisible => CurrentPage == "Sensors";
    public bool IsAlertsVisible => CurrentPage == "Alerts";
    public bool IsSettingsVisible => CurrentPage == "Settings";

    public string ConnectionStatus
    {
        get => _connectionStatus;
        private set => SetProperty(ref _connectionStatus, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public DateTime LastUpdated
    {
        get => _lastUpdated;
        private set
        {
            if (SetProperty(ref _lastUpdated, value))
            {
                OnPropertyChanged(nameof(LastUpdatedText));
                OnPropertyChanged(nameof(LastUpdatedTimeText));
            }
        }
    }

    public string LastUpdatedText => LastUpdated == DateTime.MinValue
        ? "Henüz başarılı ölçüm yok"
        : LastUpdated.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);

    public string LastUpdatedTimeText => LastUpdated == DateTime.MinValue
        ? "--:--:--"
        : LastUpdated.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public string TelemetryStorageStatus
    {
        get => _telemetryStorageStatus;
        private set => SetProperty(ref _telemetryStorageStatus, value);
    }

    public string TelemetryHealthSummary
    {
        get
        {
            if (_snapshot is null)
            {
                return "Provider sağlığı bekleniyor";
            }

            var unhealthy = _snapshot.ProviderHealth.Where(provider => !provider.IsHealthy).ToArray();
            return unhealthy.Length == 0
                ? $"{_snapshot.ProviderHealth.Count} provider sağlıklı"
                : $"{unhealthy.Length} provider hatalı · {_snapshot.ProviderHealth.Count - unhealthy.Length} sağlıklı";
        }
    }

    public string CpuDataStatusText => ProviderStatusText("CPU", CpuFrequencyText);
    public string MemoryDataStatusText => ProviderStatusText("Memory", MemorySummary);
    public string DiskDataStatusText => ProviderStatusText("Disk", DiskSummary);
    public string NetworkDataStatusText => ProviderStatusText("Network", NetworkSummary);

    public double CpuPercent
    {
        get => _cpuPercent;
        private set => SetProperty(ref _cpuPercent, value);
    }

    public int CpuCoreCount
    {
        get => _cpuCoreCount;
        private set => SetProperty(ref _cpuCoreCount, value);
    }

    public string CpuFrequencyText
    {
        get => _cpuFrequencyText;
        private set => SetProperty(ref _cpuFrequencyText, value);
    }

    public double MemoryPercent
    {
        get => _memoryPercent;
        private set => SetProperty(ref _memoryPercent, value);
    }

    public string MemorySummary
    {
        get => _memorySummary;
        private set => SetProperty(ref _memorySummary, value);
    }

    public double DiskPercent
    {
        get => _diskPercent;
        private set => SetProperty(ref _diskPercent, value);
    }

    public string DiskSummary
    {
        get => _diskSummary;
        private set => SetProperty(ref _diskSummary, value);
    }

    public double Temperature
    {
        get => _temperature;
        private set
        {
            if (SetProperty(ref _temperature, value))
            {
                OnPropertyChanged(nameof(TemperatureText));
                OnPropertyChanged(nameof(TemperatureProgress));
            }
        }
    }

    public string TemperatureText => double.IsNaN(Temperature) || double.IsInfinity(Temperature)
        ? "N/A"
        : $"{Temperature:0.0} °C";

    public double TemperatureProgress => double.IsNaN(Temperature) || double.IsInfinity(Temperature)
        ? 0
        : Math.Clamp(Temperature, 0, 100);

    public double NetworkChartMaximum
    {
        get => _networkChartMaximum;
        private set => SetProperty(ref _networkChartMaximum, value);
    }

    public string NetworkReceiveText
    {
        get => _networkReceiveText;
        private set => SetProperty(ref _networkReceiveText, value);
    }

    public string NetworkSendText
    {
        get => _networkSendText;
        private set => SetProperty(ref _networkSendText, value);
    }

    public string NetworkSummary
    {
        get => _networkSummary;
        private set => SetProperty(ref _networkSummary, value);
    }

    public int NetworkAdapterCount
    {
        get => _networkAdapterCount;
        private set => SetProperty(ref _networkAdapterCount, value);
    }

    public string NetworkLinkSpeedText
    {
        get => _networkLinkSpeedText;
        private set => SetProperty(ref _networkLinkSpeedText, value);
    }

    public int AlertCount => Alerts.Count;

    public string AlertFilter
    {
        get => _alertFilter;
        set
        {
            if (SetProperty(ref _alertFilter, value ?? string.Empty))
            {
                FilteredAlerts.Refresh();
                NotifyAlertSummary();
            }
        }
    }

    public string AlertSeverityFilter
    {
        get => _alertSeverityFilter;
        set
        {
            if (SetProperty(ref _alertSeverityFilter, value ?? "All"))
            {
                FilteredAlerts.Refresh();
                NotifyAlertSummary();
            }
        }
    }

    public int FilteredAlertCount => FilteredAlerts.Cast<AlertEntry>().Count();
    public int ErrorAlertCount => FilteredAlerts.Cast<AlertEntry>().Count(alert =>
        string.Equals(alert.Severity, "Error", StringComparison.OrdinalIgnoreCase));
    public int WarningAlertCount => FilteredAlerts.Cast<AlertEntry>().Count(alert =>
        string.Equals(alert.Severity, "Warning", StringComparison.OrdinalIgnoreCase));
    public string AlertSummary => $"{FilteredAlertCount} gösterilen · {ErrorAlertCount} hata · {WarningAlertCount} uyarı";

    public int TotalProcessCount => _snapshot?.Processes.Count ?? Processes.Count;
    public int TotalBackgroundProcessCount => _snapshot?.Processes.Count(process => process.IsBackground == true) ?? 0;
    public int ActiveConnectionCount => Connections.Count(connection =>
        connection.IsEstablished
        || string.Equals(connection.State, "CONNECTED", StringComparison.OrdinalIgnoreCase));
    public int UnknownConnectionCount => Connections.Count(connection => connection.IsUnknownProcess);

    public string SystemHealthText
    {
        get
        {
            if (_snapshot is null)
            {
                return "İlk örnek bekleniyor";
            }

            var temperatureExceeded = !double.IsNaN(Temperature)
                && !double.IsInfinity(Temperature)
                && Temperature >= _settings.TemperatureWarningCelsius;
            if (_snapshot.ProviderHealth.Any(provider => !provider.IsHealthy))
            {
                return "Sınırlı veri";
            }

            if (CpuPercent >= _settings.CpuWarningPercent
                || MemoryPercent >= _settings.MemoryWarningPercent
                || DiskPercent >= _settings.DiskWarningPercent
                || temperatureExceeded)
            {
                return "Dikkat gerektiriyor";
            }

            return _snapshot.Warnings.Count > 0 ? "Sınırlı veri" : "Normal";
        }
    }

    public string SystemHealthSummary => _snapshot is null
        ? "Telemetri bekleniyor"
        : $"{TotalProcessCount} süreç · {ActiveConnectionCount} aktif bağlantı · {UnknownConnectionCount} bilinmeyen süreç kaydı";

    public bool DarkMode
    {
        get => _settings.DarkMode;
        set
        {
            if (_settings.DarkMode == value)
            {
                return;
            }

            _settings.DarkMode = value;
            ThemeManager.Apply(value);
            OnPropertyChanged();
        }
    }

    public string ProcessFilter
    {
        get => _processFilter;
        set
        {
            if (SetProperty(ref _processFilter, value ?? string.Empty))
            {
                FilteredProcesses.Refresh();
                NotifyProcessSummary();
            }
        }
    }

    public bool BackgroundOnly
    {
        get => _backgroundOnly;
        set
        {
            if (SetProperty(ref _backgroundOnly, value))
            {
                FilteredProcesses.Refresh();
                NotifyProcessSummary();
            }
        }
    }

    public ProcessSnapshot? SelectedProcess
    {
        get => _selectedProcess;
        set
        {
            if (SetProperty(ref _selectedProcess, value))
            {
                if (ViewProcessConnectionsCommand is RelayCommand command)
                {
                    command.RaiseCanExecuteChanged();
                }

                NotifySelectedProcessDetails();
            }
        }
    }

    public int SelectedProcessConnectionCount => SelectedProcessConnections.Count;

    public string SelectedProcessParentName
    {
        get
        {
            if (SelectedProcess is not { } process || process.ParentProcessId <= 0)
            {
                return "N/A";
            }

            return _snapshot?.Processes.FirstOrDefault(candidate => candidate.Id == process.ParentProcessId)?.Name
                ?? "N/A";
        }
    }

    public int SelectedProcessChildCount => SelectedProcess is null
        ? 0
        : (_snapshot?.Processes.Count(candidate => candidate.ParentProcessId == SelectedProcess.Id)
            ?? Processes.Count(candidate => candidate.ParentProcessId == SelectedProcess.Id));

    public string SelectedProcessRelationshipSummary => SelectedProcess is null
        ? "Seçili süreç yok"
        : $"Ebeveyn: {SelectedProcessParentName} · Çocuk süreç: {SelectedProcessChildCount} · Bağlantı: {SelectedProcessConnectionCount}";

    public int ProcessCount => FilteredProcesses.Cast<ProcessSnapshot>().Count();
    public int BackgroundProcessCount => FilteredProcesses.Cast<ProcessSnapshot>().Count(process => process.IsBackground == true);
    public int InteractiveProcessCount => FilteredProcesses.Cast<ProcessSnapshot>().Count(process => process.IsBackground == false);
    public int UnknownProcessCount => FilteredProcesses.Cast<ProcessSnapshot>().Count(process => process.IsBackground is null);
    public string ProcessSummary => $"{ProcessCount} listelenen süreç · {BackgroundProcessCount} arka plan · {InteractiveProcessCount} etkileşimli · {UnknownProcessCount} bilinmiyor";
    public int ProcessTreeCount => Processes.Count;

    public string ConnectionFilter
    {
        get => _connectionFilter;
        set
        {
            if (SetProperty(ref _connectionFilter, value ?? string.Empty))
            {
                FilteredConnections.Refresh();
                RefreshRemoteEndpoints();
            }
        }
    }

    public string ConnectionKindFilter
    {
        get => _connectionKindFilter;
        set
        {
            if (SetProperty(ref _connectionKindFilter, value ?? "All"))
            {
                FilteredConnections.Refresh();
                RefreshRemoteEndpoints();
            }
        }
    }

    public string ConnectionProtocolFilter
    {
        get => _connectionProtocolFilter;
        set
        {
            if (SetProperty(ref _connectionProtocolFilter, value ?? "All"))
            {
                FilteredConnections.Refresh();
                RefreshRemoteEndpoints();
            }
        }
    }

    public string ConnectionStateFilter
    {
        get => _connectionStateFilter;
        set
        {
            if (SetProperty(ref _connectionStateFilter, value ?? "All"))
            {
                FilteredConnections.Refresh();
                RefreshRemoteEndpoints();
            }
        }
    }

    public int? ConnectionProcessIdFilter
    {
        get => _connectionProcessIdFilter;
        private set
        {
            if (SetProperty(ref _connectionProcessIdFilter, value))
            {
                OnPropertyChanged(nameof(HasConnectionProcessFilter));
                OnPropertyChanged(nameof(ConnectionProcessFilterText));
                FilteredConnections.Refresh();
                RefreshRemoteEndpoints();
            }
        }
    }

    public bool HasConnectionProcessFilter => ConnectionProcessIdFilter is not null;
    public string ConnectionProcessFilterText => ConnectionProcessIdFilter is { } processId
        ? $"PID {processId} · yalnızca bu sürecin kayıtları"
        : string.Empty;

    public int RemoteEndpointCount => RemoteEndpoints.Count;
    public int ConnectionCount => Connections.Count;
    public int ListeningPortCount => Connections.Count(connection => connection.IsListener);
    public int EstablishedConnectionCount => Connections.Count(connection => connection.IsEstablished);
    public int UdpEndpointCount => Connections.Count(connection => connection.Protocol == "UDP");

    public async Task InitializeAsync()
    {
        if (_initialized || _disposed)
        {
            return;
        }

        _initialized = true;

        try
        {
            _settings = await _settingsService.LoadAsync();
            _settings.Normalize();
            OnPropertyChanged(nameof(Settings));
            OnPropertyChanged(nameof(DarkMode));
            ThemeManager.Apply(_settings.DarkMode);
            ApplyTimerInterval();
            ConfigureMonitor();
            await LoadAlertHistoryAsync();
            await InitializeTelemetryRepositoryAsync();

            await RefreshAsync();
            if (!_disposed)
            {
                _timer.Start();
            }
        }
        catch (Exception ex)
        {
            ConnectionStatus = "Başlatma hatası";
            StatusMessage = ex.Message;
            AddAlert("Error", $"Başlatma hatası: {ex.Message}");
        }
    }

    public async Task RefreshAsync()
    {
        if (_disposed || Interlocked.Exchange(ref _refreshInProgress, 1) == 1)
        {
            return;
        }

        try
        {
            var snapshot = await _monitor.ReadAsync(_cts.Token);
            if (_disposed)
            {
                return;
            }

            _snapshot = snapshot;
            ApplySnapshot(snapshot);
            await MaybePersistTelemetryAsync(snapshot);

            ConnectionStatus = snapshot.Warnings.Count == 0
                ? "Çevrimiçi · Windows WMI"
                : $"Sınırlı · {snapshot.Warnings.Count} sağlayıcı uyarısı";
            StatusMessage = snapshot.Warnings.Count == 0
                ? "Telemetri güncellendi."
                : string.Join(" | ", snapshot.Warnings.Take(2));
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
        catch (Exception ex)
        {
            ConnectionStatus = "Telemetri kullanılamıyor";
            StatusMessage = ex.Message;
            AddAlert("Error", $"Telemetri okunamadı: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _refreshInProgress, 0);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        _cts.Cancel();
        _cts.Dispose();
        _telemetryRepository.Dispose();
    }

    private void ApplySnapshot(SystemSnapshot snapshot)
    {
        SystemInfo = snapshot.SystemInfo;
        ProviderHealth.Clear();
        foreach (var provider in snapshot.ProviderHealth)
        {
            ProviderHealth.Add(provider);
        }

        OnPropertyChanged(nameof(ComputerNameText));
        OnPropertyChanged(nameof(OperatingSystemText));
        OnPropertyChanged(nameof(DeviceText));
        OnPropertyChanged(nameof(ProcessorNameText));
        OnPropertyChanged(nameof(ArchitectureText));
        OnPropertyChanged(nameof(OsVersionText));
        OnPropertyChanged(nameof(PhysicalMemoryText));
        OnPropertyChanged(nameof(SystemUptimeText));

        CpuPercent = snapshot.Cpu.LoadPercent;
        CpuCoreCount = snapshot.Cpu.CoreCount;
        CpuFrequencyText = snapshot.Cpu.FrequencyMHz > 0
            ? $"{snapshot.Cpu.FrequencyMHz:0} MHz · {snapshot.Cpu.CoreCount} çekirdek"
            : $"{snapshot.Cpu.CoreCount} çekirdek · frekans N/A";

        CpuCores.Clear();
        foreach (var core in snapshot.Cpu.Cores)
        {
            CpuCores.Add(core);
        }

        MemoryPercent = snapshot.Memory.UsedPercent;
        MemorySummary = snapshot.Memory.TotalBytes > 0
            ? $"{FormatBytes(snapshot.Memory.UsedBytes)} kullanılan / {FormatBytes(snapshot.Memory.TotalBytes)}"
            : "RAM verisi kullanılamıyor";

        Disks.Clear();
        foreach (var disk in snapshot.Disks)
        {
            Disks.Add(disk);
        }

        DiskPercent = Disks.Count == 0 ? 0 : Disks.Max(disk => disk.UsedPercent);
        DiskSummary = Disks.Count == 0
            ? "Kullanılabilir disk bulunamadı"
            : $"{Disks.Count} disk · en dolu: %{DiskPercent:0.0}";

        Sensors.Clear();
        foreach (var sensor in snapshot.Sensors)
        {
            Sensors.Add(sensor);
        }

        var temperatures = snapshot.Sensors
            .Where(sensor => sensor.IsAvailable && !double.IsNaN(sensor.Value) && !double.IsInfinity(sensor.Value))
            .Select(sensor => sensor.Value)
            .ToArray();
        Temperature = temperatures.Length == 0 ? double.NaN : temperatures.Max();

        Networks.Clear();
        foreach (var network in snapshot.Networks)
        {
            Networks.Add(network);
        }

        var receivedBytesPerSecond = snapshot.Networks.Sum(network => network.ReceivedBytesPerSecond);
        var sentBytesPerSecond = snapshot.Networks.Sum(network => network.SentBytesPerSecond);
        NetworkAdapterCount = snapshot.Networks.Count;
        NetworkReceiveText = FormatRate(receivedBytesPerSecond);
        NetworkSendText = FormatRate(sentBytesPerSecond);
        NetworkSummary = NetworkAdapterCount == 0
            ? "Ağ adaptörü verisi bulunamadı"
            : $"{NetworkAdapterCount} adaptör · ↓ {NetworkReceiveText} · ↑ {NetworkSendText}";

        var maximumLinkSpeed = snapshot.Networks.Count == 0
            ? 0
            : snapshot.Networks.Max(network => network.LinkSpeedMbps);
        NetworkLinkSpeedText = maximumLinkSpeed > 0
            ? $"{maximumLinkSpeed:0} Mbps bağlantı"
            : "Bağlantı hızı N/A";

        Processes.Clear();
        var processLimit = _settings.MaxProcesses > 0 ? _settings.MaxProcesses : int.MaxValue;
        foreach (var process in snapshot.Processes.Take(processLimit))
        {
            Processes.Add(process);
        }
        SelectedProcess = Processes.FirstOrDefault(process => process.Id == SelectedProcess?.Id)
            ?? Processes.FirstOrDefault();
        FilteredProcesses.Refresh();
        NotifyProcessSummary();
        RefreshProcessTree();

        Connections.Clear();
        foreach (var connection in snapshot.Connections)
        {
            Connections.Add(connection);
        }
        FilteredConnections.Refresh();
        RefreshRemoteEndpoints();
        OnPropertyChanged(nameof(ConnectionCount));
        OnPropertyChanged(nameof(ListeningPortCount));
        OnPropertyChanged(nameof(EstablishedConnectionCount));
        OnPropertyChanged(nameof(UdpEndpointCount));
        NotifySelectedProcessDetails();
        RefreshDashboardCollections(snapshot);

        if (IsProviderHealthy("CPU"))
        {
            AddHistory(CpuHistory, CpuPercent);
        }

        if (IsProviderHealthy("Memory"))
        {
            AddHistory(MemoryHistory, MemoryPercent);
        }

        if (IsProviderHealthy("Network"))
        {
            AddHistory(NetworkReceiveHistory, receivedBytesPerSecond, false);
            AddHistory(NetworkSendHistory, sentBytesPerSecond, false);
        }

        NetworkChartMaximum = CalculateNetworkChartMaximum(NetworkReceiveHistory.Concat(NetworkSendHistory));
        if (snapshot.ProviderHealth.Count == 0)
        {
            LastUpdated = snapshot.Timestamp;
        }
        else
        {
            var successfulTimestamps = snapshot.ProviderHealth
                .Where(provider => provider.IsHealthy && provider.LastSuccessfulTimestamp is not null)
                .Select(provider => provider.LastSuccessfulTimestamp!.Value)
                .ToArray();
            if (successfulTimestamps.Length > 0)
            {
                LastUpdated = successfulTimestamps.Max();
            }
        }

        CheckThresholds(snapshot);
        CheckNetworkEvents(snapshot);
        NotifyDashboardSummary();
    }

    private void NotifyAlertSummary()
    {
        OnPropertyChanged(nameof(AlertCount));
        OnPropertyChanged(nameof(FilteredAlertCount));
        OnPropertyChanged(nameof(ErrorAlertCount));
        OnPropertyChanged(nameof(WarningAlertCount));
        OnPropertyChanged(nameof(AlertSummary));
    }

    private void NotifyDashboardSummary()
    {
        OnPropertyChanged(nameof(TotalProcessCount));
        OnPropertyChanged(nameof(TotalBackgroundProcessCount));
        OnPropertyChanged(nameof(ActiveConnectionCount));
        OnPropertyChanged(nameof(UnknownConnectionCount));
        OnPropertyChanged(nameof(SystemHealthText));
        OnPropertyChanged(nameof(SystemHealthSummary));
        OnPropertyChanged(nameof(TelemetryHealthSummary));
        OnPropertyChanged(nameof(CpuDataStatusText));
        OnPropertyChanged(nameof(MemoryDataStatusText));
        OnPropertyChanged(nameof(DiskDataStatusText));
        OnPropertyChanged(nameof(NetworkDataStatusText));
    }

    private void NotifySelectedProcessDetails()
    {
        RefreshSelectedProcessConnections();
        OnPropertyChanged(nameof(SelectedProcessParentName));
        OnPropertyChanged(nameof(SelectedProcessChildCount));
        OnPropertyChanged(nameof(SelectedProcessRelationshipSummary));
    }

    private void RefreshSelectedProcessConnections()
    {
        SelectedProcessConnections.Clear();
        if (SelectedProcess is { } process)
        {
            foreach (var connection in Connections
                         .Where(candidate => candidate.ProcessId == process.Id)
                         .OrderBy(candidate => candidate.Protocol)
                         .ThenBy(candidate => candidate.LocalPort)
                         .ThenBy(candidate => candidate.RemoteEndpoint))
            {
                SelectedProcessConnections.Add(connection);
            }
        }

        OnPropertyChanged(nameof(SelectedProcessConnectionCount));
    }

    private void RefreshDashboardCollections(SystemSnapshot snapshot)
    {
        TopProcesses.Clear();
        foreach (var process in snapshot.Processes
                     .OrderByDescending(candidate => candidate.CpuPercent)
                     .ThenByDescending(candidate => candidate.MemoryBytes)
                     .Take(5))
        {
            TopProcesses.Add(process);
        }

        TopRemoteEndpoints.Clear();
        foreach (var endpoint in BuildRemoteEndpoints(snapshot.Connections).Take(5))
        {
            TopRemoteEndpoints.Add(endpoint);
        }
    }

    private void NotifyProcessSummary()
    {
        OnPropertyChanged(nameof(ProcessCount));
        OnPropertyChanged(nameof(BackgroundProcessCount));
        OnPropertyChanged(nameof(InteractiveProcessCount));
        OnPropertyChanged(nameof(UnknownProcessCount));
        OnPropertyChanged(nameof(ProcessSummary));
    }

    private void RefreshProcessTree()
    {
        ProcessTree.Clear();
        foreach (var node in BuildProcessTree(Processes))
        {
            ProcessTree.Add(node);
        }

        OnPropertyChanged(nameof(ProcessTreeCount));
    }

    private static List<ProcessTreeNode> BuildProcessTree(IEnumerable<ProcessSnapshot> processes)
    {
        var nodes = processes
            .GroupBy(process => process.Id)
            .Select(group => new ProcessTreeNode(group.First()))
            .ToDictionary(node => node.Id);
        var roots = new List<ProcessTreeNode>();

        foreach (var node in nodes.Values)
        {
            var parentId = node.ParentProcessId;
            if (parentId <= 0 || parentId == node.Id)
            {
                roots.Add(node);
                continue;
            }

            if (!nodes.TryGetValue(parentId, out var parent))
            {
                roots.Add(node);
                continue;
            }

            if (WouldCreateCycle(node, parent, nodes))
            {
                roots.Add(node);
                continue;
            }

            parent.Children.Add(node);
        }

        foreach (var node in nodes.Values)
        {
            var children = node.Children
                .OrderBy(child => child.Name)
                .ThenBy(child => child.Id)
                .ToArray();
            node.Children.Clear();
            foreach (var child in children)
            {
                node.Children.Add(child);
            }
        }

        return roots
            .OrderBy(node => node.Name)
            .ThenBy(node => node.Id)
            .ToList();
    }

    private static bool WouldCreateCycle(
        ProcessTreeNode node,
        ProcessTreeNode parent,
        IReadOnlyDictionary<int, ProcessTreeNode> nodes)
    {
        var visited = new HashSet<int> { node.Id };
        var current = parent;

        while (true)
        {
            if (!visited.Add(current.Id))
            {
                return true;
            }

            var parentId = current.ParentProcessId;
            if (parentId <= 0 || parentId == current.Id)
            {
                return false;
            }

            if (!nodes.TryGetValue(parentId, out var next))
            {
                return false;
            }

            if (next.Id == node.Id)
            {
                return true;
            }

            current = next;
        }
    }

    private void RefreshRemoteEndpoints()
    {
        var endpoints = BuildRemoteEndpoints(FilteredConnections.Cast<NetworkConnectionSnapshot>());
        RemoteEndpoints.Clear();
        foreach (var endpoint in endpoints)
        {
            RemoteEndpoints.Add(endpoint);
        }

        OnPropertyChanged(nameof(RemoteEndpointCount));
    }

    private static List<RemoteEndpointSnapshot> BuildRemoteEndpoints(
        IEnumerable<NetworkConnectionSnapshot> connections)
    {
        return connections
            .Where(connection => !connection.IsListener
                && connection.RemotePort > 0
                && connection.RemoteAddress != "*")
            .GroupBy(connection => new { connection.Protocol, connection.RemoteEndpoint })
            .Select(group => new RemoteEndpointSnapshot(
                group.Key.Protocol,
                group.Key.RemoteEndpoint,
                group.Count(),
                group.Select(connection => connection.ProcessId).Distinct().Count(),
                string.Join(", ", group.Select(connection => connection.ProcessName).Distinct().Take(3)),
                string.Join(", ", group.Select(connection => connection.State).Distinct().Take(4))))
            .OrderByDescending(endpoint => endpoint.ConnectionCount)
            .ThenBy(endpoint => endpoint.RemoteEndpoint)
            .ToList();
    }

    private string ProviderStatusText(string providerName, string fallback)
    {
        var provider = _snapshot?.ProviderHealth.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, providerName, StringComparison.OrdinalIgnoreCase));
        if (provider is null || provider.IsHealthy)
        {
            return fallback;
        }

        return $"{fallback} · {providerName}: {provider.LastError}";
    }

    private bool IsProviderHealthy(string providerName)
    {
        var provider = _snapshot?.ProviderHealth.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, providerName, StringComparison.OrdinalIgnoreCase));
        return provider is null || provider.IsHealthy;
    }

    private void ConfigureMonitor()
    {
        if (_monitor is not WmiSystemMonitor wmiMonitor)
        {
            return;
        }

        wmiMonitor.Configure(new TelemetryProviderOptions
        {
            Timeout = TimeSpan.FromMilliseconds(_settings.ProviderTimeoutMilliseconds),
            RetryCount = _settings.ProviderRetryCount
        });
    }

    private async Task InitializeTelemetryRepositoryAsync()
    {
        try
        {
            await _telemetryRepository.InitializeAsync(_cts.Token);
            await _telemetryRepository.PruneAsync(
                TimeSpan.FromDays(_settings.TelemetryRetentionDays),
                _cts.Token);
            _lastTelemetryPruneAttempt = DateTime.UtcNow;
            TelemetryStorageStatus = "SQLite kalıcı telemetri aktif";
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
        catch (Exception ex)
        {
            // Storage is optional for monitoring and must never prevent startup.
            TelemetryStorageStatus = $"Kalıcı telemetri kullanılamıyor: {ex.Message}";
        }
    }

    private async Task MaybePersistTelemetryAsync(SystemSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var storageInterval = TimeSpan.FromSeconds(_settings.TelemetryStorageIntervalSeconds);
        if (now - _lastTelemetryStorageAttempt < storageInterval)
        {
            return;
        }

        _lastTelemetryStorageAttempt = now;
        try
        {
            await _telemetryRepository.AppendAsync(snapshot, _cts.Token);
            if (now - _lastTelemetryPruneAttempt >= TimeSpan.FromHours(1))
            {
                await _telemetryRepository.PruneAsync(
                    TimeSpan.FromDays(_settings.TelemetryRetentionDays),
                    _cts.Token);
                _lastTelemetryPruneAttempt = now;
            }

            TelemetryStorageStatus = "SQLite kalıcı telemetri aktif";
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
        catch (Exception ex)
        {
            TelemetryStorageStatus = $"Kalıcı telemetri yazılamadı: {ex.Message}";
        }
    }

    private void CheckThresholds(SystemSnapshot snapshot)
    {
        if (IsProviderHealthy("CPU"))
        {
            EvaluateThreshold(
                "cpu",
                snapshot.Cpu.LoadPercent >= _settings.CpuWarningPercent,
                $"CPU kullanımı %{snapshot.Cpu.LoadPercent:0.0}; eşik %{_settings.CpuWarningPercent:0.0}.");
        }

        if (IsProviderHealthy("Memory"))
        {
            EvaluateThreshold(
                "memory",
                snapshot.Memory.UsedPercent >= _settings.MemoryWarningPercent,
                $"RAM kullanımı %{snapshot.Memory.UsedPercent:0.0}; eşik %{_settings.MemoryWarningPercent:0.0}.");
        }

        if (IsProviderHealthy("Disk"))
        {
            foreach (var disk in snapshot.Disks)
            {
                EvaluateThreshold(
                    $"disk:{disk.DeviceId}",
                    disk.UsedPercent >= _settings.DiskWarningPercent,
                    $"{disk.DisplayName} doluluk oranı %{disk.UsedPercent:0.0}; eşik %{_settings.DiskWarningPercent:0.0}.");
            }
        }

        if (IsProviderHealthy("Temperature"))
        {
            foreach (var sensor in snapshot.Sensors.Where(sensor => sensor.IsAvailable))
            {
                EvaluateThreshold(
                    $"temperature:{sensor.Name}",
                    sensor.Value >= _settings.TemperatureWarningCelsius,
                    $"{sensor.Name} sıcaklığı {sensor.Value:0.0} °C; eşik {_settings.TemperatureWarningCelsius:0.0} °C.");
            }
        }
    }

    private void CheckNetworkEvents(SystemSnapshot snapshot)
    {
        if (snapshot.Warnings.Any(warning =>
                warning.StartsWith("Connections:", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var listeners = snapshot.Connections.Where(connection => connection.IsListener).ToArray();
        var unknownConnections = snapshot.Connections.Where(connection => connection.IsUnknownProcess).ToArray();
        var currentListeners = listeners.Select(ListenerKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var currentUnknownConnections = unknownConnections.Select(UnknownConnectionKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!_networkBaselineInitialized)
        {
            _knownListeners.UnionWith(currentListeners);
            _knownUnknownConnections.UnionWith(currentUnknownConnections);
            _networkBaselineInitialized = true;
            return;
        }

        var newListeners = listeners
            .Where(connection => !_knownListeners.Contains(ListenerKey(connection)))
            .ToArray();
        if (_settings.AlertOnNewListener)
        {
            foreach (var connection in newListeners.Take(5))
            {
                AddAlert(
                    "Warning",
                    $"Yeni dinleme portu: {connection.Protocol} {connection.LocalEndpoint} · PID {connection.ProcessId} · {connection.ProcessName}");
            }

            if (newListeners.Length > 5)
            {
                AddAlert("Warning", $"{newListeners.Length - 5} ek yeni dinleme portu algılandı.");
            }
        }

        var processDataAvailable = snapshot.Processes.Count > 0
            && !snapshot.Warnings.Any(warning =>
                warning.StartsWith("Processes:", StringComparison.OrdinalIgnoreCase));
        var newUnknownConnections = unknownConnections
            .Where(connection => !_knownUnknownConnections.Contains(UnknownConnectionKey(connection)))
            .ToArray();
        if (_settings.AlertOnUnknownProcess && processDataAvailable)
        {
            foreach (var connection in newUnknownConnections.Take(5))
            {
                AddAlert(
                    "Warning",
                    $"Bilinmeyen süreç bağlantısı: {connection.Protocol} {connection.LocalEndpoint} → {connection.RemoteEndpoint} · PID {connection.ProcessId}");
            }

            if (newUnknownConnections.Length > 5)
            {
                AddAlert("Warning", $"{newUnknownConnections.Length - 5} ek bilinmeyen süreç bağlantısı algılandı.");
            }
        }

        _knownListeners.Clear();
        _knownListeners.UnionWith(currentListeners);
        _knownUnknownConnections.Clear();
        _knownUnknownConnections.UnionWith(currentUnknownConnections);
    }

    private static string ListenerKey(NetworkConnectionSnapshot connection)
    {
        return $"{connection.Protocol}|{connection.LocalEndpoint}|{connection.ProcessId}";
    }

    private static string UnknownConnectionKey(NetworkConnectionSnapshot connection)
    {
        return $"{connection.Protocol}|{connection.LocalEndpoint}|{connection.RemoteEndpoint}|{connection.ProcessId}|{connection.ProcessName}";
    }

    private void EvaluateThreshold(string key, bool isActive, string message)
    {
        if (isActive)
        {
            if (_activeThresholds.Add(key))
            {
                AddAlert("Warning", message);
            }
        }
        else
        {
            _activeThresholds.Remove(key);
        }
    }

    private void AddAlert(string severity, string message)
    {
        var alert = new AlertEntry(DateTime.Now, severity, message);
        Alerts.Insert(0, alert);
        while (Alerts.Count > 200)
        {
            Alerts.RemoveAt(Alerts.Count - 1);
        }

        _ = PersistAlertAsync(alert);
        NotifyAlertSummary();
    }

    private void AddHistory(ObservableCollection<double> history, double value, bool clampToPercentage = true)
    {
        history.Add(clampToPercentage ? Math.Clamp(value, 0, 100) : Math.Max(0, value));
        while (history.Count > _settings.MaxHistoryPoints)
        {
            history.RemoveAt(0);
        }
    }

    private async Task LoadAlertHistoryAsync()
    {
        try
        {
            var history = await _alertHistory.LoadAsync();
            foreach (var alert in history.TakeLast(200))
            {
                Alerts.Insert(0, alert);
            }

            NotifyAlertSummary();
        }
        catch
        {
            // Alert history is best-effort and must never prevent monitoring startup.
        }
    }

    private async Task ClearAlertsAsync()
    {
        Alerts.Clear();
        NotifyAlertSummary();

        try
        {
            await _alertHistory.ClearAsync();
            StatusMessage = "Uyarılar ve kalıcı geçmiş temizlendi.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Kalıcı uyarı geçmişi temizlenemedi: {ex.Message}";
            AddAlert("Error", $"Kalıcı uyarı geçmişi temizlenemedi: {ex.Message}");
        }
    }

    private async Task PersistAlertAsync(AlertEntry alert)
    {
        try
        {
            await _alertHistory.AppendAsync(alert);
        }
        catch
        {
            // A read-only profile or full disk must not interrupt telemetry.
        }
    }

    private void OnTimerTick(object? sender, EventArgs e) => _ = RefreshAsync();

    private void ApplyTimerInterval()
    {
        _timer.Interval = TimeSpan.FromSeconds(Math.Max(1, _settings.SampleIntervalSeconds));
    }

    private async Task SaveSettingsAsync()
    {
        try
        {
            _settings.Normalize();
            await _settingsService.SaveAsync(_settings);
            ApplyTimerInterval();
            ConfigureMonitor();
            ThemeManager.Apply(_settings.DarkMode);
            OnPropertyChanged(nameof(Settings));
            OnPropertyChanged(nameof(DarkMode));
            NotifyDashboardSummary();
            StatusMessage = $"Ayarlar kaydedildi · her {_settings.SampleIntervalSeconds} sn'de bir örneklenir.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ayarlar kaydedilemedi: {ex.Message}";
            AddAlert("Error", $"Ayarlar kaydedilemedi: {ex.Message}");
        }
    }

    private void ExportSnapshot()
    {
        if (_snapshot is null)
        {
            StatusMessage = "Dışa aktarılacak telemetri verisi henüz yok.";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Telemetri CSV dosyasını kaydet",
            Filter = "CSV dosyaları (*.csv)|*.csv",
            FileName = $"statmonitor-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            AddExtension = true,
            DefaultExt = ".csv"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            CsvExporter.ExportSnapshot(dialog.FileName, _snapshot);
            StatusMessage = $"CSV dışa aktarıldı: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"CSV dışa aktarılamadı: {ex.Message}";
            AddAlert("Error", $"CSV dışa aktarılamadı: {ex.Message}");
        }
    }

    private void ExportConnections()
    {
        var connections = FilteredConnections.Cast<NetworkConnectionSnapshot>().ToArray();
        if (connections.Length == 0)
        {
            StatusMessage = "Dışa aktarılacak bağlantı kaydı bulunamadı.";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Bağlantı ve port listesini CSV dosyasına kaydet",
            Filter = "CSV dosyaları (*.csv)|*.csv",
            FileName = $"statmonitor-baglantilar-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            AddExtension = true,
            DefaultExt = ".csv"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            CsvExporter.ExportConnections(dialog.FileName, connections);
            StatusMessage = $"Bağlantı listesi dışa aktarıldı: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Bağlantılar dışa aktarılamadı: {ex.Message}";
            AddAlert("Error", $"Bağlantılar dışa aktarılamadı: {ex.Message}");
        }
    }

    private void ExportProcesses()
    {
        var processes = FilteredProcesses.Cast<ProcessSnapshot>().ToArray();
        if (processes.Length == 0)
        {
            StatusMessage = "Dışa aktarılacak süreç kaydı bulunamadı.";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Filtreli süreç listesini CSV dosyasına kaydet",
            Filter = "CSV dosyaları (*.csv)|*.csv",
            FileName = $"statmonitor-surecler-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            AddExtension = true,
            DefaultExt = ".csv"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            CsvExporter.ExportProcesses(dialog.FileName, processes);
            StatusMessage = $"Süreç listesi dışa aktarıldı: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Süreçler dışa aktarılamadı: {ex.Message}";
            AddAlert("Error", $"Süreçler dışa aktarılamadı: {ex.Message}");
        }
    }

    private void ViewSelectedProcessConnections()
    {
        if (SelectedProcess is not { } process)
        {
            StatusMessage = "Bağlantılarını görüntülemek için bir süreç seçin.";
            return;
        }

        ConnectionFilter = string.Empty;
        ConnectionKindFilter = "All";
        ConnectionProtocolFilter = "All";
        ConnectionStateFilter = "All";
        ConnectionProcessIdFilter = process.Id;
        CurrentPage = "Connections";

        var connectionCount = Connections.Count(connection => connection.ProcessId == process.Id);
        StatusMessage = connectionCount == 0
            ? $"{process.Name} (PID {process.Id}) için bağlantı kaydı bulunamadı."
            : $"{process.Name} (PID {process.Id}) · {connectionCount} bağlantı/port kaydı filtrelendi.";
    }

    private void ClearConnectionFilters()
    {
        ConnectionFilter = string.Empty;
        ConnectionKindFilter = "All";
        ConnectionProtocolFilter = "All";
        ConnectionStateFilter = "All";
        ConnectionProcessIdFilter = null;
        StatusMessage = "Bağlantı filtreleri temizlendi.";
    }

    private void ClearAlertFilters()
    {
        AlertFilter = string.Empty;
        AlertSeverityFilter = "All";
        StatusMessage = "Uyarı filtreleri temizlendi.";
    }

    private void ExportAlerts()
    {
        var alerts = FilteredAlerts.Cast<AlertEntry>().ToArray();
        if (alerts.Length == 0)
        {
            StatusMessage = "Dışa aktarılacak uyarı kaydı bulunamadı.";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Uyarı geçmişini CSV dosyasına kaydet",
            Filter = "CSV dosyaları (*.csv)|*.csv",
            FileName = $"statmonitor-uyarilar-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            AddExtension = true,
            DefaultExt = ".csv"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            CsvExporter.ExportAlerts(dialog.FileName, alerts);
            StatusMessage = $"Uyarı geçmişi dışa aktarıldı: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Uyarılar dışa aktarılamadı: {ex.Message}";
            AddAlert("Error", $"Uyarılar dışa aktarılamadı: {ex.Message}");
        }
    }

    private bool AlertFilterPredicate(object item)
    {
        if (item is not AlertEntry alert)
        {
            return false;
        }

        if (AlertSeverityFilter != "All"
            && !string.Equals(alert.Severity, AlertSeverityFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(AlertFilter))
        {
            return true;
        }

        return (alert.Message?.Contains(AlertFilter, StringComparison.OrdinalIgnoreCase) == true)
            || (alert.Severity?.Contains(AlertFilter, StringComparison.OrdinalIgnoreCase) == true)
            || alert.Timestamp.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture)
                .Contains(AlertFilter, StringComparison.OrdinalIgnoreCase);
    }

    private bool ProcessFilterPredicate(object item)
    {
        if (item is not ProcessSnapshot process)
        {
            return false;
        }

        if (BackgroundOnly && process.IsBackground != true)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(ProcessFilter))
        {
            return true;
        }

        return process.Name.Contains(ProcessFilter, StringComparison.OrdinalIgnoreCase)
            || process.ExecutablePath.Contains(ProcessFilter, StringComparison.OrdinalIgnoreCase)
            || process.CommandLine.Contains(ProcessFilter, StringComparison.OrdinalIgnoreCase)
            || process.Id.ToString(CultureInfo.InvariantCulture).Contains(ProcessFilter, StringComparison.OrdinalIgnoreCase);
    }

    private bool ConnectionFilterPredicate(object item)
    {
        if (item is not NetworkConnectionSnapshot connection)
        {
            return false;
        }

        if (ConnectionKindFilter == "Listeners" && !connection.IsListener)
        {
            return false;
        }

        if (ConnectionKindFilter == "Connections" && connection.IsListener)
        {
            return false;
        }

        if (ConnectionProtocolFilter != "All"
            && !string.Equals(connection.Protocol, ConnectionProtocolFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (ConnectionStateFilter != "All"
            && !string.Equals(connection.State, ConnectionStateFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (ConnectionProcessIdFilter is int processId && connection.ProcessId != processId)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(ConnectionFilter))
        {
            return true;
        }

        return connection.LocalEndpoint.Contains(ConnectionFilter, StringComparison.OrdinalIgnoreCase)
            || connection.RemoteEndpoint.Contains(ConnectionFilter, StringComparison.OrdinalIgnoreCase)
            || connection.ProcessName.Contains(ConnectionFilter, StringComparison.OrdinalIgnoreCase)
            || connection.State.Contains(ConnectionFilter, StringComparison.OrdinalIgnoreCase)
            || connection.ProcessId.ToString(CultureInfo.InvariantCulture).Contains(ConnectionFilter, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsKnownPage(string page)
    {
        return page is "Dashboard" or "Processes" or "Network" or "Connections" or "Sensors" or "Alerts" or "Settings";
    }

    private static double CalculateNetworkChartMaximum(IEnumerable<double> values)
    {
        var maximum = values.DefaultIfEmpty(0).Max();
        if (double.IsNaN(maximum) || double.IsInfinity(maximum) || maximum <= 100)
        {
            return 100;
        }

        return Math.Ceiling(maximum * 1.2 / 100.0) * 100;
    }

    private static string FormatRate(double bytesPerSecond)
    {
        if (bytesPerSecond <= 0 || double.IsNaN(bytesPerSecond) || double.IsInfinity(bytesPerSecond))
        {
            return "0 B/s";
        }

        string[] units = { "B/s", "KB/s", "MB/s", "GB/s", "TB/s" };
        var order = Math.Clamp((int)Math.Floor(Math.Log(bytesPerSecond, 1024)), 0, units.Length - 1);
        return $"{bytesPerSecond / Math.Pow(1024, order):0.0} {units[order]}";
    }

    private static string FormatBytes(double bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        string[] units = { "B", "KB", "MB", "GB", "TB" };
        var order = Math.Clamp((int)Math.Floor(Math.Log(bytes, 1024)), 0, units.Length - 1);
        return $"{bytes / Math.Pow(1024, order):0.0} {units[order]}";
    }
}
