using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;
using RotinaImpressao.Core.Validation;

namespace RotinaImpressao.Diagnostics;

public sealed partial class NetworkDiagnosticsService : INetworkDiagnosticsService
{
    private static readonly int[] PrinterDiscoveryPorts = [9100, 515, 631];
    private readonly IActivityLogger _logger;
    private readonly IPrinterManagementService _printerService;

    [GeneratedRegex(@"<title[^>]*>\s*([^<]{2,100}?)\s*</title>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex HtmlTitleRegex();

    public NetworkDiagnosticsService(IActivityLogger logger, IPrinterManagementService printerService)
    {
        _logger = logger;
        _printerService = printerService;
    }

    public async Task<PingTestResult> PingHostAsync(string target, int count = 3, int timeoutMs = 1500, CancellationToken ct = default)
    {
        var result = new PingTestResult { Target = target, Sent = Math.Clamp(count, 1, 10) };
        var (valid, err) = InputValidator.ValidateHostOrIp(target);
        if (!valid)
        {
            result.StatusMessage = err!;
            return result;
        }

        var latencies = new List<long>();
        using var ping = new Ping();
        IPStatus lastStatus = IPStatus.Unknown;

        for (int i = 0; i < result.Sent; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var reply = await ping.SendPingAsync(target.Trim(), Math.Clamp(timeoutMs, 200, 10000));
                lastStatus = reply.Status;
                if (reply.Address is not null && !reply.Address.Equals(IPAddress.Any))
                    result.ResolvedIp = reply.Address.ToString();

                if (reply.Status == IPStatus.Success)
                {
                    result.Received++;
                    latencies.Add(reply.RoundtripTime);
                    result.Ttl = reply.Options?.Ttl;
                }
            }
            catch (PingException pex)
            {
                result.StatusMessage = pex.InnerException?.Message ?? pex.Message;
                break;
            }
            catch (Exception ex)
            {
                result.StatusMessage = ex.Message;
                break;
            }
        }

        result.PacketLossPercent = result.Sent > 0
            ? Math.Round(((result.Sent - result.Received) / (double)result.Sent) * 100.0, 1)
            : 100.0;

        if (latencies.Count > 0)
        {
            result.Success = true;
            result.MinLatencyMs = latencies.Min();
            result.AvgLatencyMs = (long)Math.Round(latencies.Average());
            result.MaxLatencyMs = latencies.Max();
            result.StatusMessage = $"Resposta recebida ({result.Received}/{result.Sent}, média {result.AvgLatencyMs} ms)";
        }
        else if (string.IsNullOrEmpty(result.StatusMessage))
        {
            result.StatusMessage = $"Sem resposta ICMP ({lastStatus}). O equipamento pode estar desligado ou bloquear Ping.";
        }

        return result;
    }

    public async Task<TcpPortTestResult> TestTcpPortAsync(string host, int port, int timeoutMs = 2000, CancellationToken ct = default)
    {
        var result = new TcpPortTestResult
        {
            Host = host,
            Port = port,
            ServiceLabel = GetPortServiceLabel(port)
        };

        var (vHost, eHost) = InputValidator.ValidateHostOrIp(host);
        if (!vHost)
        {
            result.StatusMessage = eHost!;
            return result;
        }

        var (vPort, ePort) = InputValidator.ValidateTcpPort(port);
        if (!vPort)
        {
            result.StatusMessage = ePort!;
            return result;
        }

        var sw = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Math.Clamp(timeoutMs, 250, 15000));
            await client.ConnectAsync(host.Trim(), port, cts.Token);
            sw.Stop();

            result.IsOpen = client.Connected;
            result.LatencyMs = sw.ElapsedMilliseconds;
            result.StatusMessage = $"Porta {port} aberta e acessível ({result.LatencyMs} ms).";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            sw.Stop();
            result.LatencyMs = sw.ElapsedMilliseconds;
            result.StatusMessage = $"Tempo limite excedido ({timeoutMs} ms) ao ligar à porta {port}.";
        }
        catch (SocketException sex)
        {
            sw.Stop();
            result.LatencyMs = sw.ElapsedMilliseconds;
            result.StatusMessage = sex.SocketErrorCode switch
            {
                SocketError.ConnectionRefused => $"Ligação recusada na porta {port} (serviço não ativo).",
                SocketError.HostNotFound => $"Anfitrião '{host}' não resolvido via DNS.",
                SocketError.HostUnreachable or SocketError.NetworkUnreachable => "Anfitrião ou rede inacessível.",
                _ => $"Falha TCP ({sex.SocketErrorCode})."
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            result.StatusMessage = ex.Message;
        }

        return result;
    }

