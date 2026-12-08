namespace RotinaImpressao.Core.Models;

public sealed class OperationResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? Details { get; set; }
    public bool RequiresAdmin { get; set; }
    public string? ErrorCode { get; set; }
    public object? Data { get; set; }

    public static OperationResult Ok(string message, object? data = null, string? details = null) =>
        new() { Success = true, Message = message, Data = data, Details = details };

    public static OperationResult Fail(string message, string? details = null, bool requiresAdmin = false, string? errorCode = null) =>
        new() { Success = false, Message = message, Details = details, RequiresAdmin = requiresAdmin, ErrorCode = errorCode };
}

public sealed class ActivityLogEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string Level { get; set; } = "Info"; // Info, Success, Warning, Error, Admin
    public string Category { get; set; } = "Sistema";
    public string Action { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? PrinterName { get; set; }
    public string UserName { get; set; } = Environment.UserName;
    public bool IsAdminOperation { get; set; }
}

public sealed class AppSettings
{
    public string Theme { get; set; } = "dark"; // dark | light
    public bool AutoRefreshEnabled { get; set; } = true;
    public int AutoRefreshIntervalSeconds { get; set; } = 8;
    public string Language { get; set; } = "pt-PT"; // pt-PT | pt-BR | en-US
    public bool NotificationsEnabled { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public int PingTimeoutMs { get; set; } = 1500;
    public int TcpTimeoutMs { get; set; } = 2000;
    public int StuckJobThresholdMinutes { get; set; } = 10;
    public List<int> DiagnosticTcpPorts { get; set; } = new() { 9100, 515, 631 };
    public string DefaultExportDirectory { get; set; } = string.Empty;
}

public sealed class CreatePortRequest
{
    public string PortName { get; set; } = string.Empty;
    public string HostAddress { get; set; } = string.Empty;
    public int PortNumber { get; set; } = 9100;
    public string Protocol { get; set; } = "RAW"; // RAW | LPR
    public string QueueName { get; set; } = string.Empty;
    public bool SnmpEnabled { get; set; } = false;
    public string SnmpCommunity { get; set; } = "public";
    public bool ByteCountEnabled { get; set; } = false;
}

public sealed class UpdatePortRequest
{
    public string PortName { get; set; } = string.Empty;
    public string HostAddress { get; set; } = string.Empty;
    public int PortNumber { get; set; } = 9100;
    public string Protocol { get; set; } = "RAW";
    public string QueueName { get; set; } = string.Empty;
    public bool SnmpEnabled { get; set; } = false;
    public string SnmpCommunity { get; set; } = "public";
    public bool ByteCountEnabled { get; set; } = false;
}

public sealed class BackupPrinterEntry
{
    public string Name { get; set; } = string.Empty;
    public string DriverName { get; set; } = string.Empty;
    public string PortName { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public bool IsShared { get; set; }
    public string ShareName { get; set; } = string.Empty;
}

public sealed class BackupPackage
{
    public string FormatVersion { get; set; } = "1.0";
    public string Application { get; set; } = "RotinaImpressao";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string MachineName { get; set; } = Environment.MachineName;
    public string UserName { get; set; } = Environment.UserName;
    public string? DefaultPrinterName { get; set; }
    public List<PrinterPortInfo> TcpIpPorts { get; set; } = new();
    public List<BackupPrinterEntry> Printers { get; set; } = new();
}

public sealed class RestoreResult
{
    public bool Success { get; set; }
    public int PortsCreated { get; set; }
    public int PortsUpdated { get; set; }
    public int PrintersUpdated { get; set; }
    public int PrintersSkippedMissing { get; set; }
    public List<string> Messages { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}
