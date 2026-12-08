using System.Management;
using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;
using RotinaImpressao.Core.Validation;
using RotinaImpressao.PrinterManager.Interop;

namespace RotinaImpressao.PrinterManager;

public sealed class PrintQueueService : IPrintQueueService
{
    private readonly IActivityLogger _logger;

    public PrintQueueService(IActivityLogger logger)
    {
        _logger = logger;
    }

    public Task<List<PrintJobInfo>> GetPrintJobsAsync(string? printerName = null, int stuckThresholdMinutes = 10, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var jobs = new List<PrintJobInfo>();

            try
            {
                var query = "SELECT JobId, Name, Document, Owner, JobStatus, StatusMask, TimeSubmitted, TotalPages, PagesPrinted, Size, Priority, DataType FROM Win32_PrintJob";
                using var searcher = new ManagementObjectSearcher(query);
                using var results = searcher.Get();

                foreach (ManagementObject obj in results)
                {
                    ct.ThrowIfCancellationRequested();

                    var fullName = obj["Name"]?.ToString() ?? string.Empty;
                    var parsedPrinter = ExtractPrinterNameFromJobName(fullName);

                    if (!string.IsNullOrWhiteSpace(printerName) &&
                        !string.Equals(parsedPrinter, printerName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var jobId = Convert.ToInt32(obj["JobId"] ?? 0);
                    var statusMask = Convert.ToUInt32(obj["StatusMask"] ?? 0u);
                    var rawStatus = obj["JobStatus"]?.ToString() ?? string.Empty;
                    var submitted = ParseDmtfDate(obj["TimeSubmitted"]?.ToString());
                    var ageMinutes = submitted.HasValue ? Math.Max(0, (DateTime.Now - submitted.Value).TotalMinutes) : 0;

                    var hasError = (statusMask & (WinSpoolInterop.JOB_STATUS_ERROR |
                                                  WinSpoolInterop.JOB_STATUS_PAPEROUT |
                                                  WinSpoolInterop.JOB_STATUS_USER_INTERVENTION)) != 0 ||
                                   rawStatus.Contains("Error", StringComparison.OrdinalIgnoreCase);

                    var isPaused = (statusMask & WinSpoolInterop.JOB_STATUS_PAUSED) != 0 ||
                                   rawStatus.Contains("Paused", StringComparison.OrdinalIgnoreCase);

                    var isPrinting = (statusMask & WinSpoolInterop.JOB_STATUS_PRINTING) != 0 ||
                                     rawStatus.Contains("Printing", StringComparison.OrdinalIgnoreCase);

                    var isBlockedFlag = (statusMask & (WinSpoolInterop.JOB_STATUS_BLOCKED_DEVQ |
                                                       WinSpoolInterop.JOB_STATUS_OFFLINE |
                                                       WinSpoolInterop.JOB_STATUS_DELETING)) != 0;

                    var isStuckByAge = ageMinutes >= stuckThresholdMinutes && !isPaused;
                    var isBlocked = isBlockedFlag || hasError || isStuckByAge;

                    string? problemReason = null;
                    if ((statusMask & WinSpoolInterop.JOB_STATUS_PAPEROUT) != 0)
                        problemReason = "Impressora sem papel.";
                    else if ((statusMask & WinSpoolInterop.JOB_STATUS_OFFLINE) != 0)
                        problemReason = "Impressora offline durante o envio do trabalho.";
                    else if ((statusMask & WinSpoolInterop.JOB_STATUS_BLOCKED_DEVQ) != 0)
                        problemReason = "Fila bloqueada pelo controlador ou dispositivo.";
                    else if ((statusMask & WinSpoolInterop.JOB_STATUS_USER_INTERVENTION) != 0)
                        problemReason = "Intervenção manual necessária na impressora.";
                    else if (hasError)
                        problemReason = "Erro reportado pelo spooler durante o processamento.";
                    else if ((statusMask & WinSpoolInterop.JOB_STATUS_DELETING) != 0 && ageMinutes >= 1)
                        problemReason = "Trabalho preso em estado 'A eliminar'.";
                    else if (isStuckByAge)
                        problemReason = $"Trabalho retido na fila há {Math.Round(ageMinutes)} minutos (limite: {stuckThresholdMinutes} min).";

                    jobs.Add(new PrintJobInfo
                    {
                        JobId = jobId,
                        Name = fullName,
                        DocumentName = obj["Document"]?.ToString() ?? "Documento sem título",
                        PrinterName = parsedPrinter,
                        Owner = obj["Owner"]?.ToString() ?? "Desconhecido",
                        StatusText = FormatJobStatus(statusMask, rawStatus),
                        RawStatusMask = statusMask,
                        SubmittedAt = submitted,
                        AgeMinutes = Math.Round(ageMinutes, 1),
                        TotalPages = Convert.ToInt32(obj["TotalPages"] ?? 0),
                        PagesPrinted = Convert.ToInt32(obj["PagesPrinted"] ?? 0),
                        SizeBytes = Convert.ToInt64(obj["Size"] ?? 0L),
                        Priority = Convert.ToInt32(obj["Priority"] ?? 1),
                        DataType = obj["DataType"]?.ToString() ?? string.Empty,
                        IsBlocked = isBlocked,
                        HasError = hasError,
                        IsPaused = isPaused,
                        IsPrinting = isPrinting,
                        ProblemReason = problemReason
                    });
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Error("Filas", "Listar Trabalhos", "Erro ao consultar trabalhos de impressão.", printerName, ex);
            }

            return jobs.OrderByDescending(j => j.IsBlocked).ThenBy(j => j.SubmittedAt).ToList();
        }, ct);
    }

    public Task<OperationResult> DeleteJobAsync(string printerName, int jobId, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (valid, err) = InputValidator.ValidatePrinterName(printerName);
            if (!valid) return OperationResult.Fail(err!);
            if (jobId <= 0) return OperationResult.Fail("ID de trabalho de impressão inválido.");

            try
            {
                if (WinSpoolInterop.TryExecuteJobCommand(printerName, jobId, WinSpoolInterop.JOB_CONTROL_DELETE, out int win32Err))
                {
                    _logger.Success("Filas", "Eliminar Trabalho", $"Trabalho #{jobId} eliminado da fila de '{printerName}'.", printerName);
                    return OperationResult.Ok($"Trabalho #{jobId} eliminado com sucesso.");
                }

                // Fallback via WMI Delete
                var wmiName = InputValidator.SanitizeWqlLiteral($"{printerName}, {jobId}");
                using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_PrintJob WHERE Name = '{wmiName}'");
                foreach (ManagementObject job in searcher.Get())
                {
                    job.Delete();
                    _logger.Success("Filas", "Eliminar Trabalho", $"Trabalho #{jobId} eliminado via WMI da fila de '{printerName}'.", printerName);
                    return OperationResult.Ok($"Trabalho #{jobId} eliminado com sucesso.");
                }

                if (win32Err == 5)
                {
                    return OperationResult.Fail(
                        $"Acesso negado ao eliminar o trabalho #{jobId}.",
                        "O trabalho pode pertencer a outro utilizador. Execute a aplicação como Administrador.",
                        requiresAdmin: true,
                        errorCode: "ACCESS_DENIED");
                }

                return OperationResult.Fail($"Não foi possível eliminar o trabalho #{jobId} (código Win32: {win32Err}).");
            }
            catch (Exception ex)
            {
                _logger.Error("Filas", "Eliminar Trabalho", $"Falha ao eliminar trabalho #{jobId} em '{printerName}'.", printerName, ex);
                return OperationResult.Fail($"Erro ao eliminar trabalho #{jobId}.", ex.Message);
            }
        }, ct);
    }

    public Task<OperationResult> ClearQueueAsync(string printerName, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (valid, err) = InputValidator.ValidatePrinterName(printerName);
            if (!valid) return OperationResult.Fail(err!);

            try
            {
                if (WinSpoolInterop.TryExecutePrinterCommand(printerName, WinSpoolInterop.PRINTER_CONTROL_PURGE, out int win32Err))
                {
                    _logger.Success("Filas", "Limpar Fila", $"Fila de impressão de '{printerName}' limpa completamente.", printerName, isAdminOperation: true);
                    return OperationResult.Ok($"Fila de impressão de '{printerName}' limpa com sucesso.");
                }

                // Fallback: WMI CancelAllJobs
                var escaped = InputValidator.SanitizeWqlLiteral(printerName);
                using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Printer WHERE Name = '{escaped}'");
                foreach (ManagementObject printer in searcher.Get())
                {
                    var ret = Convert.ToUInt32(printer.InvokeMethod("CancelAllJobs", null) ?? 1u);
                    if (ret == 0)
                    {
                        _logger.Success("Filas", "Limpar Fila", $"Fila de '{printerName}' limpa via WMI.", printerName, isAdminOperation: true);
                        return OperationResult.Ok($"Todos os trabalhos de '{printerName}' foram cancelados.");
                    }
                }

                if (win32Err == 5)
                {
                    return OperationResult.Fail(
                        $"Acesso negado ao limpar a fila de '{printerName}'.",
                        "Esta operação requer privilégios de administrador ou permissão 'Gerir Documentos'.",
                        requiresAdmin: true,
                        errorCode: "ACCESS_DENIED");
                }

                return OperationResult.Fail($"Não foi possível limpar a fila de '{printerName}' (código Win32: {win32Err}).");
            }
            catch (Exception ex)
            {
                _logger.Error("Filas", "Limpar Fila", $"Erro ao limpar a fila de '{printerName}'.", printerName, ex);
                return OperationResult.Fail($"Erro ao limpar a fila de '{printerName}'.", ex.Message);
            }
        }, ct);
    }

    public async Task<OperationResult> ClearBlockedJobsAsync(string? printerName = null, int stuckThresholdMinutes = 10, CancellationToken ct = default)
    {
        var jobs = await GetPrintJobsAsync(printerName, stuckThresholdMinutes, ct);
        var blocked = jobs.Where(j => j.IsBlocked || j.HasError).ToList();

        if (blocked.Count == 0)
            return OperationResult.Ok("Não foram encontrados trabalhos bloqueados ou com erros.");

        int deleted = 0;
        int failed = 0;
        bool needsAdmin = false;

        foreach (var job in blocked)
        {
            var res = await DeleteJobAsync(job.PrinterName, job.JobId, ct);
            if (res.Success) deleted++;
            else
            {
                failed++;
                if (res.RequiresAdmin) needsAdmin = true;
            }
        }

        if (failed == 0)
            return OperationResult.Ok($"{deleted} trabalho(s) bloqueado(s) eliminado(s) com sucesso.");

        return OperationResult.Fail(
            $"Eliminados {deleted} de {blocked.Count} trabalhos bloqueados ({failed} falharam).",
            needsAdmin ? "Alguns trabalhos pertencem a outros utilizadores e requerem privilégios de administrador." : null,
            requiresAdmin: needsAdmin);
    }

    internal static string ExtractPrinterNameFromJobName(string jobName)
    {
        var commaIndex = jobName.LastIndexOf(',');
        return commaIndex > 0 ? jobName[..commaIndex].Trim() : jobName.Trim();
    }

    private static DateTime? ParseDmtfDate(string? dmtf)
    {
        if (string.IsNullOrWhiteSpace(dmtf)) return null;
        try
        {
            return ManagementDateTimeConverter.ToDateTime(dmtf);
        }
        catch
        {
            return null;
        }
    }

    private static string FormatJobStatus(uint mask, string raw)
    {
        var parts = new List<string>();
        if ((mask & WinSpoolInterop.JOB_STATUS_ERROR) != 0) parts.Add("Erro");
        if ((mask & WinSpoolInterop.JOB_STATUS_BLOCKED_DEVQ) != 0) parts.Add("Bloqueado");
        if ((mask & WinSpoolInterop.JOB_STATUS_OFFLINE) != 0) parts.Add("Offline");
        if ((mask & WinSpoolInterop.JOB_STATUS_PAPEROUT) != 0) parts.Add("Sem papel");
        if ((mask & WinSpoolInterop.JOB_STATUS_USER_INTERVENTION) != 0) parts.Add("Intervenção necessária");
        if ((mask & WinSpoolInterop.JOB_STATUS_PAUSED) != 0) parts.Add("Pausado");
        if ((mask & WinSpoolInterop.JOB_STATUS_DELETING) != 0) parts.Add("A eliminar");
        if ((mask & WinSpoolInterop.JOB_STATUS_PRINTING) != 0) parts.Add("Em impressão");
        if ((mask & WinSpoolInterop.JOB_STATUS_SPOOLING) != 0) parts.Add("Em spooling");
        if ((mask & WinSpoolInterop.JOB_STATUS_PRINTED) != 0) parts.Add("Impresso");

        if (parts.Count > 0) return string.Join(" · ", parts);
        if (!string.IsNullOrWhiteSpace(raw)) return raw;
        return "Em fila";
    }
}
