using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;
using RotinaImpressao.Infrastructure;
using RotinaImpressao.Services;

namespace RotinaImpressao.App;

public sealed class WebBridge
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly DashboardService _dashboardService;
    private readonly IPrinterManagementService _printerService;
    private readonly IPrintQueueService _queueService;
    private readonly IPortAndDriverService _portAndDriverService;
    private readonly ISpoolerService _spoolerService;
    private readonly INetworkDiagnosticsService _networkService;
    private readonly ISmartDiagnosticsService _diagnosticsService;
    private readonly IReportingService _reportingService;
    private readonly IBackupRestoreService _backupService;
    private readonly ISettingsService _settingsService;
    private readonly IPrivilegeService _privilegeService;
    private readonly IActivityLogger _logger;
    private readonly Action<string> _postMessage;
    private readonly Action<AppSettings> _onSettingsUpdated;
    private readonly Func<Window> _getWindow;

    private DiagnosticReport? _lastDiagnosticReport;

    public WebBridge(
        DashboardService dashboardService,
        IPrinterManagementService printerService,
        IPrintQueueService queueService,
        IPortAndDriverService portAndDriverService,
        ISpoolerService spoolerService,
        INetworkDiagnosticsService networkService,
        ISmartDiagnosticsService diagnosticsService,
        IReportingService reportingService,
        IBackupRestoreService backupService,
        ISettingsService settingsService,
        IPrivilegeService privilegeService,
        IActivityLogger logger,
        Action<string> postMessage,
        Action<AppSettings> onSettingsUpdated,
        Func<Window> getWindow)
    {
        _dashboardService = dashboardService;
        _printerService = printerService;
        _queueService = queueService;
        _portAndDriverService = portAndDriverService;
        _spoolerService = spoolerService;
        _networkService = networkService;
        _diagnosticsService = diagnosticsService;
        _reportingService = reportingService;
        _backupService = backupService;
        _settingsService = settingsService;
        _privilegeService = privilegeService;
        _logger = logger;
        _postMessage = postMessage;
        _onSettingsUpdated = onSettingsUpdated;
        _getWindow = getWindow;
    }

    public async Task HandleMessageAsync(string rawJson)
    {
        string requestId = string.Empty;
        string method = string.Empty;

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            requestId = root.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
            method = root.TryGetProperty("method", out var mEl) ? mEl.GetString() ?? string.Empty : string.Empty;
            var payload = root.TryGetProperty("params", out var pEl) ? pEl.Clone() : default;

            var result = await DispatchAsync(method, payload);
            SendResponse(requestId, true, result, null);
        }
        catch (Exception ex)
        {
            _logger.Error("Bridge", method, $"Erro ao processar pedido '{method}'.", ex: ex);
            SendResponse(requestId, false, null, ex.Message);
        }
    }

    public void PushEvent(string eventName, object payload)
    {
        var envelope = JsonSerializer.Serialize(new { type = "event", @event = eventName, data = payload }, JsonOptions);
        _postMessage(envelope);
    }

    private void SendResponse(string id, bool ok, object? data, string? error)
    {
        var envelope = JsonSerializer.Serialize(new { type = "response", id, ok, data, error }, JsonOptions);
        _postMessage(envelope);
    }

    private async Task<object?> DispatchAsync(string method, JsonElement p)
    {
        switch (method)
        {
            case "app.init":
                var settings = _settingsService.Load();
                var snap = await _dashboardService.GetSnapshotAsync();
                return new
                {
                    appVersion = "1.0.0",
                    machineName = Environment.MachineName,
                    userName = Environment.UserName,
                    osVersion = Environment.OSVersion.VersionString,
                    isAdmin = _privilegeService.IsAdministrator(),
                    settings,
                    summary = snap.Summary,
                    printers = snap.Printers,
                    jobs = snap.Jobs,
                    activity = snap.Activity
                };

            case "dashboard.snapshot":
                var s = await _dashboardService.GetSnapshotAsync();
                return new { summary = s.Summary, printers = s.Printers, jobs = s.Jobs, activity = s.Activity };

            // Printers
            case "printers.list":
                return await _printerService.GetAllPrintersAsync();

            case "printers.details":
            {
                var name = GetStr(p, "printerName");
                var printer = await _printerService.GetPrinterAsync(name);
                var advanced = await _printerService.GetAdvancedPropertiesAsync(name);
                var jobs = await _queueService.GetPrintJobsAsync(name, _settingsService.Load().StuckJobThresholdMinutes);
                var allPorts = await _portAndDriverService.GetAllPortsAsync();
                var allDrivers = await _portAndDriverService.GetAllDriversAsync();
                var port = allPorts.FirstOrDefault(x => string.Equals(x.Name, printer?.PortName, StringComparison.OrdinalIgnoreCase));
                var driver = allDrivers.FirstOrDefault(x => string.Equals(x.Name, printer?.DriverName, StringComparison.OrdinalIgnoreCase));
                var history = _logger.GetRecent(100, name);
                return new { printer, advanced, jobs, port, driver, availablePorts = allPorts, history };
            }

            case "printers.setOnline":
                return await _printerService.SetPrinterOnlineAsync(GetStr(p, "printerName"));

            case "printers.bringOutOfOffline":
                return await _printerService.BringPrinterOutOfOfflineAsync(GetStr(p, "printerName"));

            case "printers.setDefault":
                return await _printerService.SetDefaultPrinterAsync(GetStr(p, "printerName"));

            case "printers.changePort":
                return await _printerService.ChangePrinterPortAsync(GetStr(p, "printerName"), GetStr(p, "newPortName"));

            case "printers.printTestPage":
                return await _printerService.PrintTestPageAsync(GetStr(p, "printerName"));

            case "printers.pause":
                return await _printerService.PausePrinterAsync(GetStr(p, "printerName"));

            case "printers.resume":
                return await _printerService.ResumePrinterAsync(GetStr(p, "printerName"));

            case "printers.openQueue":
                return await _printerService.OpenWindowsQueueAsync(GetStr(p, "printerName"));

            case "printers.updateMetadata":
                return await _printerService.UpdatePrinterMetadataAsync(
                    GetStr(p, "printerName"),
                    GetOptionalStr(p, "location"),
                    GetOptionalStr(p, "comment"));

            // Print Queues & Jobs
            case "queues.list":
            {
                var printerFilter = GetOptionalStr(p, "printerName");
                var threshold = _settingsService.Load().StuckJobThresholdMinutes;
                return await _queueService.GetPrintJobsAsync(printerFilter, threshold);
            }

            case "queues.deleteJob":
                return await _queueService.DeleteJobAsync(GetStr(p, "printerName"), GetInt(p, "jobId"));

            case "queues.clearQueue":
                return await _queueService.ClearQueueAsync(GetStr(p, "printerName"));

            case "queues.clearBlocked":
                return await _queueService.ClearBlockedJobsAsync(
                    GetOptionalStr(p, "printerName"),
                    _settingsService.Load().StuckJobThresholdMinutes);

            // Spooler
            case "spooler.status":
                return await _spoolerService.GetStatusAsync();

            case "spooler.restart":
                return await _spoolerService.RestartSpoolerAsync();

            case "spooler.start":
                return await _spoolerService.StartSpoolerAsync();

            // Ports & Drivers
            case "ports.list":
                return await _portAndDriverService.GetAllPortsAsync();

            case "ports.create":
            {
                var req = JsonSerializer.Deserialize<CreatePortRequest>(p.GetRawText(), JsonOptions)
                          ?? new CreatePortRequest();
                return await _portAndDriverService.CreateTcpIpPortAsync(req);
            }

            case "ports.update":
            {
                var req = JsonSerializer.Deserialize<UpdatePortRequest>(p.GetRawText(), JsonOptions)
                          ?? new UpdatePortRequest();
                return await _portAndDriverService.UpdateTcpIpPortAsync(req);
            }

            case "ports.delete":
                return await _portAndDriverService.DeleteUnusedPortAsync(GetStr(p, "portName"));

            case "ports.audit":
                return await _portAndDriverService.DetectMisconfiguredPortsAsync(_settingsService.Load().TcpTimeoutMs);

            case "drivers.list":
                return await _portAndDriverService.GetAllDriversAsync();

            // Network & Connectivity Diagnostics
            case "network.ping":
                return await _networkService.PingHostAsync(
                    GetStr(p, "target"),
                    GetInt(p, "count", 3),
                    _settingsService.Load().PingTimeoutMs);

            case "network.testTcp":
                return await _networkService.TestTcpPortAsync(
                    GetStr(p, "host"),
                    GetInt(p, "port", 9100),
                    _settingsService.Load().TcpTimeoutMs);

            case "network.testPrinter":
            {
                var name = GetStr(p, "printerName");
                var printer = await _printerService.GetPrinterAsync(name);
                if (printer is null) return OperationResult.Fail($"Impressora '{name}' não encontrada.");
                var cfg = _settingsService.Load();
                return await _networkService.TestPrinterConnectivityAsync(printer, cfg.DiagnosticTcpPorts, cfg.TcpTimeoutMs);
            }

            case "network.detectByIp":
            {
                var ip = GetStr(p, "ipAddress");
                var found = await _networkService.DetectPrinterByIpAsync(ip, _settingsService.Load().TcpTimeoutMs);
                return new { found = found is not null, device = found };
            }

            case "network.scan":
            {
                var subnet = GetOptionalStr(p, "subnet");
                var progress = new Progress<(int completed, int total, string message)>(info =>
                {
                    PushEvent("scanProgress", new { info.completed, info.total, info.message });
                });
                return await _networkService.ScanLocalNetworkAsync(subnet, 500, progress);
            }

            // Smart Diagnostics
            case "diagnostics.runSystem":
                _lastDiagnosticReport = await _diagnosticsService.RunSystemDiagnosticsAsync();
                return _lastDiagnosticReport;

            case "diagnostics.runPrinter":
                _lastDiagnosticReport = await _diagnosticsService.RunPrinterDiagnosticsAsync(GetStr(p, "printerName"));
                return _lastDiagnosticReport;

            case "diagnostics.autoFix":
                return await _diagnosticsService.ExecuteAutoFixAsync(
                    GetStr(p, "action"),
                    GetOptionalStr(p, "printerName"),
                    GetOptionalStr(p, "portName"));

            // Export & Reports
            case "reports.exportCsv":
            {
                var defaultName = $"RotinaImpressao_Inventario_{DateTime.Now:yyyyMMdd_HHmm}.csv";
                var path = ShowSaveDialog("Exportar Inventário CSV", "Ficheiro CSV (*.csv)|*.csv", defaultName, AppPaths.ExportsDirectory);
                if (path is null) return OperationResult.Fail("Exportação cancelada pelo utilizador.", errorCode: "CANCELLED");
                var printers = await _printerService.GetAllPrintersAsync();
                return await _reportingService.ExportInventoryCsvAsync(printers, path);
            }

            case "reports.exportHtml":
            {
                var defaultName = $"RotinaImpressao_Inventario_{DateTime.Now:yyyyMMdd_HHmm}.html";
                var path = ShowSaveDialog("Exportar Inventário HTML", "Página HTML (*.html)|*.html", defaultName, AppPaths.ExportsDirectory);
                if (path is null) return OperationResult.Fail("Exportação cancelada pelo utilizador.", errorCode: "CANCELLED");
                var snapData = await _dashboardService.GetSnapshotAsync();
                return await _reportingService.ExportInventoryHtmlAsync(snapData.Printers, snapData.Summary, path);
            }

            case "reports.exportDiagnosticPdf":
            {
                var printerName = GetOptionalStr(p, "printerName");
                var report = _lastDiagnosticReport;
                if (report is null || (!string.IsNullOrWhiteSpace(printerName) && !string.Equals(report.PrinterName, printerName, StringComparison.OrdinalIgnoreCase)))
                {
                    report = string.IsNullOrWhiteSpace(printerName)
                        ? await _diagnosticsService.RunSystemDiagnosticsAsync()
                        : await _diagnosticsService.RunPrinterDiagnosticsAsync(printerName);
                    _lastDiagnosticReport = report;
                }

                var safeScope = string.IsNullOrWhiteSpace(printerName) ? "Sistema" : SanitizeFilename(printerName);
                var defaultName = $"RotinaImpressao_Diagnostico_{safeScope}_{DateTime.Now:yyyyMMdd_HHmm}.pdf";
                var path = ShowSaveDialog("Guardar Relatório Técnico PDF", "Documento PDF (*.pdf)|*.pdf", defaultName, AppPaths.ExportsDirectory);
                if (path is null) return OperationResult.Fail("Exportação cancelada pelo utilizador.", errorCode: "CANCELLED");

                return await _reportingService.ExportDiagnosticPdfAsync(report, path);
            }

            // Backup & Restore
            case "backup.create":
            {
                var defaultName = $"RotinaImpressao_Backup_{Environment.MachineName}_{DateTime.Now:yyyyMMdd_HHmm}.json";
                var path = ShowSaveDialog("Guardar Cópia de Segurança", "Cópia de Segurança RotinaImpressao (*.json)|*.json", defaultName, AppPaths.BackupsDirectory);
                if (path is null) return OperationResult.Fail("Cópia de segurança cancelada.", errorCode: "CANCELLED");
                return await _backupService.CreateBackupAsync(path);
            }

            case "backup.selectAndInspect":
            {
                var path = ShowOpenDialog("Selecionar Cópia de Segurança", "Cópia de Segurança (*.json)|*.json", AppPaths.BackupsDirectory);
                if (path is null) return new { cancelled = true };
                var pkg = await _backupService.InspectBackupAsync(path);
                return new { cancelled = false, filePath = path, valid = pkg is not null, package = pkg };
            }

            case "backup.restore":
                return await _backupService.RestoreBackupAsync(GetStr(p, "filePath"));

            // Settings, Logs, Security
            case "settings.get":
                return _settingsService.Load();

            case "settings.save":
            {
                var updated = JsonSerializer.Deserialize<AppSettings>(p.GetRawText(), JsonOptions) ?? new AppSettings();
                var res = _settingsService.Save(updated);
                if (res.Success) _onSettingsUpdated(updated);
                return res;
            }

            case "logs.recent":
                return _logger.GetRecent(GetInt(p, "maxCount", 200), GetOptionalStr(p, "printerName"));

            case "logs.clear":
                _logger.Clear();
                return OperationResult.Ok("Histórico de atividade limpo em memória.");

            case "logs.openFolder":
                Process.Start(new ProcessStartInfo { FileName = AppPaths.LogsDirectory, UseShellExecute = true });
                return OperationResult.Ok("Pasta de registos aberta.");

            case "security.requestElevation":
            {
                var res = _privilegeService.RequestElevation();
                if (res.Success && !_privilegeService.IsAdministrator())
                {
                    _ = Application.Current.Dispatcher.BeginInvoke(() => Application.Current.Shutdown());
                }
                return res;
            }

            case "shell.openPath":
            {
                var target = GetStr(p, "path");
                if (File.Exists(target) || Directory.Exists(target))
                {
                    Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
                    return OperationResult.Ok("Aberto no Explorador do Windows.");
                }
                return OperationResult.Fail("Ficheiro ou pasta não encontrado.");
            }

            default:
                throw new InvalidOperationException($"Método desconhecido: {method}");
        }
    }

    private string? ShowSaveDialog(string title, string filter, string fileName, string initialDir)
    {
        return Application.Current.Dispatcher.Invoke(() =>
        {
            Directory.CreateDirectory(initialDir);
            var dlg = new SaveFileDialog
            {
                Title = title,
                Filter = filter,
                FileName = fileName,
                InitialDirectory = initialDir
            };
            return dlg.ShowDialog(_getWindow()) == true ? dlg.FileName : null;
        });
    }

    private string? ShowOpenDialog(string title, string filter, string initialDir)
    {
        return Application.Current.Dispatcher.Invoke(() =>
        {
            Directory.CreateDirectory(initialDir);
            var dlg = new OpenFileDialog
            {
                Title = title,
                Filter = filter,
                InitialDirectory = initialDir
            };
            return dlg.ShowDialog(_getWindow()) == true ? dlg.FileName : null;
        });
    }

    private static string GetStr(JsonElement p, string prop)
    {
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String)
            return el.GetString() ?? string.Empty;
        return string.Empty;
    }

    private static string? GetOptionalStr(JsonElement p, string prop)
    {
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String)
        {
            var s = el.GetString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
        return null;
    }

    private static int GetInt(JsonElement p, string prop, int fallback = 0)
    {
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty(prop, out var el) && el.TryGetInt32(out int v))
            return v;
        return fallback;
    }

    private static string SanitizeFilename(string input)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(input.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}
