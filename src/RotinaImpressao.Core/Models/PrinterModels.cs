using System.Text.Json.Serialization;

namespace RotinaImpressao.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PrinterHealthState
{
    Online,
    Offline,
    Warning,
    Printing,
    Unavailable
}

public sealed class PrinterInfo
{
    public string Name { get; set; } = string.Empty;
    public string Manufacturer { get; set; } = "Desconhecido";
    public string Model { get; set; } = string.Empty;
    public string DriverName { get; set; } = string.Empty;
    public string PortName { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public string StatusText { get; set; } = "Desconhecido";
    public PrinterHealthState HealthState { get; set; } = PrinterHealthState.Unavailable;
    public bool IsDefault { get; set; }
    public bool IsOffline { get; set; }
    public bool IsPaused { get; set; }
    public bool IsNetwork { get; set; }
    public bool IsShared { get; set; }
    public string ShareName { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public int JobCount { get; set; }
    public int BlockedJobCount { get; set; }
    public int ErrorJobCount { get; set; }
    public uint RawStatusCode { get; set; }
    public uint RawAttributes { get; set; }
    public string DetectedErrorState { get; set; } = "Nenhum";
    public string ExtendedPrinterStatus { get; set; } = string.Empty;
    public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class PrinterAdvancedProperties
{
    public string PrinterName { get; set; } = string.Empty;
    public string DriverName { get; set; } = string.Empty;
    public string PortName { get; set; } = string.Empty;
    public string PrintProcessor { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public string SeparatorFile { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public string ShareName { get; set; } = string.Empty;
    public bool IsShared { get; set; }
    public bool IsPublishedInDirectory { get; set; }
    public bool SpoolEnabled { get; set; }
    public bool DirectPrinting { get; set; }
    public bool KeepPrintedDocuments { get; set; }
    public bool EnableBidi { get; set; }
    public bool WorkOffline { get; set; }
    public bool SupportsColor { get; set; }
    public bool SupportsDuplex { get; set; }
    public int HorizontalResolutionDpi { get; set; }
    public int VerticalResolutionDpi { get; set; }
    public int Priority { get; set; }
    public int DefaultPriority { get; set; }
    public List<string> SupportedPaperSizes { get; set; } = new();
    public List<string> Capabilities { get; set; } = new();
    public string AttributesSummary { get; set; } = string.Empty;
    public uint RawAttributes { get; set; }
}

public sealed class PrinterPortInfo
{
    public string Name { get; set; } = string.Empty;
    public string PortType { get; set; } = "Local";
    public string Description { get; set; } = string.Empty;
    public string HostAddress { get; set; } = string.Empty;
    public int PortNumber { get; set; }
    public string Protocol { get; set; } = "RAW"; // RAW (1) or LPR (2)
    public string QueueName { get; set; } = string.Empty;
    public bool SnmpEnabled { get; set; }
    public string SnmpCommunity { get; set; } = "public";
    public uint SnmpDevIndex { get; set; } = 1;
    public bool ByteCountEnabled { get; set; }
    public bool IsTcpIp { get; set; }
    public bool IsInUse { get; set; }
    public List<string> AssignedPrinters { get; set; } = new();
    public List<string> ConfigurationWarnings { get; set; } = new();
}

public sealed class PrinterDriverInfo
{
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public uint MajorVersion { get; set; }
    public string Environment { get; set; } = string.Empty;
    public string Manufacturer { get; set; } = "Desconhecido";
    public string DriverPath { get; set; } = string.Empty;
    public string DataFile { get; set; } = string.Empty;
    public string ConfigFile { get; set; } = string.Empty;
    public string InfPath { get; set; } = string.Empty;
    public string ProviderName { get; set; } = string.Empty;
    public bool DriverFileExists { get; set; } = true;
    public bool IsPotentiallyProblematic { get; set; }
    public List<string> Issues { get; set; } = new();
    public List<string> UsedByPrinters { get; set; } = new();
}

public sealed class PrintJobInfo
{
    public int JobId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string DocumentName { get; set; } = string.Empty;
    public string PrinterName { get; set; } = string.Empty;
    public string Owner { get; set; } = string.Empty;
    public string StatusText { get; set; } = string.Empty;
    public uint RawStatusMask { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public double AgeMinutes { get; set; }
    public int TotalPages { get; set; }
    public int PagesPrinted { get; set; }
    public long SizeBytes { get; set; }
    public int Priority { get; set; }
    public string DataType { get; set; } = string.Empty;
    public bool IsBlocked { get; set; }
    public bool HasError { get; set; }
    public bool IsPaused { get; set; }
    public bool IsPrinting { get; set; }
    public string? ProblemReason { get; set; }
}

public sealed class SpoolerStatusInfo
{
    public string ServiceName { get; set; } = "Spooler";
    public string DisplayName { get; set; } = "Print Spooler";
    public string Status { get; set; } = "Unknown";
    public bool IsRunning { get; set; }
    public string StartType { get; set; } = "Unknown";
    public DateTime CheckedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class DashboardSummary
{
    public int TotalPrinters { get; set; }
    public int OnlinePrinters { get; set; }
    public int OfflinePrinters { get; set; }
    public int ProblemPrinters { get; set; }
    public int PrintingPrinters { get; set; }
    public int PendingJobs { get; set; }
    public int PrintingJobs { get; set; }
    public int BlockedJobs { get; set; }
    public int ErrorJobs { get; set; }
    public SpoolerStatusInfo Spooler { get; set; } = new();
    public bool IsAdministrator { get; set; }
    public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;
}
