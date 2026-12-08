using System.Diagnostics;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.Management;
using System.Printing;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;
using RotinaImpressao.Core.Validation;
using RotinaImpressao.PrinterManager.Interop;

namespace RotinaImpressao.PrinterManager;

public sealed partial class PrinterManagementService : IPrinterManagementService
{
    private readonly IActivityLogger _logger;
    private readonly IPrintQueueService _queueService;
    private readonly ISpoolerService _spoolerService;

    private static readonly string[] KnownManufacturers =
    [
        "HP", "Hewlett-Packard", "Canon", "Epson", "Brother", "Xerox", "Ricoh",
        "Kyocera", "Lexmark", "Konica Minolta", "Samsung", "Sharp", "Toshiba",
        "OKI", "Zebra", "Dymo", "Pantum", "Microsoft", "Adobe", "Foxit", "PDFCreator",
        "Dell", "Fujitsu", "Star", "Bixolon", "Honeywell", "SATO", "TSC", "Citizen"
    ];

    [GeneratedRegex(@"\b(\d{1,3}(?:\.\d{1,3}){3})\b", RegexOptions.Compiled)]
    private static partial Regex EmbeddedIpRegex();

    public PrinterManagementService(
        IActivityLogger logger,
        IPrintQueueService queueService,
        ISpoolerService spoolerService)
    {
        _logger = logger;
        _queueService = queueService;
        _spoolerService = spoolerService;
    }