    public async Task<ConnectivityTestResult> TestPrinterConnectivityAsync(
        PrinterInfo printer,
        IEnumerable<int>? extraPorts = null,
        int timeoutMs = 2000,
        CancellationToken ct = default)
    {
        var result = new ConnectivityTestResult
        {
            PrinterName = printer.Name,
            PortName = printer.PortName,
            Target = printer.IpAddress,
            TestedAtUtc = DateTime.UtcNow
        };

        if (string.IsNullOrWhiteSpace(printer.IpAddress))
        {
            if (printer.PortName.StartsWith("USB", StringComparison.OrdinalIgnoreCase))
            {
                result.PortType = "USB";
                result.OverallReachable = !printer.IsOffline;
                result.Summary = printer.IsOffline
                    ? "Impressora USB reportada como Offline pelo Windows. Verifique o cabo USB e a alimentação."
                    : "Impressora local ligada por USB e detetada como ativa no Windows.";
            }
            else if (printer.PortName.StartsWith("WSD", StringComparison.OrdinalIgnoreCase))
            {
                result.PortType = "WSD";
                result.OverallReachable = !printer.IsOffline;
                result.Summary = printer.IsOffline
                    ? "Porta WSD sem endereço IP estático e marcada como Offline. Recomenda-se migrar para uma Porta Standard TCP/IP com IP fixo."
                    : "Porta WSD ativa (sem IP estático exposto). Para maior estabilidade em ambiente empresarial, recomenda-se Standard TCP/IP.";
            }
            else
            {
                result.PortType = "Local / Virtual";
                result.OverallReachable = !printer.IsOffline;
                result.Summary = $"Porta '{printer.PortName}' é local ou virtual (não utiliza rede TCP/IP).";
            }
            return result;
        }

        result.PortType = "TCP/IP";
        var portsToTest = new SortedSet<int> { 9100, 515, 631 };
        if (extraPorts is not null)
        {
            foreach (var p in extraPorts)
            {
                if (p is >= 1 and <= 65535) portsToTest.Add(p);
            }
        }

        var pingTask = PingHostAsync(printer.IpAddress, 3, timeoutMs, ct);
        var tcpTasks = portsToTest.Select(p => TestTcpPortAsync(printer.IpAddress, p, timeoutMs, ct)).ToList();

        result.Ping = await pingTask;
        result.TcpPorts = (await Task.WhenAll(tcpTasks)).ToList();

        var openPorts = result.TcpPorts.Where(t => t.IsOpen).ToList();
        result.OverallReachable = openPorts.Count > 0 || (result.Ping?.Success ?? false);

        if (openPorts.Count > 0 && result.Ping?.Success == true)
        {
            result.Summary = $"Conectividade OK: Ping ({result.Ping.AvgLatencyMs} ms) e porta(s) {string.Join(", ", openPorts.Select(p => p.Port))} abertas.";
        }
        else if (openPorts.Count > 0)
        {
            result.Summary = $"Porta(s) de impressão {string.Join(", ", openPorts.Select(p => p.Port))} acessíveis (ICMP Ping bloqueado pelo dispositivo/firewall).";
        }
        else if (result.Ping?.Success == true)
        {
            result.Summary = $"O IP {printer.IpAddress} responde a Ping ({result.Ping.AvgLatencyMs} ms), mas nenhuma porta de impressão ({string.Join(", ", portsToTest)}) respondeu.";
        }
        else
        {
            result.Summary = $"Sem comunicação com {printer.IpAddress}: falha no Ping ICMP e em todas as portas TCP testadas.";
        }

        _logger.Info("Diagnóstico", "Teste Conectividade", $"{printer.Name}: {result.Summary}", printer.Name);
        return result;
    }

