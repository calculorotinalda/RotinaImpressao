using System.Diagnostics;
using System.Security.Principal;
using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;

namespace RotinaImpressao.Infrastructure;

public sealed class PrivilegeService : IPrivilegeService
{
    private readonly IActivityLogger _logger;

    public PrivilegeService(IActivityLogger logger)
    {
        _logger = logger;
    }

    public bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public OperationResult RequestElevation()
    {
        if (IsAdministrator())
            return OperationResult.Ok("A aplicação já está em execução com privilégios de administrador.");

        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return OperationResult.Fail("Não foi possível determinar o caminho do executável atual.");

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            };

            _logger.Log("Admin", "Segurança", "Elevação UAC", "Solicitada elevação de privilégios UAC pelo utilizador.", isAdminOperation: true);
            Process.Start(psi);
            return OperationResult.Ok("A reiniciar com privilégios de administrador...");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            _logger.Warning("Segurança", "Elevação UAC", "Pedido de elevação UAC cancelado pelo utilizador.");
            return OperationResult.Fail("Pedido de elevação UAC cancelado pelo utilizador.", requiresAdmin: true, errorCode: "UAC_CANCELLED");
        }
        catch (Exception ex)
        {
            _logger.Error("Segurança", "Elevação UAC", "Falha ao solicitar elevação de privilégios.", ex: ex);
            return OperationResult.Fail("Não foi possível elevar privilégios.", ex.Message, requiresAdmin: true);
        }
    }
}
