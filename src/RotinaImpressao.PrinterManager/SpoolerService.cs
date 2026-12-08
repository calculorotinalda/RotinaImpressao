using System.ServiceProcess;
using Microsoft.Win32;
using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;

namespace RotinaImpressao.PrinterManager;

public sealed class SpoolerService : ISpoolerService
{
    private const string ServiceName = "Spooler";
    private readonly IActivityLogger _logger;
    private readonly IPrivilegeService _privilegeService;

    public SpoolerService(IActivityLogger logger, IPrivilegeService privilegeService)
    {
        _logger = logger;
        _privilegeService = privilegeService;
    }

    public Task<SpoolerStatusInfo> GetStatusAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var info = new SpoolerStatusInfo
            {
                ServiceName = ServiceName,
                CheckedAtUtc = DateTime.UtcNow
            };

            try
            {
                using var sc = new ServiceController(ServiceName);
                info.DisplayName = sc.DisplayName;
                info.Status = TranslateStatus(sc.Status);
                info.IsRunning = sc.Status == ServiceControllerStatus.Running;
                info.StartType = ReadStartType();
            }
            catch (Exception ex)
            {
                info.Status = "Indisponível";
                info.IsRunning = false;
                _logger.Error("Spooler", "Consultar Estado", "Erro ao consultar o serviço Print Spooler.", ex: ex);
            }

            return info;
        }, ct);
    }

    public Task<OperationResult> StartSpoolerAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            if (!_privilegeService.IsAdministrator())
            {
                return OperationResult.Fail(
                    "Iniciar o serviço Print Spooler requer privilégios de administrador.",
                    "Utilize o botão 'Executar como Administrador' na barra superior para elevar privilégios.",
                    requiresAdmin: true,
                    errorCode: "ADMIN_REQUIRED");
            }

            try
            {
                using var sc = new ServiceController(ServiceName);
                if (sc.Status == ServiceControllerStatus.Running)
                {
                    return OperationResult.Ok("O serviço Print Spooler já se encontra em execução.");
                }

                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));

                _logger.Success("Spooler", "Iniciar", "Serviço Windows Print Spooler iniciado com sucesso.", isAdminOperation: true);
                return OperationResult.Ok("Serviço Windows Print Spooler iniciado com sucesso.");
            }
            catch (Exception ex)
            {
                _logger.Error("Spooler", "Iniciar", "Falha ao iniciar o serviço Print Spooler.", ex: ex);
                return OperationResult.Fail("Não foi possível iniciar o serviço Print Spooler.", ex.Message);
            }
        }, ct);
    }

    public Task<OperationResult> RestartSpoolerAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            if (!_privilegeService.IsAdministrator())
            {
                return OperationResult.Fail(
                    "Reiniciar o serviço Windows Print Spooler requer privilégios de administrador.",
                    "Clique em 'Modo Administrador' para reiniciar a aplicação com elevação UAC.",
                    requiresAdmin: true,
                    errorCode: "ADMIN_REQUIRED");
            }

            try
            {
                using var sc = new ServiceController(ServiceName);
                if (sc.Status != ServiceControllerStatus.Stopped && sc.Status != ServiceControllerStatus.StopPending)
                {
                    sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                }
                else if (sc.Status == ServiceControllerStatus.StopPending)
                {
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                }

                Thread.Sleep(500);

                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(25));

                _logger.Success("Spooler", "Reiniciar", "Serviço Windows Print Spooler reiniciado com sucesso.", isAdminOperation: true);
                return OperationResult.Ok("Serviço Windows Print Spooler reiniciado com sucesso.");
            }
            catch (System.ServiceProcess.TimeoutException)
            {
                _logger.Error("Spooler", "Reiniciar", "Tempo limite excedido ao aguardar resposta do Print Spooler.");
                return OperationResult.Fail("Tempo limite excedido ao reiniciar o serviço Print Spooler. Verifique se existem trabalhos bloqueados.");
            }
            catch (Exception ex)
            {
                _logger.Error("Spooler", "Reiniciar", "Erro ao reiniciar o serviço Print Spooler.", ex: ex);
                return OperationResult.Fail("Falha ao reiniciar o serviço Print Spooler.", ex.Message);
            }
        }, ct);
    }

    private static string TranslateStatus(ServiceControllerStatus status) => status switch
    {
        ServiceControllerStatus.Running => "Em execução",
        ServiceControllerStatus.Stopped => "Parado",
        ServiceControllerStatus.Paused => "Pausado",
        ServiceControllerStatus.StartPending => "A iniciar...",
        ServiceControllerStatus.StopPending => "A parar...",
        ServiceControllerStatus.ContinuePending => "A retomar...",
        ServiceControllerStatus.PausePending => "A pausar...",
        _ => status.ToString()
    };

    private static string ReadStartType()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Spooler");
            if (key?.GetValue("Start") is int startVal)
            {
                return startVal switch
                {
                    2 => "Automático",
                    3 => "Manual",
                    4 => "Desativado",
                    _ => $"Código {startVal}"
                };
            }
        }
        catch { }
        return "Desconhecido";
    }
}