    public async Task<NetworkPrinterDiscovery?> DetectPrinterByIpAsync(string ipAddress, int timeoutMs = 1500, CancellationToken ct = default)
    {
        var (valid, _) = InputValidator.ValidateHostOrIp(ipAddress);
        if (!valid) return null;

        var ip = ipAddress.Trim();
        var portTasks = PrinterDiscoveryPorts.Select(p => TestTcpPortAsync(ip, p, timeoutMs, ct)).ToArray();
        var portResults = await Task.WhenAll(portTasks);
        var openPorts = portResults.Where(r => r.IsOpen).ToList();

        if (openPorts.Count == 0)
            return null;

        var discovery = new NetworkPrinterDiscovery
        {
            IpAddress = ip,
            OpenPorts = openPorts.Select(p => p.Port).ToList(),
            Protocols = openPorts.Select(p => p.ServiceLabel).ToList(),
            LatencyMs = openPorts.Min(p => p.LatencyMs)
        };

        // Reverse DNS
        try
        {
            using var dnsCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            dnsCts.CancelAfter(700);
            var hostEntry = await Dns.GetHostEntryAsync(ip, dnsCts.Token);
            discovery.Hostname = hostEntry.HostName;
        }
        catch
        {
            discovery.Hostname = ip;
        }

        // Quick HTTP title probe (port 80) for printer model identification
        var (modelHint, brandHint) = await ProbeHttpPrinterBannerAsync(ip, Math.Min(timeoutMs, 1000), ct);
        if (!string.IsNullOrWhiteSpace(modelHint))
            discovery.DetectedModel = modelHint;
        if (!string.IsNullOrWhiteSpace(brandHint))
            discovery.ManufacturerHint = brandHint;

        // Check if already installed
        var installed = await _printerService.GetAllPrintersAsync(ct);
        var match = installed.FirstOrDefault(p =>
            string.Equals(p.IpAddress, ip, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            discovery.AlreadyInstalled = true;
            discovery.InstalledPrinterName = match.Name;
            if (discovery.ManufacturerHint == "Desconhecido")
                discovery.ManufacturerHint = match.Manufacturer;
        }

        return discovery;
    }

    public async Task<List<NetworkPrinterDiscovery>> ScanLocalNetworkAsync(
        string? subnetOverride = null,
        int timeoutMs = 500,
        IProgress<(int completed, int total, string message)>? progress = null,
        CancellationToken ct = default)
    {
        var (validSub, errSub) = InputValidator.ValidateSubnetPrefix(subnetOverride);
        if (!validSub)
            throw new ArgumentException(errSub);

        var targets = BuildScanTargets(subnetOverride);
        if (targets.Count == 0)
            return new List<NetworkPrinterDiscovery>();

        _logger.Info("Rede", "Scanner de Rede", $"Iniciado scan automático em {targets.Count} endereços IP.");

        var installedPrinters = await _printerService.GetAllPrintersAsync(ct);
        var installedByIp = installedPrinters
            .Where(p => !string.IsNullOrWhiteSpace(p.IpAddress))
            .GroupBy(p => p.IpAddress, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var found = new ConcurrentBag<NetworkPrinterDiscovery>();
        int completed = 0;
        int total = targets.Count;
        using var sem = new SemaphoreSlim(48);

        var scanTasks = targets.Select(async ip =>
        {
            await sem.WaitAsync(ct);
            try
            {
                var openPorts = new List<int>();
                long minLatency = long.MaxValue;

                foreach (var port in PrinterDiscoveryPorts)
                {
                    ct.ThrowIfCancellationRequested();
                    var res = await TestTcpPortAsync(ip, port, Math.Clamp(timeoutMs, 200, 2500), ct);
                    if (res.IsOpen)
                    {
                        openPorts.Add(port);
                        if (res.LatencyMs < minLatency) minLatency = res.LatencyMs;
                    }
                }

                if (openPorts.Count > 0)
                {
                    var item = new NetworkPrinterDiscovery
                    {
                        IpAddress = ip,
                        Hostname = ip,
                        OpenPorts = openPorts,
                        Protocols = openPorts.Select(GetPortServiceLabel).ToList(),
                        LatencyMs = minLatency == long.MaxValue ? 0 : minLatency
                    };

                    try
                    {
                        using var dnsCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        dnsCts.CancelAfter(500);
                        var entry = await Dns.GetHostEntryAsync(ip, dnsCts.Token);
                        item.Hostname = entry.HostName;
                    }
                    catch { }

                    var (model, brand) = await ProbeHttpPrinterBannerAsync(ip, 700, ct);
                    if (!string.IsNullOrWhiteSpace(model)) item.DetectedModel = model;
                    if (!string.IsNullOrWhiteSpace(brand)) item.ManufacturerHint = brand;

                    if (installedByIp.TryGetValue(ip, out var existing))
                    {
                        item.AlreadyInstalled = true;
                        item.InstalledPrinterName = existing.Name;
                        if (item.ManufacturerHint == "Desconhecido")
                            item.ManufacturerHint = existing.Manufacturer;
                    }

                    found.Add(item);
                }
            }
            finally
            {
                sem.Release();
                var done = Interlocked.Increment(ref completed);
                if (done % 16 == 0 || done == total)
                {
                    progress?.Report((done, total, $"Verificados {done}/{total} endereços ({found.Count} encontrada(s))..."));
                }
            }
        });

        await Task.WhenAll(scanTasks);

        var sorted = found
            .OrderBy(d => IPAddress.TryParse(d.IpAddress, out var addr) ? BitConverter.ToUInt32(addr.GetAddressBytes().Reverse().ToArray()) : 0u)
            .ToList();

        _logger.Success("Rede", "Scanner de Rede", $"Scan concluído: {sorted.Count} impressora(s) de rede detetada(s).");
        return sorted;
    }

    internal static List<string> BuildScanTargets(string? subnetOverride)
    {
        var targets = new List<string>();
        var prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(subnetOverride))
        {
            var trimmed = subnetOverride.Trim();
            if (IPAddress.TryParse(trimmed, out _))
            {
                targets.Add(trimmed);
                return targets;
            }

            var cidr = Regex.Match(trimmed, @"^(\d{1,3}\.\d{1,3}\.\d{1,3})\.\d{1,3}/\d{1,2}$");
            if (cidr.Success)
            {
                prefixes.Add(cidr.Groups[1].Value);
            }
            else if (Regex.IsMatch(trimmed, @"^\d{1,3}\.\d{1,3}\.\d{1,3}$"))
            {
                prefixes.Add(trimmed);
            }
        }
        else
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var desc = nic.Description;
                if (desc.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("VMware", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("WSL", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase))
                    continue;

                var ipProps = nic.GetIPProperties();
                foreach (var uni in ipProps.UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var bytes = uni.Address.GetAddressBytes();
                    if (bytes[0] == 169 && bytes[1] == 254) continue; // APIPA
                    prefixes.Add($"{bytes[0]}.{bytes[1]}.{bytes[2]}");
                }
            }
        }

        foreach (var prefix in prefixes.Take(2)) // Cap to 2 /24 subnets to keep scans fast & responsive
        {
            for (int host = 1; host <= 254; host++)
            {
                targets.Add($"{prefix}.{host}");
            }
        }

        return targets;
    }

