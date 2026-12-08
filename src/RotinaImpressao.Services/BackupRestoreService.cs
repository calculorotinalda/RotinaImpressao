using System.Text.Json;
using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;
using RotinaImpressao.Core.Validation;

namespace RotinaImpressao.Services;

public sealed class BackupRestoreService : IBackupRestoreService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IPrinterManagementService _printerService;
    private readonly IPortAndDriverService _portService;
    private readonly IActivityLogger _logger;

    public BackupRestoreService(
        IPrinterManagementService printerService,
        IPortAndDriverService portService,
        IActivityLogger logger)
    {
        _printerService = printerService;
        _portService = portService;
        _logger = logger;
    }

    public async Task<OperationResult> CreateBackupAsync(string filePath, CancellationToken ct = default)
    {
        var (valid, err) = InputValidator.ValidateExportPath(filePath, ".json");
        if (!valid) return OperationResult.Fail(err!);

        try
        {
            var printers = await _printerService.GetAllPrintersAsync(ct);
            var ports = await _portService.GetAllPortsAsync(ct);

            var package = new BackupPackage
            {
                CreatedAtUtc = DateTime.UtcNow,
                MachineName = Environment.MachineName,
                UserName = Environment.UserName,
                DefaultPrinterName = printers.FirstOrDefault(p => p.IsDefault)?.Name,
                TcpIpPorts = ports.Where(p => p.IsTcpIp).ToList(),
                Printers = printers.Select(p => new BackupPrinterEntry
                {
                    Name = p.Name,
                    DriverName = p.DriverName,
                    PortName = p.PortName,
                    Location = p.Location,
                    Comment = p.Comment,
                    IsDefault = p.IsDefault,
                    IsShared = p.IsShared,
                    ShareName = p.ShareName
                }).ToList()
            };

            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(package, JsonOptions);
            await File.WriteAllTextAsync(filePath, json, ct);

            _logger.Success("Backup", "Criar Cópia de Segurança",
                $"Backup criado com {package.Printers.Count} impressora(s) e {package.TcpIpPorts.Count} porta(s) TCP/IP em {filePath}.");

            return OperationResult.Ok(
                $"Cópia de segurança guardada com sucesso ({package.Printers.Count} impressoras, {package.TcpIpPorts.Count} portas TCP/IP).",
                new { filePath, printerCount = package.Printers.Count, portCount = package.TcpIpPorts.Count });
        }
        catch (Exception ex)
        {
            _logger.Error("Backup", "Criar Cópia de Segurança", "Falha ao criar cópia de segurança.", ex: ex);
            return OperationResult.Fail("Não foi possível criar a cópia de segurança.", ex.Message);
        }
    }

    public async Task<BackupPackage?> InspectBackupAsync(string filePath, CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(filePath)) return null;
            var json = await File.ReadAllTextAsync(filePath, ct);
            return JsonSerializer.Deserialize<BackupPackage>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public async Task<RestoreResult> RestoreBackupAsync(string filePath, CancellationToken ct = default)
    {
        var result = new RestoreResult();
        var package = await InspectBackupAsync(filePath, ct);
        if (package is null)
        {
            result.Success = false;
            result.Warnings.Add("Ficheiro de cópia de segurança inválido ou corrompido.");
            return result;
        }

        // 1. Restore TCP/IP ports
        var currentPorts = await _portService.GetAllPortsAsync(ct);
        var existingPortNames = new HashSet<string>(currentPorts.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);

        foreach (var port in package.TcpIpPorts)
        {
            ct.ThrowIfCancellationRequested();
            if (existingPortNames.Contains(port.Name))
            {
                var upd = await _portService.UpdateTcpIpPortAsync(new UpdatePortRequest
                {
                    PortName = port.Name,
                    HostAddress = port.HostAddress,
                    PortNumber = port.PortNumber,
                    Protocol = port.Protocol,
                    QueueName = port.QueueName,
                    SnmpEnabled = port.SnmpEnabled,
                    SnmpCommunity = port.SnmpCommunity,
                    ByteCountEnabled = port.ByteCountEnabled
                }, ct);

                if (upd.Success)
                {
                    result.PortsUpdated++;
                    result.Messages.Add($"Porta TCP/IP atualizada: {port.Name} ({port.HostAddress}:{port.PortNumber})");
                }
                else
                {
                    result.Warnings.Add($"Não foi possível atualizar porta '{port.Name}': {upd.Message}");
                }
            }
            else
            {
                var create = await _portService.CreateTcpIpPortAsync(new CreatePortRequest
                {
                    PortName = port.Name,
                    HostAddress = port.HostAddress,
                    PortNumber = port.PortNumber,
                    Protocol = port.Protocol,
                    QueueName = port.QueueName,
                    SnmpEnabled = port.SnmpEnabled,
                    SnmpCommunity = port.SnmpCommunity,
                    ByteCountEnabled = port.ByteCountEnabled
                }, ct);

                if (create.Success)
                {
                    result.PortsCreated++;
                    result.Messages.Add($"Porta TCP/IP recriada: {port.Name} ({port.HostAddress}:{port.PortNumber})");
                }
                else
                {
                    result.Warnings.Add($"Não foi possível recriar porta '{port.Name}': {create.Message}");
                }
            }
        }

        // 2. Restore printer port mappings, metadata, and default printer on matching installed printers
        var installedPrinters = await _printerService.GetAllPrintersAsync(ct);
        var installedByName = installedPrinters.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var saved in package.Printers)
        {
            ct.ThrowIfCancellationRequested();
            if (!installedByName.TryGetValue(saved.Name, out var current))
            {
                result.PrintersSkippedMissing++;
                result.Warnings.Add($"Impressora '{saved.Name}' (controlador '{saved.DriverName}') não está instalada neste PC — instale o controlador primeiro para aplicar a porta '{saved.PortName}'.");
                continue;
            }

            bool modified = false;
            if (!string.Equals(current.PortName, saved.PortName, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(saved.PortName))
            {
                var chPort = await _printerService.ChangePrinterPortAsync(saved.Name, saved.PortName, ct);
                if (chPort.Success)
                {
                    modified = true;
                    result.Messages.Add($"Porta de '{saved.Name}' restaurada para '{saved.PortName}'.");
                }
                else
                {
                    result.Warnings.Add($"Falha ao restaurar porta de '{saved.Name}': {chPort.Message}");
                }
            }

            if (!string.Equals(current.Location, saved.Location, StringComparison.Ordinal) ||
                !string.Equals(current.Comment, saved.Comment, StringComparison.Ordinal))
            {
                var meta = await _printerService.UpdatePrinterMetadataAsync(saved.Name, saved.Location, saved.Comment, ct);
                if (meta.Success) modified = true;
            }

            if (modified) result.PrintersUpdated++;
        }

        if (!string.IsNullOrWhiteSpace(package.DefaultPrinterName) &&
            installedByName.ContainsKey(package.DefaultPrinterName))
        {
            var defRes = await _printerService.SetDefaultPrinterAsync(package.DefaultPrinterName, ct);
            if (defRes.Success)
                result.Messages.Add($"Impressora predefinida restaurada: {package.DefaultPrinterName}.");
        }

        result.Success = result.Warnings.Count == 0 || result.PortsCreated > 0 || result.PortsUpdated > 0 || result.PrintersUpdated > 0;
        _logger.Success("Backup", "Restaurar Configurações",
            $"Restauro concluído: {result.PortsCreated} porta(s) criada(s), {result.PortsUpdated} atualizada(s), {result.PrintersUpdated} impressora(s) atualizada(s).",
            isAdminOperation: true);

        return result;
    }
}