    public async Task<List<PrinterInfo>> GetAllPrintersAsync(CancellationToken ct = default)
    {
        var jobsTask = _queueService.GetPrintJobsAsync(null, 10, ct);

        var printers = await Task.Run(() =>
        {
            var portIpMap = BuildPortIpMap();
            var list = new List<PrinterInfo>();

            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_Printer");
                using var results = searcher.Get();

                foreach (ManagementObject obj in results)
                {
                    ct.ThrowIfCancellationRequested();

                    var name = obj["Name"]?.ToString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    var driver = obj["DriverName"]?.ToString() ?? string.Empty;
                    var port = obj["PortName"]?.ToString() ?? string.Empty;
                    var workOffline = Convert.ToBoolean(obj["WorkOffline"] ?? false);
                    var isDefault = Convert.ToBoolean(obj["Default"] ?? false);
                    var isNetwork = Convert.ToBoolean(obj["Network"] ?? false);
                    var isShared = Convert.ToBoolean(obj["Shared"] ?? false);
                    var shareName = obj["ShareName"]?.ToString() ?? string.Empty;
                    var location = obj["Location"]?.ToString() ?? string.Empty;
                    var comment = obj["Comment"]?.ToString() ?? string.Empty;
                    var attributes = Convert.ToUInt32(obj["Attributes"] ?? 0u);
                    var printerStatus = Convert.ToUInt16(obj["PrinterStatus"] ?? 0);
                    var extStatus = Convert.ToUInt16(obj["ExtendedPrinterStatus"] ?? 0);
                    var errorState = Convert.ToUInt16(obj["DetectedErrorState"] ?? 0);
                    var printerState = Convert.ToUInt32(obj["PrinterState"] ?? 0u);

                    var isPaused = extStatus == 1 || printerStatus == 1 || (printerState & 0x00000001) != 0;
                    var isOffline = workOffline ||
                                    (attributes & WinSpoolInterop.PRINTER_ATTRIBUTE_WORK_OFFLINE) != 0 ||
                                    extStatus == 7 ||
                                    (printerState & 0x00000080) != 0;

                    var ip = ResolveIpAddress(port, portIpMap);
                    var (manufacturer, model) = ParseManufacturerAndModel(name, driver);
                    var (health, statusText) = ComputeHealthAndStatus(isOffline, isPaused, printerStatus, extStatus, errorState, printerState);

                    list.Add(new PrinterInfo
                    {
                        Name = name,
                        Manufacturer = manufacturer,
                        Model = model,
                        DriverName = driver,
                        PortName = port,
                        IpAddress = ip,
                        StatusText = statusText,
                        HealthState = health,
                        IsDefault = isDefault,
                        IsOffline = isOffline,
                        IsPaused = isPaused,
                        IsNetwork = isNetwork || !string.IsNullOrEmpty(ip) || port.StartsWith("WSD", StringComparison.OrdinalIgnoreCase),
                        IsShared = isShared,
                        ShareName = shareName,
                        Location = location,
                        Comment = comment,
                        RawStatusCode = printerState,
                        RawAttributes = attributes,
                        DetectedErrorState = TranslateErrorState(errorState),
                        ExtendedPrinterStatus = TranslateExtendedStatus(extStatus),
                        LastUpdatedUtc = DateTime.UtcNow
                    });
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Error("Impressoras", "Listar", "Erro ao enumerar impressoras instaladas no Windows.", ex: ex);
            }

            return list;
        }, ct);

        var jobs = await jobsTask;
        var jobsByPrinter = jobs
            .GroupBy(j => j.PrinterName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        foreach (var printer in printers)
        {
            if (jobsByPrinter.TryGetValue(printer.Name, out var pJobs))
            {
                printer.JobCount = pJobs.Count;
                printer.BlockedJobCount = pJobs.Count(j => j.IsBlocked);
                printer.ErrorJobCount = pJobs.Count(j => j.HasError);

                if (pJobs.Any(j => j.IsPrinting) && !printer.IsOffline && !printer.IsPaused)
                {
                    printer.HealthState = PrinterHealthState.Printing;
                    printer.StatusText = "Em impressão";
                }
                else if ((printer.BlockedJobCount > 0 || printer.ErrorJobCount > 0) && printer.HealthState == PrinterHealthState.Online)
                {
                    printer.HealthState = PrinterHealthState.Warning;
                    printer.StatusText = $"Atenção ({printer.BlockedJobCount} bloqueado(s))";
                }
            }
        }

        return printers.OrderByDescending(p => p.IsDefault).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<PrinterInfo?> GetPrinterAsync(string printerName, CancellationToken ct = default)
    {
        var all = await GetAllPrintersAsync(ct);
        return all.FirstOrDefault(p => string.Equals(p.Name, printerName, StringComparison.OrdinalIgnoreCase));
    }

    public Task<PrinterAdvancedProperties?> GetAdvancedPropertiesAsync(string printerName, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (valid, _) = InputValidator.ValidatePrinterName(printerName);
            if (!valid) return null;

            try
            {
                var escaped = InputValidator.SanitizeWqlLiteral(printerName);
                using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Printer WHERE Name = '{escaped}'");
                using var results = searcher.Get();
                var obj = results.Cast<ManagementObject>().FirstOrDefault();
                if (obj is null) return null;

                var attributes = Convert.ToUInt32(obj["Attributes"] ?? 0u);
                var props = new PrinterAdvancedProperties
                {
                    PrinterName = obj["Name"]?.ToString() ?? printerName,
                    DriverName = obj["DriverName"]?.ToString() ?? string.Empty,
                    PortName = obj["PortName"]?.ToString() ?? string.Empty,
                    PrintProcessor = obj["PrintProcessor"]?.ToString() ?? string.Empty,
                    DataType = obj["DefaultPriority"] is not null ? (obj["PrintJobDataType"]?.ToString() ?? "RAW") : "RAW",
                    SeparatorFile = obj["SeparatorFile"]?.ToString() ?? string.Empty,
                    Location = obj["Location"]?.ToString() ?? string.Empty,
                    Comment = obj["Comment"]?.ToString() ?? string.Empty,
                    ShareName = obj["ShareName"]?.ToString() ?? string.Empty,
                    IsShared = Convert.ToBoolean(obj["Shared"] ?? false),
                    IsPublishedInDirectory = (attributes & WinSpoolInterop.PRINTER_ATTRIBUTE_PUBLISHED) != 0,
                    SpoolEnabled = (attributes & WinSpoolInterop.PRINTER_ATTRIBUTE_DIRECT) == 0,
                    DirectPrinting = (attributes & WinSpoolInterop.PRINTER_ATTRIBUTE_DIRECT) != 0,
                    KeepPrintedDocuments = (attributes & WinSpoolInterop.PRINTER_ATTRIBUTE_KEEPPRINTEDJOBS) != 0,
                    EnableBidi = (attributes & WinSpoolInterop.PRINTER_ATTRIBUTE_ENABLE_BIDI) != 0,
                    WorkOffline = Convert.ToBoolean(obj["WorkOffline"] ?? false),
                    HorizontalResolutionDpi = Convert.ToInt32(obj["HorizontalResolution"] ?? 0),
                    VerticalResolutionDpi = Convert.ToInt32(obj["VerticalResolution"] ?? 0),
                    Priority = Convert.ToInt32(obj["Priority"] ?? 1),
                    DefaultPriority = Convert.ToInt32(obj["DefaultPriority"] ?? 1),
                    RawAttributes = attributes,
                    AttributesSummary = DescribeAttributes(attributes)
                };

                if (obj["CapabilityDescriptions"] is string[] capDescs)
                {
                    props.Capabilities.AddRange(capDescs);
                    props.SupportsColor = capDescs.Any(c => c.Contains("Color", StringComparison.OrdinalIgnoreCase));
                    props.SupportsDuplex = capDescs.Any(c => c.Contains("Duplex", StringComparison.OrdinalIgnoreCase));
                }

                // Enrich with System.Printing PrintCapabilities when available
                try
                {
                    using var server = new LocalPrintServer();
                    using var queue = server.GetPrintQueue(printerName);
                    var caps = queue.GetPrintCapabilities();
                    if (caps is not null)
                    {
                        if (caps.OutputColorCapability.Contains(OutputColor.Color))
                            props.SupportsColor = true;
                        if (caps.DuplexingCapability.Any(d => d is Duplexing.TwoSidedLongEdge or Duplexing.TwoSidedShortEdge))
                            props.SupportsDuplex = true;

                        foreach (var media in caps.PageMediaSizeCapability.Take(20))
                        {
                            if (media.PageMediaSizeName.HasValue)
                                props.SupportedPaperSizes.Add(media.PageMediaSizeName.Value.ToString());
                        }
                    }
                }
                catch
                {
                    // Some virtual or remote drivers don't expose PrintTicket capabilities
                }

                return props;
            }
            catch (Exception ex)
            {
                _logger.Error("Impressoras", "Propriedades Avançadas", $"Erro ao consultar propriedades avançadas de '{printerName}'.", printerName, ex);
                return null;
            }
        }, ct);
    }