    private static async Task<(string? Model, string? Brand)> ProbeHttpPrinterBannerAsync(string ip, int timeoutMs, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            await client.ConnectAsync(ip, 80, cts.Token);

            using var stream = client.GetStream();
            var req = Encoding.ASCII.GetBytes($"GET / HTTP/1.0\r\nHost: {ip}\r\nUser-Agent: RotinaImpressao/1.0\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(req, cts.Token);

            var buffer = new byte[4096];
            var read = await stream.ReadAsync(buffer, cts.Token);
            if (read <= 0) return (null, null);

            var text = Encoding.UTF8.GetString(buffer, 0, read);
            string? title = null;
            var match = HtmlTitleRegex().Match(text);
            if (match.Success)
                title = WebUtility.HtmlDecode(match.Groups[1].Value).Trim();

            string[] brands = ["HP", "Hewlett-Packard", "Canon", "Epson", "Brother", "Xerox", "Ricoh", "Kyocera", "Lexmark", "Konica", "Samsung", "Sharp", "OKI", "Zebra", "Pantum"];
            string? detectedBrand = brands.FirstOrDefault(b => text.Contains(b, StringComparison.OrdinalIgnoreCase));
            if (detectedBrand == "Hewlett-Packard") detectedBrand = "HP";

            return (title, detectedBrand);
        }
        catch
        {
            return (null, null);
        }
    }

    public static string GetPortServiceLabel(int port) => port switch
    {
        9100 => "RAW / JetDirect",
        9101 => "RAW Secundária (9101)",
        515 => "LPR / LPD",
        631 => "IPP / AirPrint",
        80 => "HTTP (Gestão Web)",
        443 => "HTTPS (Gestão Web)",
        445 => "SMB / Partilha",
        161 => "SNMP",
        _ => $"TCP {port}"
    };
}
