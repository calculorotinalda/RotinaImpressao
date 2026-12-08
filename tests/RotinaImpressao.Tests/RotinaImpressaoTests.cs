using System.Net;
using System.Net.Sockets;
using System.Text;
using RotinaImpressao.Core.Models;
using RotinaImpressao.Core.Validation;
using RotinaImpressao.Diagnostics;
using RotinaImpressao.Infrastructure;
using RotinaImpressao.PrinterManager;
using RotinaImpressao.Services;
using Xunit;

namespace RotinaImpressao.Tests;

public sealed class InputValidatorTests
{
    [Theory]
    [InlineData("HP LaserJet Pro M404dn", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Printer\nInjected", false)]
    public void ValidatePrinterName_WorksCorrectly(string input, bool expected)
    {
        var (valid, _) = InputValidator.ValidatePrinterName(input);
        Assert.Equal(expected, valid);
    }

    [Theory]
    [InlineData("192.168.1.50", true)]
    [InlineData("printer01.corp.local", true)]
    [InlineData("192.168.1.50; rm -rf /", false)]
    [InlineData("", false)]
    public void ValidateHostOrIp_RejectsInvalidAndInjection(string host, bool expected)
    {
        var (valid, _) = InputValidator.ValidateHostOrIp(host);
        Assert.Equal(expected, valid);
    }

    [Theory]
    [InlineData(9100, true)]
    [InlineData(515, true)]
    [InlineData(631, true)]
    [InlineData(0, false)]
    [InlineData(70000, false)]
    public void ValidateTcpPort_EnforcesValidRange(int port, bool expected)
    {
        var (valid, _) = InputValidator.ValidateTcpPort(port);
        Assert.Equal(expected, valid);
    }

    [Theory]
    [InlineData("IP_192.168.1.50", true)]
    [InlineData("USB001", true)]
    [InlineData("BAD;PORT", false)]
    public void ValidatePortName_EnforcesSafeCharacters(string portName, bool expected)
    {
        var (valid, _) = InputValidator.ValidatePortName(portName);
        Assert.Equal(expected, valid);
    }

    [Theory]
    [InlineData("192.168.1.0/24", true)]
    [InlineData("10.0.5", true)]
    [InlineData("192.168.1.44", true)]
    [InlineData("192.168.1.0/8", false)]
    [InlineData("not-a-subnet", false)]
    public void ValidateSubnetPrefix_ValidatesFormats(string subnet, bool expected)
    {
        var (valid, _) = InputValidator.ValidateSubnetPrefix(subnet);
        Assert.Equal(expected, valid);
    }
}

public sealed class CoreServicesTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ActivityLogger _logger;
    private readonly SettingsService _settingsService;

    public CoreServicesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "RotinaImpressaoTests_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
        _logger = new ActivityLogger(Path.Combine(_tempDir, "logs"));
        _settingsService = new SettingsService(_logger, Path.Combine(_tempDir, "settings.json"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void ActivityLogger_PersistsAndFiltersByPrinter()
    {
        _logger.Success("Impressoras", "Online", "Colocada online", "HP OfficeJet");
        _logger.Warning("Filas", "Bloqueio", "Trabalho bloqueado", "Canon IR");

        var all = _logger.GetRecent(10);
        Assert.Equal(2, all.Count);

        var filtered = _logger.GetRecent(10, "HP OfficeJet");
        Assert.Single(filtered);
        Assert.Equal("HP OfficeJet", filtered[0].PrinterName);
        Assert.True(File.Exists(_logger.GetLogFilePath()));
    }

    [Fact]
    public void SettingsService_SavesAndLoadsNormalizedValues()
    {
        var cfg = new AppSettings
        {
            Theme = "light",
            AutoRefreshEnabled = true,
            AutoRefreshIntervalSeconds = 1, // should clamp to 3
            Language = "pt-PT",
            StuckJobThresholdMinutes = 15,
            PingTimeoutMs = 1200,
            TcpTimeoutMs = 1800
        };

        var save = _settingsService.Save(cfg);
        Assert.True(save.Success);

        var loaded = _settingsService.Load();
        Assert.Equal("light", loaded.Theme);
        Assert.Equal(3, loaded.AutoRefreshIntervalSeconds);
        Assert.Equal(15, loaded.StuckJobThresholdMinutes);
    }

    [Fact]
    public async Task ReportingService_GeneratesValidCsvHtmlAndPdf()
    {
        var reporting = new ReportingService(_logger);
        var printers = new List<PrinterInfo>
        {
            new()
            {
                Name = "HP LaserJet Pro M404dn",
                Manufacturer = "HP",
                Model = "LaserJet Pro M404dn",
                IpAddress = "192.168.1.50",
                PortName = "IP_192.168.1.50",
                DriverName = "HP Universal Printing PCL 6",
                StatusText = "Online",
                HealthState = PrinterHealthState.Online,
                IsDefault = true,
                JobCount = 2
            }
        };
        var summary = new DashboardSummary
        {
            TotalPrinters = 1,
            OnlinePrinters = 1,
            Spooler = new SpoolerStatusInfo { Status = "Em execução", IsRunning = true }
        };

        var csvPath = Path.Combine(_tempDir, "inventory.csv");
        var csvRes = await reporting.ExportInventoryCsvAsync(printers, csvPath);
        Assert.True(csvRes.Success);
        Assert.Contains("HP LaserJet Pro M404dn", await File.ReadAllTextAsync(csvPath));

        var htmlPath = Path.Combine(_tempDir, "inventory.html");
        var htmlRes = await reporting.ExportInventoryHtmlAsync(printers, summary, htmlPath);
        Assert.True(htmlRes.Success);
        Assert.Contains("RotinaImpressao", await File.ReadAllTextAsync(htmlPath));

        var report = new DiagnosticReport
        {
            Scope = "Impressora: HP LaserJet Pro M404dn",
            PrinterName = "HP LaserJet Pro M404dn",
            SpoolerStatus = summary.Spooler,
            PrinterSnapshot = printers[0],
            Checks =
            [
                new DiagnosticCheckItem { Name = "Serviço Spooler", Passed = true, Status = "Em execução", Details = "Automático" }
            ],
            Findings =
            [
                new DiagnosticFinding
                {
                    Category = "Porta TCP/IP",
                    Title = "Estado SNMP ativado",
                    Description = "Pode provocar falsos estados offline.",
                    ProbableCause = "SNMP sem resposta.",
                    Severity = DiagnosticSeverity.Medium,
                    RecommendedSolution = "Desativar SNMP na porta."
                }
            ]
        };
        SmartDiagnosticsService.FinalizeReportScore(report);
        Assert.Equal(90, report.HealthScore);

        var pdfPath = Path.Combine(_tempDir, "diagnostic.pdf");
        var pdfRes = await reporting.ExportDiagnosticPdfAsync(report, pdfPath);
        Assert.True(pdfRes.Success);

        var pdfBytes = await File.ReadAllBytesAsync(pdfPath);
        Assert.True(pdfBytes.Length > 500);
        Assert.StartsWith("%PDF-1.4", Encoding.ASCII.GetString(pdfBytes, 0, 8));
        Assert.Contains("%%EOF", Encoding.ASCII.GetString(pdfBytes, pdfBytes.Length - 20, 20));
    }

    [Fact]
    public async Task NetworkDiagnostics_TestsLiveLocalTcpListenerAndPing()
    {
        var privilege = new PrivilegeService(_logger);
        var spooler = new SpoolerService(_logger, privilege);
        var queue = new PrintQueueService(_logger);
        var printerSvc = new PrinterManagementService(_logger, queue, spooler);
        var netSvc = new NetworkDiagnosticsService(_logger, printerSvc);

        // Ping loopback
        var ping = await netSvc.PingHostAsync("127.0.0.1", 1, 1000);
        Assert.True(ping.Success);
        Assert.Equal(1, ping.Received);

        // Open real ephemeral TCP listener and confirm TestTcpPortAsync detects it
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var tcpRes = await netSvc.TestTcpPortAsync("127.0.0.1", port, 1500);
        Assert.True(tcpRes.IsOpen);
        listener.Stop();
    }

    [Fact]
    public async Task PrinterAndSpoolerServices_ReadRealWindowsEnvironment()
    {
        var privilege = new PrivilegeService(_logger);
        var spooler = new SpoolerService(_logger, privilege);
        var queue = new PrintQueueService(_logger);
        var printerSvc = new PrinterManagementService(_logger, queue, spooler);
        var portSvc = new PortAndDriverService(_logger, privilege);

        var spoolerStatus = await spooler.GetStatusAsync();
        Assert.False(string.IsNullOrWhiteSpace(spoolerStatus.Status));

        var printers = await printerSvc.GetAllPrintersAsync();
        Assert.NotNull(printers);

        var ports = await portSvc.GetAllPortsAsync();
        Assert.NotNull(ports);

        var drivers = await portSvc.GetAllDriversAsync();
        Assert.NotNull(drivers);
    }

    [Fact]
    public void PrinterManager_ParsesManufacturerAndHealthCorrectly()
    {
        var (brand, model) = PrinterManagementService.ParseManufacturerAndModel("Financeiro", "Brother HL-L2350DW series");
        Assert.Equal("Brother", brand);
        Assert.Contains("HL-L2350DW", model);

        var (healthOffline, _) = PrinterManagementService.ComputeHealthAndStatus(true, false, 3, 2, 0, 0);
        Assert.Equal(PrinterHealthState.Offline, healthOffline);

        var (healthPaused, _) = PrinterManagementService.ComputeHealthAndStatus(false, true, 1, 1, 0, 1);
        Assert.Equal(PrinterHealthState.Warning, healthPaused);

        var (healthOnline, _) = PrinterManagementService.ComputeHealthAndStatus(false, false, 3, 2, 0, 0);
        Assert.Equal(PrinterHealthState.Online, healthOnline);
    }
}