    public Task<OperationResult> SetPrinterOnlineAsync(string printerName, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (valid, err) = InputValidator.ValidatePrinterName(printerName);
            if (!valid) return OperationResult.Fail(err!);

            try
            {
                var escaped = InputValidator.SanitizeWqlLiteral(printerName);
                using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Printer WHERE Name = '{escaped}'");
                var printer = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (printer is null)
                    return OperationResult.Fail($"Impressora '{printerName}' não encontrada.");

                printer["WorkOffline"] = false;
                printer.Put();

                // Also resume if paused
                WinSpoolInterop.TryExecutePrinterCommand(printerName, WinSpoolInterop.PRINTER_CONTROL_RESUME, out _);

                _logger.Success("Impressoras", "Colocar Online", $"Modo 'Trabalhar Offline' desativado e fila retomada em '{printerName}'.", printerName);
                return OperationResult.Ok(
                    $"Impressora '{printerName}' configurada como Online no Windows.",
                    details: "Nota: Se o equipamento continuar fisicamente desligado ou inacessível na rede, o Windows poderá voltar a marcá-lo como offline.");
            }
            catch (UnauthorizedAccessException)
            {
                return OperationResult.Fail(
                    $"Permissões insuficientes para alterar o estado de '{printerName}'.",
                    "Execute a aplicação como Administrador.",
                    requiresAdmin: true,
                    errorCode: "ACCESS_DENIED");
            }
            catch (ManagementException mex) when (mex.ErrorCode == ManagementStatus.AccessDenied)
            {
                return OperationResult.Fail(
                    $"Acesso negado ao colocar '{printerName}' online.",
                    "Esta operação requer privilégios administrativos.",
                    requiresAdmin: true,
                    errorCode: "ACCESS_DENIED");
            }
            catch (Exception ex)
            {
                _logger.Error("Impressoras", "Colocar Online", $"Falha ao colocar '{printerName}' online.", printerName, ex);
                return OperationResult.Fail($"Falha ao colocar '{printerName}' online.", ex.Message);
            }
        }, ct);
    }

    public async Task<OperationResult> BringPrinterOutOfOfflineAsync(string printerName, CancellationToken ct = default)
    {
        var (valid, err) = InputValidator.ValidatePrinterName(printerName);
        if (!valid) return OperationResult.Fail(err!);

        var steps = new List<string>();
        var spooler = await _spoolerService.GetStatusAsync(ct);
        if (!spooler.IsRunning)
        {
            var startRes = await _spoolerService.StartSpoolerAsync(ct);
            if (!startRes.Success)
                return OperationResult.Fail("O serviço Print Spooler está parado e não foi possível iniciá-lo.", startRes.Message, startRes.RequiresAdmin);
            steps.Add("Serviço Print Spooler iniciado.");
        }

        var onlineRes = await SetPrinterOnlineAsync(printerName, ct);
        if (!onlineRes.Success) return onlineRes;
        steps.Add("Flag 'Trabalhar Offline' removida e fila retomada.");

        var refreshed = await GetPrinterAsync(printerName, ct);
        if (refreshed is not null && refreshed.IsOffline)
        {
            return OperationResult.Ok(
                $"O modo offline do Windows foi limpo, mas '{printerName}' continua a reportar estado offline pelo controlador/hardware.",
                details: "Verifique a alimentação, cabo USB/rede ou execute o Diagnóstico Inteligente para validar conectividade IP/porta.");
        }

        return OperationResult.Ok($"Impressora '{printerName}' recuperada do estado offline com sucesso.", details: string.Join(" ", steps));
    }

    public Task<OperationResult> SetDefaultPrinterAsync(string printerName, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (valid, err) = InputValidator.ValidatePrinterName(printerName);
            if (!valid) return OperationResult.Fail(err!);

            try
            {
                if (WinSpoolInterop.SetDefaultPrinter(printerName))
                {
                    _logger.Success("Impressoras", "Definir Predefinida", $"'{printerName}' definida como impressora predefinida do Windows.", printerName);
                    return OperationResult.Ok($"'{printerName}' foi definida como impressora predefinida do Windows.");
                }

                // Fallback WMI
                var escaped = InputValidator.SanitizeWqlLiteral(printerName);
                using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Printer WHERE Name = '{escaped}'");
                var printer = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (printer is null)
                    return OperationResult.Fail($"Impressora '{printerName}' não encontrada.");

                var ret = Convert.ToUInt32(printer.InvokeMethod("SetDefaultPrinter", null) ?? 1u);
                if (ret == 0)
                {
                    _logger.Success("Impressoras", "Definir Predefinida", $"'{printerName}' definida como predefinida via WMI.", printerName);
                    return OperationResult.Ok($"'{printerName}' definida como impressora predefinida do Windows.");
                }

                return OperationResult.Fail($"O Windows não permitiu definir '{printerName}' como predefinida (código: {ret}).");
            }
            catch (Exception ex)
            {
                _logger.Error("Impressoras", "Definir Predefinida", $"Erro ao definir '{printerName}' como predefinida.", printerName, ex);
                return OperationResult.Fail("Falha ao definir impressora predefinida.", ex.Message);
            }
        }, ct);
    }

    public Task<OperationResult> ChangePrinterPortAsync(string printerName, string newPortName, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (validP, errP) = InputValidator.ValidatePrinterName(printerName);
            if (!validP) return OperationResult.Fail(errP!);

            var (validPort, errPort) = InputValidator.ValidatePortName(newPortName);
            if (!validPort) return OperationResult.Fail(errPort!);

            try
            {
                var escaped = InputValidator.SanitizeWqlLiteral(printerName);
                using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Printer WHERE Name = '{escaped}'");
                var printer = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (printer is null)
                    return OperationResult.Fail($"Impressora '{printerName}' não encontrada.");

                var oldPort = printer["PortName"]?.ToString() ?? string.Empty;
                printer["PortName"] = newPortName.Trim();
                printer.Put();

                _logger.Success("Impressoras", "Alterar Porta", $"Porta de '{printerName}' alterada de '{oldPort}' para '{newPortName.Trim()}'.", printerName, isAdminOperation: true);
                return OperationResult.Ok($"Porta de '{printerName}' alterada para '{newPortName.Trim()}' com sucesso.");
            }
            catch (ManagementException mex) when (mex.ErrorCode == ManagementStatus.AccessDenied)
            {
                return OperationResult.Fail(
                    $"Acesso negado ao alterar a porta de '{printerName}'.",
                    "Alterar portas de impressão requer privilégios de administrador.",
                    requiresAdmin: true,
                    errorCode: "ACCESS_DENIED");
            }
            catch (Exception ex)
            {
                _logger.Error("Impressoras", "Alterar Porta", $"Erro ao alterar a porta de '{printerName}' para '{newPortName}'.", printerName, ex);
                return OperationResult.Fail("Não foi possível alterar a porta da impressora.", ex.Message);
            }
        }, ct);
    }

    public Task<OperationResult> PrintTestPageAsync(string printerName, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (valid, err) = InputValidator.ValidatePrinterName(printerName);
            if (!valid) return OperationResult.Fail(err!);

            try
            {
                // Primary: Official Windows Test Page via WMI Win32_Printer.PrintTestPage
                var escaped = InputValidator.SanitizeWqlLiteral(printerName);
                using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Printer WHERE Name = '{escaped}'");
                var printer = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (printer is null)
                    return OperationResult.Fail($"Impressora '{printerName}' não encontrada.");

                var ret = Convert.ToUInt32(printer.InvokeMethod("PrintTestPage", null) ?? 1u);
                if (ret == 0)
                {
                    _logger.Success("Impressoras", "Página de Teste", $"Página de teste do Windows enviada para '{printerName}'.", printerName);
                    return OperationResult.Ok($"Página de teste enviada com sucesso para '{printerName}'.");
                }

                // Fallback: GDI+ formatted diagnostic test page
                using var pd = new PrintDocument();
                pd.PrinterSettings.PrinterName = printerName;
                if (!pd.PrinterSettings.IsValid)
                    return OperationResult.Fail($"A impressora '{printerName}' não está pronta para receber trabalhos.");

                pd.DocumentName = "RotinaImpressao - Página de Teste";
                var port = printer["PortName"]?.ToString() ?? "N/A";
                var driver = printer["DriverName"]?.ToString() ?? "N/A";

                pd.PrintPage += (_, e) =>
                {
                    if (e.Graphics is null) return;
                    using var titleFont = new Font("Segoe UI", 18, FontStyle.Bold);
                    using var subFont = new Font("Segoe UI", 11, FontStyle.Regular);
                    using var bodyFont = new Font("Consolas", 10, FontStyle.Regular);
                    using var darkBrush = new SolidBrush(Color.FromArgb(11, 25, 44));
                    using var accentBrush = new SolidBrush(Color.FromArgb(0, 123, 255));
                    using var accentPen = new Pen(Color.FromArgb(0, 123, 255), 2);

                    float x = e.MarginBounds.Left;
                    float y = e.MarginBounds.Top;

                    e.Graphics.DrawString("RotinaImpressao — Página de Teste", titleFont, darkBrush, x, y);
                    y += 34;
                    e.Graphics.DrawString("Controlo total. Impressão sem complicações.", subFont, accentBrush, x, y);
                    y += 24;
                    e.Graphics.DrawLine(accentPen, x, y, e.MarginBounds.Right, y);
                    y += 20;

                    string[] lines =
                    [
                        $"Impressora : {printerName}",
                        $"Porta      : {port}",
                        $"Controlador: {driver}",
                        $"Computador : {Environment.MachineName}",
                        $"Utilizador : {Environment.UserName}",
                        $"Data/Hora  : {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                        "",
                        "Verificação de alinhamento e caracteres: ABCDEFGHIJKLMNOPQRSTUVWXYZ 0123456789 áéíóúçãõ"
                    ];

                    foreach (var line in lines)
                    {
                        e.Graphics.DrawString(line, bodyFont, darkBrush, x, y);
                        y += 22;
                    }
                    e.HasMorePages = false;
                };

                pd.Print();
                _logger.Success("Impressoras", "Página de Teste", $"Página de teste RotinaImpressao enviada para '{printerName}'.", printerName);
                return OperationResult.Ok($"Página de teste enviada com sucesso para '{printerName}'.");
            }
            catch (Exception ex)
            {
                _logger.Error("Impressoras", "Página de Teste", $"Falha ao imprimir página de teste em '{printerName}'.", printerName, ex);
                return OperationResult.Fail($"Não foi possível imprimir a página de teste em '{printerName}'.", ex.Message);
            }
        }, ct);
    }

    public Task<OperationResult> PausePrinterAsync(string printerName, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (valid, err) = InputValidator.ValidatePrinterName(printerName);
            if (!valid) return OperationResult.Fail(err!);

            if (WinSpoolInterop.TryExecutePrinterCommand(printerName, WinSpoolInterop.PRINTER_CONTROL_PAUSE, out int win32Err))
            {
                _logger.Success("Filas", "Pausar Fila", $"Fila da impressora '{printerName}' pausada.", printerName);
                return OperationResult.Ok($"Fila da impressora '{printerName}' pausada.");
            }

            if (win32Err == 5)
                return OperationResult.Fail("Acesso negado ao pausar a fila.", "Execute como Administrador.", requiresAdmin: true, errorCode: "ACCESS_DENIED");

            return OperationResult.Fail($"Não foi possível pausar '{printerName}' (código Win32: {win32Err}).");
        }, ct);
    }

    public Task<OperationResult> ResumePrinterAsync(string printerName, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (valid, err) = InputValidator.ValidatePrinterName(printerName);
            if (!valid) return OperationResult.Fail(err!);

            if (WinSpoolInterop.TryExecutePrinterCommand(printerName, WinSpoolInterop.PRINTER_CONTROL_RESUME, out int win32Err))
            {
                _logger.Success("Filas", "Retomar Fila", $"Fila da impressora '{printerName}' retomada.", printerName);
                return OperationResult.Ok($"Fila da impressora '{printerName}' retomada com sucesso.");
            }

            if (win32Err == 5)
                return OperationResult.Fail("Acesso negado ao retomar a fila.", "Execute como Administrador.", requiresAdmin: true, errorCode: "ACCESS_DENIED");

            return OperationResult.Fail($"Não foi possível retomar '{printerName}' (código Win32: {win32Err}).");
        }, ct);
    }

    public Task<OperationResult> OpenWindowsQueueAsync(string printerName)
    {
        var (valid, err) = InputValidator.ValidatePrinterName(printerName);
        if (!valid) return Task.FromResult(OperationResult.Fail(err!));

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "rundll32.exe"),
                UseShellExecute = false
            };
            psi.ArgumentList.Add("printui.dll,PrintUIEntry");
            psi.ArgumentList.Add("/o");
            psi.ArgumentList.Add("/n");
            psi.ArgumentList.Add(printerName);

            Process.Start(psi);
            _logger.Info("Impressoras", "Abrir Fila Windows", $"Janela nativa de fila aberta para '{printerName}'.", printerName);
            return Task.FromResult(OperationResult.Ok($"Fila de impressão do Windows aberta para '{printerName}'."));
        }
        catch (Exception ex)
        {
            _logger.Error("Impressoras", "Abrir Fila Windows", $"Erro ao abrir fila nativa de '{printerName}'.", printerName, ex);
            return Task.FromResult(OperationResult.Fail("Não foi possível abrir a fila nativa do Windows.", ex.Message));
        }
    }

    public Task<OperationResult> UpdatePrinterMetadataAsync(string printerName, string? location, string? comment, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (valid, err) = InputValidator.ValidatePrinterName(printerName);
            if (!valid) return OperationResult.Fail(err!);

            try
            {
                var escaped = InputValidator.SanitizeWqlLiteral(printerName);
                using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Printer WHERE Name = '{escaped}'");
                var printer = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (printer is null)
                    return OperationResult.Fail($"Impressora '{printerName}' não encontrada.");

                if (location is not null) printer["Location"] = location;
                if (comment is not null) printer["Comment"] = comment;
                printer.Put();

                _logger.Success("Impressoras", "Atualizar Metadados", $"Localização/comentário atualizados em '{printerName}'.", printerName);
                return OperationResult.Ok($"Propriedades de '{printerName}' atualizadas.");
            }
            catch (ManagementException mex) when (mex.ErrorCode == ManagementStatus.AccessDenied)
            {
                return OperationResult.Fail("Acesso negado ao atualizar propriedades.", requiresAdmin: true);
            }
            catch (Exception ex)
            {
                return OperationResult.Fail("Falha ao atualizar metadados da impressora.", ex.Message);
            }
        }, ct);
    }

    private static Dictionary<string, string> BuildPortIpMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, HostAddress FROM Win32_TCPIPPrinterPort");
            foreach (ManagementObject obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString();
                var host = obj["HostAddress"]?.ToString();
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(host))
                    map[name] = host;
            }
        }
        catch { }

        // Supplement from Registry Standard TCP/IP Port Monitor
        try
        {
            using var portsKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Print\Monitors\Standard TCP/IP Port\Ports");
            if (portsKey is not null)
            {
                foreach (var subName in portsKey.GetSubKeyNames())
                {
                    if (map.ContainsKey(subName)) continue;
                    using var sub = portsKey.OpenSubKey(subName);
                    var host = sub?.GetValue("HostName")?.ToString();
                    var ip = sub?.GetValue("IPAddress")?.ToString();
                    var resolved = !string.IsNullOrWhiteSpace(ip) ? ip : host;
                    if (!string.IsNullOrWhiteSpace(resolved))
                        map[subName] = resolved;
                }
            }
        }
        catch { }

        return map;
    }

    private static string ResolveIpAddress(string portName, Dictionary<string, string> portIpMap)
    {
        if (string.IsNullOrWhiteSpace(portName)) return string.Empty;

        if (portIpMap.TryGetValue(portName, out var mapped) && !string.IsNullOrWhiteSpace(mapped))
            return mapped;

        var match = EmbeddedIpRegex().Match(portName);
        if (match.Success && InputValidator.IsLikelyIPv4(match.Groups[1].Value))
            return match.Groups[1].Value;

        return string.Empty;
    }

    internal static (string Manufacturer, string Model) ParseManufacturerAndModel(string printerName, string driverName)
    {
        var source = !string.IsNullOrWhiteSpace(driverName) ? driverName : printerName;
        foreach (var brand in KnownManufacturers)
        {
            if (source.Contains(brand, StringComparison.OrdinalIgnoreCase))
            {
                var canonical = brand.Equals("Hewlett-Packard", StringComparison.OrdinalIgnoreCase) ? "HP" : brand;
                return (canonical, string.IsNullOrWhiteSpace(driverName) ? printerName : driverName);
            }
        }

        var firstToken = source.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Desconhecido";
        return (firstToken, source);
    }

    internal static (PrinterHealthState Health, string StatusText) ComputeHealthAndStatus(
        bool isOffline,
        bool isPaused,
        ushort printerStatus,
        ushort extStatus,
        ushort errorState,
        uint printerState)
    {
        if (isOffline)
            return (PrinterHealthState.Offline, "Offline");

        if (isPaused)
            return (PrinterHealthState.Warning, "Pausada");

        if (errorState is >= 3 and <= 11)
            return (PrinterHealthState.Warning, TranslateErrorState(errorState));

        if (printerStatus == 4 || extStatus == 4 || (printerState & 0x00000400) != 0)
            return (PrinterHealthState.Printing, "Em impressão");

        if (printerStatus == 5 || extStatus == 5)
            return (PrinterHealthState.Warning, "A aquecer");

        if (printerStatus == 3 || extStatus == 2 || extStatus == 3 || printerState == 0)
            return (PrinterHealthState.Online, "Online");

        if (printerStatus == 1 || printerStatus == 2)
            return (PrinterHealthState.Unavailable, "Indisponível");

        return (PrinterHealthState.Online, "Pronta");
    }

    private static string TranslateErrorState(ushort code) => code switch
    {
        0 or 1 or 2 => "Nenhum",
        3 => "Pouco papel",
        4 => "Sem papel",
        5 => "Toner/tinta baixo",
        6 => "Sem toner/tinta",
        7 => "Tampa aberta",
        8 => "Encravamento de papel",
        9 => "Offline",
        10 => "Serviço necessário",
        11 => "Bandeja de saída cheia",
        _ => $"Alerta ({code})"
    };

    private static string TranslateExtendedStatus(ushort code) => code switch
    {
        1 => "Pausada",
        2 => "Pronta",
        3 => "Inativa",
        4 => "Em impressão",
        5 => "A aquecer",
        6 => "Parada",
        7 => "Offline",
        _ => "Normal"
    };

    private static string DescribeAttributes(uint attr)
    {
        var flags = new List<string>();
        if ((attr & WinSpoolInterop.PRINTER_ATTRIBUTE_LOCAL) != 0) flags.Add("Local");
        if ((attr & WinSpoolInterop.PRINTER_ATTRIBUTE_NETWORK) != 0) flags.Add("Rede");
        if ((attr & WinSpoolInterop.PRINTER_ATTRIBUTE_SHARED) != 0) flags.Add("Partilhada");
        if ((attr & WinSpoolInterop.PRINTER_ATTRIBUTE_DEFAULT) != 0) flags.Add("Predefinida");
        if ((attr & WinSpoolInterop.PRINTER_ATTRIBUTE_WORK_OFFLINE) != 0) flags.Add("Offline");
        if ((attr & WinSpoolInterop.PRINTER_ATTRIBUTE_ENABLE_BIDI) != 0) flags.Add("Bidirecional");
        if ((attr & WinSpoolInterop.PRINTER_ATTRIBUTE_KEEPPRINTEDJOBS) != 0) flags.Add("Manter Documentos");
        if ((attr & WinSpoolInterop.PRINTER_ATTRIBUTE_DIRECT) != 0) flags.Add("Impressão Direta");
        else flags.Add("Spooling Ativo");
        return string.Join(", ", flags);
    }
}
