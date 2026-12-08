using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using RotinaImpressao.Core.Models;
using RotinaImpressao.Diagnostics;
using RotinaImpressao.Infrastructure;
using RotinaImpressao.PrinterManager;
using RotinaImpressao.Services;

namespace RotinaImpressao.App;

public partial class MainWindow : Window
{
    private const string VirtualHostName = "app.rotinaimpressao.local";

    private readonly ActivityLogger _logger;
    private readonly PrivilegeService _privilegeService;
    private readonly SettingsService _settingsService;
    private readonly SpoolerService _spoolerService;
    private readonly PrintQueueService _queueService;
    private readonly PrinterManagementService _printerService;
    private readonly PortAndDriverService _portAndDriverService;
    private readonly NetworkDiagnosticsService _networkService;
    private readonly SmartDiagnosticsService _diagnosticsService;
    private readonly ReportingService _reportingService;
    private readonly BackupRestoreService _backupService;
    private readonly DashboardService _dashboardService;
    private readonly WebBridge _bridge;

    private readonly DispatcherTimer _autoRefreshTimer;
    private bool _isRefreshing;

    public MainWindow()
    {
        InitializeComponent();

        _logger = new ActivityLogger();
        _privilegeService = new PrivilegeService(_logger);
        _settingsService = new SettingsService(_logger);
        _spoolerService = new SpoolerService(_logger, _privilegeService);
        _queueService = new PrintQueueService(_logger);
        _printerService = new PrinterManagementService(_logger, _queueService, _spoolerService);
        _portAndDriverService = new PortAndDriverService(_logger, _privilegeService);
        _networkService = new NetworkDiagnosticsService(_logger, _printerService);
        _diagnosticsService = new SmartDiagnosticsService(
            _spoolerService, _printerService, _queueService, _portAndDriverService, _networkService, _settingsService, _logger);
        _reportingService = new ReportingService(_logger);
        _backupService = new BackupRestoreService(_printerService, _portAndDriverService, _logger);
        _dashboardService = new DashboardService(
            _printerService, _queueService, _spoolerService, _privilegeService, _settingsService, _logger);

        _autoRefreshTimer = new DispatcherTimer();
        _autoRefreshTimer.Tick += async (_, _) => await PushAutoRefreshAsync();

        _bridge = new WebBridge(
            _dashboardService,
            _printerService,
            _queueService,
            _portAndDriverService,
            _spoolerService,
            _networkService,
            _diagnosticsService,
            _reportingService,
            _backupService,
            _settingsService,
            _privilegeService,
            _logger,
            PostMessageToWeb,
            ApplyAutoRefreshSettings,
            () => this);

        Loaded += MainWindow_Loaded;
        Closed += (_, _) => _autoRefreshTimer.Stop();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Info("Aplicação", "Arranque", $"RotinaImpressao iniciada (Administrador: {(_privilegeService.IsAdministrator() ? "Sim" : "Não")}).");

            var uiDir = UiAssetProvider.EnsureUiFolderReady();
            Directory.CreateDirectory(AppPaths.WebView2UserDataFolder);

            var env = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: AppPaths.WebView2UserDataFolder);

            await WebView.EnsureCoreWebView2Async(env);

            var core = WebView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
#if !DEBUG
            core.Settings.AreDevToolsEnabled = false;
#endif

            core.SetVirtualHostNameToFolderMapping(
                VirtualHostName,
                uiDir,
                CoreWebView2HostResourceAccessKind.Allow);

            core.WebMessageReceived += async (_, args) =>
            {
                var json = args.WebMessageAsJson;
                await _bridge.HandleMessageAsync(json);
            };

            core.NavigationCompleted += (_, _) =>
            {
                LoadingOverlay.Visibility = Visibility.Collapsed;
                ApplyAutoRefreshSettings(_settingsService.Load());
            };

            core.Navigate($"https://{VirtualHostName}/index.html");
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(
                "O Microsoft Edge WebView2 Runtime não está instalado neste computador.\n\nPor favor instale o WebView2 Evergreen Runtime a partir do site oficial da Microsoft.",
                "RotinaImpressao — WebView2 Necessário",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            Close();
        }
        catch (Exception ex)
        {
            _logger.Error("Aplicação", "Inicialização WebView2", "Erro ao inicializar interface.", ex: ex);
            MessageBox.Show(
                $"Erro ao inicializar a interface gráfica:\n{ex.Message}",
                "RotinaImpressao",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void PostMessageToWeb(string json)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => PostMessageToWeb(json));
            return;
        }

        try
        {
            WebView?.CoreWebView2?.PostWebMessageAsJson(json);
        }
        catch
        {
            // Ignore when closing
        }
    }

    private void ApplyAutoRefreshSettings(AppSettings settings)
    {
        _autoRefreshTimer.Stop();
        if (settings.AutoRefreshEnabled)
        {
            _autoRefreshTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(settings.AutoRefreshIntervalSeconds, 3, 300));
            _autoRefreshTimer.Start();
        }
    }

    private async Task PushAutoRefreshAsync()
    {
        if (_isRefreshing || WebView?.CoreWebView2 is null) return;
        _isRefreshing = true;
        try
        {
            var snap = await _dashboardService.GetSnapshotAsync();
            _bridge.PushEvent("snapshotUpdated", new
            {
                summary = snap.Summary,
                printers = snap.Printers,
                jobs = snap.Jobs,
                activity = snap.Activity
            });
        }
        catch
        {
            // Silently ignore transient polling failures
        }
        finally
        {
            _isRefreshing = false;
        }
    }
}
