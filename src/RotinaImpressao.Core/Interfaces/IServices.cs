using RotinaImpressao.Core.Models;

namespace RotinaImpressao.Core.Interfaces;

public interface IActivityLogger
{
    void Log(string level, string category, string action, string message, string? printerName = null, bool isAdminOperation = false);
    void Info(string category, string action, string message, string? printerName = null);
    void Success(string category, string action, string message, string? printerName = null, bool isAdminOperation = false);
    void Warning(string category, string action, string message, string? printerName = null);
    void Error(string category, string action, string message, string? printerName = null, Exception? ex = null);
    IReadOnlyList<ActivityLogEntry> GetRecent(int maxCount = 200, string? printerFilter = null);
    void Clear();
    string GetLogFilePath();
}

public interface ISettingsService
{
    AppSettings Load();
    OperationResult Save(AppSettings settings);
    bool IsStartWithWindowsEnabled();
    OperationResult SetStartWithWindows(bool enabled, string executablePath);
}

public interface IPrivilegeService
{
    bool IsAdministrator();
    OperationResult RequestElevation();
}

public interface IPrinterManagementService
{
    Task<List<PrinterInfo>> GetAllPrintersAsync(CancellationToken ct = default);
    Task<PrinterInfo?> GetPrinterAsync(string printerName, CancellationToken ct = default);
    Task<PrinterAdvancedProperties?> GetAdvancedPropertiesAsync(string printerName, CancellationToken ct = default);
    Task<OperationResult> SetPrinterOnlineAsync(string printerName, CancellationToken ct = default);
    Task<OperationResult> BringPrinterOutOfOfflineAsync(string printerName, CancellationToken ct = default);
    Task<OperationResult> SetDefaultPrinterAsync(string printerName, CancellationToken ct = default);
    Task<OperationResult> ChangePrinterPortAsync(string printerName, string newPortName, CancellationToken ct = default);
    Task<OperationResult> PrintTestPageAsync(string printerName, CancellationToken ct = default);
    Task<OperationResult> PausePrinterAsync(string printerName, CancellationToken ct = default);
    Task<OperationResult> ResumePrinterAsync(string printerName, CancellationToken ct = default);
    Task<OperationResult> OpenWindowsQueueAsync(string printerName);
    Task<OperationResult> UpdatePrinterMetadataAsync(string printerName, string? location, string? comment, CancellationToken ct = default);
}

public interface IPrintQueueService
{
    Task<List<PrintJobInfo>> GetPrintJobsAsync(string? printerName = null, int stuckThresholdMinutes = 10, CancellationToken ct = default);
    Task<OperationResult> DeleteJobAsync(string printerName, int jobId, CancellationToken ct = default);
    Task<OperationResult> ClearQueueAsync(string printerName, CancellationToken ct = default);
    Task<OperationResult> ClearBlockedJobsAsync(string? printerName = null, int stuckThresholdMinutes = 10, CancellationToken ct = default);
}

public interface IPortAndDriverService
{
    Task<List<PrinterPortInfo>> GetAllPortsAsync(CancellationToken ct = default);
    Task<OperationResult> CreateTcpIpPortAsync(CreatePortRequest request, CancellationToken ct = default);
    Task<OperationResult> UpdateTcpIpPortAsync(UpdatePortRequest request, CancellationToken ct = default);
    Task<OperationResult> DeleteUnusedPortAsync(string portName, CancellationToken ct = default);
    Task<List<PrinterDriverInfo>> GetAllDriversAsync(CancellationToken ct = default);
    Task<List<PortConfigIssue>> DetectMisconfiguredPortsAsync(int tcpTimeoutMs = 1500, CancellationToken ct = default);
}

public interface ISpoolerService
{
    Task<SpoolerStatusInfo> GetStatusAsync(CancellationToken ct = default);
    Task<OperationResult> RestartSpoolerAsync(CancellationToken ct = default);
    Task<OperationResult> StartSpoolerAsync(CancellationToken ct = default);
}

public interface INetworkDiagnosticsService
{
    Task<PingTestResult> PingHostAsync(string target, int count = 3, int timeoutMs = 1500, CancellationToken ct = default);
    Task<TcpPortTestResult> TestTcpPortAsync(string host, int port, int timeoutMs = 2000, CancellationToken ct = default);
    Task<ConnectivityTestResult> TestPrinterConnectivityAsync(PrinterInfo printer, IEnumerable<int>? extraPorts = null, int timeoutMs = 2000, CancellationToken ct = default);
    Task<List<NetworkPrinterDiscovery>> ScanLocalNetworkAsync(string? subnetOverride = null, int timeoutMs = 600, IProgress<(int completed, int total, string message)>? progress = null, CancellationToken ct = default);
    Task<NetworkPrinterDiscovery?> DetectPrinterByIpAsync(string ipAddress, int timeoutMs = 1500, CancellationToken ct = default);
}

public interface ISmartDiagnosticsService
{
    Task<DiagnosticReport> RunSystemDiagnosticsAsync(CancellationToken ct = default);
    Task<DiagnosticReport> RunPrinterDiagnosticsAsync(string printerName, CancellationToken ct = default);
    Task<OperationResult> ExecuteAutoFixAsync(string action, string? printerName, string? portName, CancellationToken ct = default);
}

public interface IReportingService
{
    Task<OperationResult> ExportInventoryCsvAsync(IEnumerable<PrinterInfo> printers, string filePath, CancellationToken ct = default);
    Task<OperationResult> ExportInventoryHtmlAsync(IEnumerable<PrinterInfo> printers, DashboardSummary summary, string filePath, CancellationToken ct = default);
    Task<OperationResult> ExportDiagnosticPdfAsync(DiagnosticReport report, string filePath, CancellationToken ct = default);
}

public interface IBackupRestoreService
{
    Task<OperationResult> CreateBackupAsync(string filePath, CancellationToken ct = default);
    Task<RestoreResult> RestoreBackupAsync(string filePath, CancellationToken ct = default);
    Task<BackupPackage?> InspectBackupAsync(string filePath, CancellationToken ct = default);
}
