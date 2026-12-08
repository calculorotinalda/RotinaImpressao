using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;

namespace RotinaImpressao.Services;

public sealed class DashboardService
{
    private readonly IPrinterManagementService _printerService;
    private readonly IPrintQueueService _queueService;
    private readonly ISpoolerService _spoolerService;
    private readonly IPrivilegeService _privilegeService;
    private readonly ISettingsService _settingsService;
    private readonly IActivityLogger _logger;

    public DashboardService(
        IPrinterManagementService printerService,
        IPrintQueueService queueService,
        ISpoolerService spoolerService,
        IPrivilegeService privilegeService,
        ISettingsService settingsService,
        IActivityLogger logger)
    {
        _printerService = printerService;
        _queueService = queueService;
        _spoolerService = spoolerService;
        _privilegeService = privilegeService;
        _settingsService = settingsService;
        _logger = logger;
    }

    public async Task<(DashboardSummary Summary, List<PrinterInfo> Printers, List<PrintJobInfo> Jobs, IReadOnlyList<ActivityLogEntry> Activity)> GetSnapshotAsync(CancellationToken ct = default)
    {
        var settings = _settingsService.Load();

        var spoolerTask = _spoolerService.GetStatusAsync(ct);
        var printersTask = _printerService.GetAllPrintersAsync(ct);
        var jobsTask = _queueService.GetPrintJobsAsync(null, settings.StuckJobThresholdMinutes, ct);

        await Task.WhenAll(spoolerTask, printersTask, jobsTask);

        var spooler = await spoolerTask;
        var printers = await printersTask;
        var jobs = await jobsTask;

        var summary = new DashboardSummary
        {
            TotalPrinters = printers.Count,
            OnlinePrinters = printers.Count(p => p.HealthState is PrinterHealthState.Online or PrinterHealthState.Printing),
            OfflinePrinters = printers.Count(p => p.HealthState == PrinterHealthState.Offline || p.IsOffline),
            ProblemPrinters = printers.Count(p => p.HealthState == PrinterHealthState.Warning || p.IsPaused || p.BlockedJobCount > 0 || p.ErrorJobCount > 0 || p.DetectedErrorState != "Nenhum"),
            PrintingPrinters = printers.Count(p => p.HealthState == PrinterHealthState.Printing),
            PendingJobs = jobs.Count,
            PrintingJobs = jobs.Count(j => j.IsPrinting),
            BlockedJobs = jobs.Count(j => j.IsBlocked),
            ErrorJobs = jobs.Count(j => j.HasError),
            Spooler = spooler,
            IsAdministrator = _privilegeService.IsAdministrator(),
            LastUpdatedUtc = DateTime.UtcNow
        };

        var activity = _logger.GetRecent(40);
        return (summary, printers, jobs, activity);
    }
}
