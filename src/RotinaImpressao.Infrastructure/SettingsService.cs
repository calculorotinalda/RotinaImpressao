using System.Text.Json;
using Microsoft.Win32;
using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;

namespace RotinaImpressao.Infrastructure;

public sealed class SettingsService : ISettingsService
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRegistryKey = "RotinaImpressao";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _settingsPath;
    private readonly IActivityLogger _logger;

    public SettingsService(IActivityLogger logger, string? settingsPath = null)
    {
        _logger = logger;
        _settingsPath = string.IsNullOrWhiteSpace(settingsPath) ? AppPaths.SettingsFilePath : settingsPath;
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (settings is not null)
                {
                    Normalize(settings);
                    settings.StartWithWindows = IsStartWithWindowsEnabled();
                    return settings;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warning("Definições", "Carregar", $"Não foi possível ler o ficheiro de definições; a utilizar predefinições. {ex.Message}");
        }

        var defaults = new AppSettings
        {
            DefaultExportDirectory = AppPaths.ExportsDirectory,
            StartWithWindows = IsStartWithWindowsEnabled()
        };
        return defaults;
    }

    public OperationResult Save(AppSettings settings)
    {
        try
        {
            Normalize(settings);
            var dir = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(_settingsPath, json);

            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                SetStartWithWindows(settings.StartWithWindows, exePath);
            }

            _logger.Success("Definições", "Guardar", "Configurações da aplicação atualizadas com sucesso.");
            return OperationResult.Ok("Definições guardadas com sucesso.", settings);
        }
        catch (Exception ex)
        {
            _logger.Error("Definições", "Guardar", "Falha ao guardar definições.", ex: ex);
            return OperationResult.Fail("Não foi possível guardar as definições.", ex.Message);
        }
    }

    public bool IsStartWithWindowsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            var value = key?.GetValue(AppRegistryKey) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public OperationResult SetStartWithWindows(bool enabled, string executablePath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key is null)
                return OperationResult.Fail("Não foi possível aceder à chave de arranque do Windows.");

            if (enabled)
            {
                key.SetValue(AppRegistryKey, $"\"{executablePath}\"");
                _logger.Info("Definições", "Arranque Windows", "Inicialização com o Windows ativada.");
            }
            else
            {
                if (key.GetValue(AppRegistryKey) is not null)
                    key.DeleteValue(AppRegistryKey, throwOnMissingValue: false);
                _logger.Info("Definições", "Arranque Windows", "Inicialização com o Windows desativada.");
            }

            return OperationResult.Ok(enabled ? "Inicialização com o Windows ativada." : "Inicialização com o Windows desativada.");
        }
        catch (Exception ex)
        {
            _logger.Error("Definições", "Arranque Windows", "Erro ao atualizar inicialização com o Windows.", ex: ex);
            return OperationResult.Fail("Falha ao atualizar o arranque com o Windows.", ex.Message);
        }
    }

    private static void Normalize(AppSettings s)
    {
        s.Theme = s.Theme is "light" or "dark" ? s.Theme : "dark";
        s.AutoRefreshIntervalSeconds = Math.Clamp(s.AutoRefreshIntervalSeconds, 3, 300);
        s.Language = s.Language is "pt-PT" or "pt-BR" or "en-US" ? s.Language : "pt-PT";
        s.PingTimeoutMs = Math.Clamp(s.PingTimeoutMs, 300, 10000);
        s.TcpTimeoutMs = Math.Clamp(s.TcpTimeoutMs, 500, 15000);
        s.StuckJobThresholdMinutes = Math.Clamp(s.StuckJobThresholdMinutes, 1, 240);
        if (s.DiagnosticTcpPorts is null || s.DiagnosticTcpPorts.Count == 0)
            s.DiagnosticTcpPorts = new List<int> { 9100, 515, 631 };
        if (string.IsNullOrWhiteSpace(s.DefaultExportDirectory))
            s.DefaultExportDirectory = AppPaths.ExportsDirectory;
    }
}
