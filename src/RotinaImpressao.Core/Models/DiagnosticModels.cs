using System.Text.Json.Serialization;

namespace RotinaImpressao.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DiagnosticSeverity
{
    Info,
    Low,
    Medium,
    High,
    Critical
}

public sealed class DiagnosticFinding
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ProbableCause { get; set; } = string.Empty;
    public DiagnosticSeverity Severity { get; set; } = DiagnosticSeverity.Info;
    public string RecommendedSolution { get; set; } = string.Empty;
    public bool CanAutoFix { get; set; }
    public string? AutoFixAction { get; set; }
    public bool RequiresAdmin { get; set; }
    public bool IsDestructive { get; set; }
    public string? TargetPrinter { get; set; }
    public string? TargetPort { get; set; }
}

public sealed class DiagnosticCheckItem
{
    public string Name { get; set; } = string.Empty;
    public bool Passed { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
}

public sealed class DiagnosticReport
{
    public string ReportId { get; set; } = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
    public string Scope { get; set; } = "Sistema Completo";
    public string? PrinterName { get; set; }
    public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    public int HealthScore { get; set; } = 100;
    public string OverallStatus { get; set; } = "Saudável";
    public SpoolerStatusInfo SpoolerStatus { get; set; } = new();
    public PrinterInfo? PrinterSnapshot { get; set; }
    public ConnectivityTestResult? Connectivity { get; set; }
    public List<DiagnosticCheckItem> Checks { get; set; } = new();
    public List<DiagnosticFinding> Findings { get; set; } = new();
    public string Summary { get; set; } = string.Empty;
}

public sealed class PingTestResult
{
    public string Target { get; set; } = string.Empty;
    public string? ResolvedIp { get; set; }
    public bool Success { get; set; }
    public int Sent { get; set; }
    public int Received { get; set; }
    public double PacketLossPercent { get; set; }
    public long MinLatencyMs { get; set; }
    public long AvgLatencyMs { get; set; }
    public long MaxLatencyMs { get; set; }
    public int? Ttl { get; set; }
    public string StatusMessage { get; set; } = string.Empty;
}

public sealed class TcpPortTestResult
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; }
    public string ServiceLabel { get; set; } = string.Empty;
    public bool IsOpen { get; set; }
    public long LatencyMs { get; set; }
    public string StatusMessage { get; set; } = string.Empty;
}

public sealed class ConnectivityTestResult
{
    public string Target { get; set; } = string.Empty;
    public string? PrinterName { get; set; }
    public string? PortName { get; set; }
    public string PortType { get; set; } = string.Empty;
    public DateTime TestedAtUtc { get; set; } = DateTime.UtcNow;
    public PingTestResult? Ping { get; set; }
    public List<TcpPortTestResult> TcpPorts { get; set; } = new();
    public bool OverallReachable { get; set; }
    public string Summary { get; set; } = string.Empty;
}

public sealed class NetworkPrinterDiscovery
{
    public string IpAddress { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public List<int> OpenPorts { get; set; } = new();
    public List<string> Protocols { get; set; } = new();
    public string DetectedModel { get; set; } = "Dispositivo de Impressão de Rede";
    public string ManufacturerHint { get; set; } = "Desconhecido";
    public long LatencyMs { get; set; }
    public bool AlreadyInstalled { get; set; }
    public string? InstalledPrinterName { get; set; }
}

public sealed class PortConfigIssue
{
    public string PortName { get; set; } = string.Empty;
    public string HostAddress { get; set; } = string.Empty;
    public int PortNumber { get; set; }
    public string IssueTitle { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public DiagnosticSeverity Severity { get; set; }
    public string Recommendation { get; set; } = string.Empty;
}
