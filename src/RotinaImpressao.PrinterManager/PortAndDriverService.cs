using System.IO;
using System.Management;
using System.Net.Sockets;
using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;
using RotinaImpressao.Core.Validation;

namespace RotinaImpressao.PrinterManager;

public sealed class PortAndDriverService : IPortAndDriverService
{
    private readonly IActivityLogger _logger;
    private readonly IPrivilegeService _privilegeService;

    public PortAndDriverService(IActivityLogger logger, IPrivilegeService privilegeService)
    {
        _logger = logger;
        _privilegeService = privilegeService;
    }

    public Task<List<PrinterPortInfo>> GetAllPortsAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var portsByName = new Dictionary<string, PrinterPortInfo>(StringComparer.OrdinalIgnoreCase);

            // 1. Read printer-to-port assignments
            var printersByPort = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var pSearcher = new ManagementObjectSearcher("SELECT Name, PortName FROM Win32_Printer");
                foreach (ManagementObject p in pSearcher.Get())
                {
                    var pName = p["Name"]?.ToString() ?? string.Empty;
                    var portName = p["PortName"]?.ToString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(portName)) continue;

                    if (!printersByPort.TryGetValue(portName, out var list))
                    {
                        list = new List<string>();
                        printersByPort[portName] = list;
                    }
                    list.Add(pName);
                }
            }
            catch (Exception ex)
            {
                _logger.Warning("Portas", "Mapear Impressoras", $"Erro ao mapear impressoras por porta: {ex.Message}");
            }

            // 2. Read all Standard TCP/IP ports via WMI
            try
            {
                using var tcpSearcher = new ManagementObjectSearcher("SELECT * FROM Win32_TCPIPPrinterPort");
                foreach (ManagementObject obj in tcpSearcher.Get())
                {
                    ct.ThrowIfCancellationRequested();
                    var name = obj["Name"]?.ToString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    var protocolNum = Convert.ToUInt32(obj["Protocol"] ?? 1u);
                    var host = obj["HostAddress"]?.ToString() ?? string.Empty;
                    var portNum = Convert.ToInt32(obj["PortNumber"] ?? 9100);
                    var queue = obj["Queue"]?.ToString() ?? string.Empty;
                    var snmp = Convert.ToBoolean(obj["SNMPEnabled"] ?? false);

                    var warnings = EvaluateTcpPortWarnings(host, portNum, protocolNum == 2 ? "LPR" : "RAW", queue, snmp);

                    var info = new PrinterPortInfo
                    {
                        Name = name,
                        PortType = "Standard TCP/IP",
                        Description = obj["Description"]?.ToString() ?? "Porta TCP/IP Padrão",
                        HostAddress = host,
                        PortNumber = portNum,
                        Protocol = protocolNum == 2 ? "LPR" : "RAW",
                        QueueName = queue,
                        SnmpEnabled = snmp,
                        SnmpCommunity = obj["SNMPCommunity"]?.ToString() ?? "public",
                        SnmpDevIndex = Convert.ToUInt32(obj["SNMPDevIndex"] ?? 1u),
                        ByteCountEnabled = Convert.ToBoolean(obj["ByteCount"] ?? false),
                        IsTcpIp = true,
                        ConfigurationWarnings = warnings
                    };

                    if (printersByPort.TryGetValue(name, out var assigned))
                    {
                        info.AssignedPrinters = assigned;
                        info.IsInUse = assigned.Count > 0;
                    }

                    portsByName[name] = info;
                }
            }
            catch (Exception ex)
            {
                _logger.Warning("Portas", "Listar TCP/IP", $"Erro ao consultar Win32_TCPIPPrinterPort: {ex.Message}");
            }

            // 3. Add non-TCP/IP ports referenced by installed printers (USB, WSD, PORTPROMPT, FILE, LPT, etc.)
            foreach (var kvp in printersByPort)
            {
                if (portsByName.ContainsKey(kvp.Key)) continue;

                portsByName[kvp.Key] = new PrinterPortInfo
                {
                    Name = kvp.Key,
                    PortType = ClassifyPortType(kvp.Key),
                    Description = DescribeNonTcpPort(kvp.Key),
                    IsTcpIp = false,
                    IsInUse = kvp.Value.Count > 0,
                    AssignedPrinters = kvp.Value
                };
            }

            return portsByName.Values
                .OrderByDescending(p => p.IsTcpIp)
                .ThenByDescending(p => p.IsInUse)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, ct);
    }

    public Task<OperationResult> CreateTcpIpPortAsync(CreatePortRequest request, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            if (!_privilegeService.IsAdministrator())
            {
                return OperationResult.Fail(
                    "Criar portas TCP/IP requer privilégios de administrador.",
                    "Execute a aplicação como Administrador para criar portas no spooler.",
                    requiresAdmin: true,
                    errorCode: "ADMIN_REQUIRED");
            }

            var portName = string.IsNullOrWhiteSpace(request.PortName)
                ? $"IP_{request.HostAddress.Trim()}"
                : request.PortName.Trim();

            var (vName, eName) = InputValidator.ValidatePortName(portName);
            if (!vName) return OperationResult.Fail(eName!);

            var (vHost, eHost) = InputValidator.ValidateHostOrIp(request.HostAddress);
            if (!vHost) return OperationResult.Fail(eHost!);

            var (vPort, ePort) = InputValidator.ValidateTcpPort(request.PortNumber);
            if (!vPort) return OperationResult.Fail(ePort!);

            try
            {
                var scope = new ManagementScope(@"\\.\root\cimv2");
                scope.Connect();
                using var portClass = new ManagementClass(scope, new ManagementPath("Win32_TCPIPPrinterPort"), null);
                using var newPort = portClass.CreateInstance();

                newPort["Name"] = portName;
                newPort["HostAddress"] = request.HostAddress.Trim();
                newPort["PortNumber"] = request.PortNumber;
                newPort["Protocol"] = request.Protocol.Equals("LPR", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
                if (request.Protocol.Equals("LPR", StringComparison.OrdinalIgnoreCase))
                {
                    newPort["Queue"] = string.IsNullOrWhiteSpace(request.QueueName) ? "lp" : request.QueueName.Trim();
                    newPort["ByteCount"] = request.ByteCountEnabled;
                }
                newPort["SNMPEnabled"] = request.SnmpEnabled;
                if (request.SnmpEnabled)
                {
                    newPort["SNMPCommunity"] = string.IsNullOrWhiteSpace(request.SnmpCommunity) ? "public" : request.SnmpCommunity.Trim();
                    newPort["SNMPDevIndex"] = 1;
                }

                newPort.Put(new PutOptions { Type = PutType.CreateOnly });

                _logger.Success("Portas", "Criar Porta TCP/IP", $"Porta TCP/IP '{portName}' ({request.HostAddress}:{request.PortNumber}) criada com sucesso.", isAdminOperation: true);
                return OperationResult.Ok($"Porta TCP/IP '{portName}' criada com sucesso.");
            }
            catch (ManagementException mex) when (mex.ErrorCode == ManagementStatus.AlreadyExists)
            {
                return OperationResult.Fail($"Já existe uma porta com o nome '{portName}'.");
            }
            catch (ManagementException mex) when (mex.ErrorCode == ManagementStatus.AccessDenied)
            {
                return OperationResult.Fail("Acesso negado ao criar porta TCP/IP.", requiresAdmin: true, errorCode: "ACCESS_DENIED");
            }
            catch (Exception ex)
            {
                _logger.Error("Portas", "Criar Porta TCP/IP", $"Erro ao criar porta '{portName}'.", ex: ex);
                return OperationResult.Fail($"Falha ao criar a porta '{portName}'.", ex.Message);
            }
        }, ct);
    }

    public Task<OperationResult> UpdateTcpIpPortAsync(UpdatePortRequest request, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            if (!_privilegeService.IsAdministrator())
            {
                return OperationResult.Fail(
                    "Editar portas TCP/IP requer privilégios de administrador.",
                    requiresAdmin: true,
                    errorCode: "ADMIN_REQUIRED");
            }

            var (vName, eName) = InputValidator.ValidatePortName(request.PortName);
            if (!vName) return OperationResult.Fail(eName!);

            var (vHost, eHost) = InputValidator.ValidateHostOrIp(request.HostAddress);
            if (!vHost) return OperationResult.Fail(eHost!);

            var (vPort, ePort) = InputValidator.ValidateTcpPort(request.PortNumber);
            if (!vPort) return OperationResult.Fail(ePort!);

            try
            {
                var escaped = InputValidator.SanitizeWqlLiteral(request.PortName.Trim());
                using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_TCPIPPrinterPort WHERE Name = '{escaped}'");
                var portObj = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (portObj is null)
                    return OperationResult.Fail($"Porta TCP/IP '{request.PortName}' não encontrada.");

                portObj["HostAddress"] = request.HostAddress.Trim();
                portObj["PortNumber"] = request.PortNumber;
                portObj["Protocol"] = request.Protocol.Equals("LPR", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
                if (request.Protocol.Equals("LPR", StringComparison.OrdinalIgnoreCase))
                {
                    portObj["Queue"] = string.IsNullOrWhiteSpace(request.QueueName) ? "lp" : request.QueueName.Trim();
                    portObj["ByteCount"] = request.ByteCountEnabled;
                }
                portObj["SNMPEnabled"] = request.SnmpEnabled;
                if (request.SnmpEnabled)
                {
                    portObj["SNMPCommunity"] = string.IsNullOrWhiteSpace(request.SnmpCommunity) ? "public" : request.SnmpCommunity.Trim();
                }

                portObj.Put(new PutOptions { Type = PutType.UpdateOnly });

                _logger.Success("Portas", "Editar Porta TCP/IP", $"Porta '{request.PortName}' atualizada para {request.HostAddress}:{request.PortNumber} ({request.Protocol}).", isAdminOperation: true);
                return OperationResult.Ok($"Configuração da porta '{request.PortName}' atualizada com sucesso.");
            }
            catch (ManagementException mex) when (mex.ErrorCode == ManagementStatus.AccessDenied)
            {
                return OperationResult.Fail("Acesso negado ao editar porta TCP/IP.", requiresAdmin: true);
            }
            catch (Exception ex)
            {
                _logger.Error("Portas", "Editar Porta TCP/IP", $"Falha ao editar porta '{request.PortName}'.", ex: ex);
                return OperationResult.Fail($"Não foi possível atualizar a porta '{request.PortName}'.", ex.Message);
            }
        }, ct);
    }

    public async Task<OperationResult> DeleteUnusedPortAsync(string portName, CancellationToken ct = default)
    {
        if (!_privilegeService.IsAdministrator())
        {
            return OperationResult.Fail(
                "Eliminar portas de impressão requer privilégios de administrador.",
                requiresAdmin: true,
                errorCode: "ADMIN_REQUIRED");
        }

        var (valid, err) = InputValidator.ValidatePortName(portName);
        if (!valid) return OperationResult.Fail(err!);

        var allPorts = await GetAllPortsAsync(ct);
        var target = allPorts.FirstOrDefault(p => string.Equals(p.Name, portName.Trim(), StringComparison.OrdinalIgnoreCase));
        if (target is null)
            return OperationResult.Fail($"Porta '{portName}' não encontrada.");

        if (!target.IsTcpIp)
            return OperationResult.Fail($"A porta '{portName}' ({target.PortType}) é gerida pelo sistema Windows e não pode ser removida diretamente.");

        if (target.IsInUse)
        {
            return OperationResult.Fail(
                $"A porta '{portName}' está atualmente associada a: {string.Join(", ", target.AssignedPrinters)}.",
                "Altere primeiro a porta dessas impressoras antes de eliminar esta porta.");
        }

        return await Task.Run(() =>
        {
            try
            {
                var escaped = InputValidator.SanitizeWqlLiteral(portName.Trim());
                using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_TCPIPPrinterPort WHERE Name = '{escaped}'");
                var portObj = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (portObj is null)
                    return OperationResult.Fail($"Porta TCP/IP '{portName}' não encontrada.");

                portObj.Delete();
                _logger.Success("Portas", "Eliminar Porta", $"Porta TCP/IP não utilizada '{portName}' eliminada.", isAdminOperation: true);
                return OperationResult.Ok($"Porta '{portName}' eliminada com sucesso.");
            }
            catch (Exception ex)
            {
                _logger.Error("Portas", "Eliminar Porta", $"Erro ao eliminar porta '{portName}'.", ex: ex);
                return OperationResult.Fail($"Falha ao eliminar a porta '{portName}'.", ex.Message);
            }
        }, ct);
    }

    public Task<List<PrinterDriverInfo>> GetAllDriversAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var drivers = new List<PrinterDriverInfo>();
            var printersByDriver = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using var pSearcher = new ManagementObjectSearcher("SELECT Name, DriverName FROM Win32_Printer");
                foreach (ManagementObject p in pSearcher.Get())
                {
                    var pName = p["Name"]?.ToString() ?? string.Empty;
                    var dName = p["DriverName"]?.ToString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(dName)) continue;

                    if (!printersByDriver.TryGetValue(dName, out var list))
                    {
                        list = new List<string>();
                        printersByDriver[dName] = list;
                    }
                    list.Add(pName);
                }
            }
            catch { }

            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_PrinterDriver");
                foreach (ManagementObject obj in searcher.Get())
                {
                    ct.ThrowIfCancellationRequested();

                    // WMI Win32_PrinterDriver.Name format: "Driver Name,3,Windows x64"
                    var rawName = obj["Name"]?.ToString() ?? string.Empty;
                    var parts = rawName.Split(',');
                    var cleanName = parts.Length > 0 ? parts[0].Trim() : rawName;
                    var versionCode = Convert.ToUInt32(obj["Version"] ?? 0u);
                    var environment = obj["SupportedPlatform"]?.ToString() ?? (parts.Length > 2 ? parts[2].Trim() : "Windows x64");
                    var driverPath = obj["DriverPath"]?.ToString() ?? string.Empty;
                    var dataFile = obj["DataFile"]?.ToString() ?? string.Empty;
                    var configFile = obj["ConfigFile"]?.ToString() ?? string.Empty;
                    var infPath = obj["InfName"]?.ToString() ?? string.Empty;
                    var manufacturer = obj["OEMUrl"]?.ToString();

                    var (parsedBrand, _) = PrinterManagementService.ParseManufacturerAndModel(cleanName, cleanName);
                    var fileExists = string.IsNullOrWhiteSpace(driverPath) || File.Exists(driverPath);
                    var usedBy = printersByDriver.TryGetValue(cleanName, out var uList) ? uList : new List<string>();

                    var issues = AnalyzeDriverHealth(cleanName, versionCode, driverPath, dataFile, configFile, fileExists, usedBy);

                    drivers.Add(new PrinterDriverInfo
                    {
                        Name = cleanName,
                        Version = versionCode switch
                        {
                            2 => "Tipo 2 (Legado)",
                            3 => "Tipo 3 (v3)",
                            4 => "Tipo 4 (v4 Moderno)",
                            _ => $"v{versionCode}"
                        },
                        MajorVersion = versionCode,
                        Environment = environment,
                        Manufacturer = !string.IsNullOrWhiteSpace(manufacturer) ? manufacturer : parsedBrand,
                        DriverPath = driverPath,
                        DataFile = dataFile,
                        ConfigFile = configFile,
                        InfPath = infPath,
                        ProviderName = parsedBrand,
                        DriverFileExists = fileExists,
                        IsPotentiallyProblematic = issues.Count > 0,
                        Issues = issues,
                        UsedByPrinters = usedBy
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.Error("Controladores", "Listar", "Erro ao consultar controladores de impressão instalados.", ex: ex);
            }

            return drivers
                .OrderByDescending(d => d.IsPotentiallyProblematic)
                .ThenByDescending(d => d.UsedByPrinters.Count)
                .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, ct);
    }

    public async Task<List<PortConfigIssue>> DetectMisconfiguredPortsAsync(int tcpTimeoutMs = 1500, CancellationToken ct = default)
    {
        var issues = new List<PortConfigIssue>();
        var ports = await GetAllPortsAsync(ct);

        foreach (var port in ports.Where(p => p.IsTcpIp))
        {
            ct.ThrowIfCancellationRequested();

            foreach (var w in port.ConfigurationWarnings)
            {
                issues.Add(new PortConfigIssue
                {
                    PortName = port.Name,
                    HostAddress = port.HostAddress,
                    PortNumber = port.PortNumber,
                    IssueTitle = "Configuração de Porta TCP/IP Suspeita",
                    Details = w,
                    Severity = w.Contains("inválido", StringComparison.OrdinalIgnoreCase) ? DiagnosticSeverity.High : DiagnosticSeverity.Medium,
                    Recommendation = "Reveja as propriedades da porta no módulo de Portas e valide o IP, porta TCP e estado SNMP."
                });
            }

            if (!port.IsInUse)
            {
                issues.Add(new PortConfigIssue
                {
                    PortName = port.Name,
                    HostAddress = port.HostAddress,
                    PortNumber = port.PortNumber,
                    IssueTitle = "Porta TCP/IP Órfã (Não Utilizada)",
                    Details = $"A porta '{port.Name}' ({port.HostAddress}:{port.PortNumber}) não está associada a nenhuma impressora.",
                    Severity = DiagnosticSeverity.Low,
                    Recommendation = "Pode eliminar esta porta caso já não seja necessária."
                });
                continue;
            }

            // Live reachability probe for active TCP/IP ports
            if (!string.IsNullOrWhiteSpace(port.HostAddress) && port.PortNumber is >= 1 and <= 65535)
            {
                bool reachable = await ProbeTcpAsync(port.HostAddress, port.PortNumber, tcpTimeoutMs, ct);
                if (!reachable)
                {
                    issues.Add(new PortConfigIssue
                    {
                        PortName = port.Name,
                        HostAddress = port.HostAddress,
                        PortNumber = port.PortNumber,
                        IssueTitle = "Porta TCP/IP Inacessível",
                        Details = $"Falha ao estabelecer ligação TCP com {port.HostAddress}:{port.PortNumber} (impressora(s): {string.Join(", ", port.AssignedPrinters)}).",
                        Severity = DiagnosticSeverity.High,
                        Recommendation = "Confirme se o IP da impressora mudou (DHCP), se o equipamento está ligado ou se a firewall bloqueia a porta."
                    });
                }
            }
        }

        return issues;
    }

    private static async Task<bool> ProbeTcpAsync(string host, int port, int timeoutMs, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            await client.ConnectAsync(host, port, cts.Token);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }

    internal static List<string> EvaluateTcpPortWarnings(string host, int portNumber, string protocol, string queue, bool snmpEnabled)
    {
        var warnings = new List<string>();
        var (hostValid, _) = InputValidator.ValidateHostOrIp(host);
        if (!hostValid)
            warnings.Add($"Endereço de anfitrião inválido ou vazio ('{host}').");

        if (portNumber is < 1 or > 65535)
            warnings.Add($"Número de porta TCP fora do intervalo válido ({portNumber}).");
        else if (protocol == "RAW" && portNumber != 9100 && portNumber != 9101 && portNumber != 9102 && portNumber != 631)
            warnings.Add($"Porta TCP pouco comum para protocolo RAW ({portNumber}; habitual: 9100).");
        else if (protocol == "LPR" && portNumber != 515)
            warnings.Add($"Protocolo LPR configurado na porta {portNumber} em vez de 515.");

        if (protocol == "LPR" && string.IsNullOrWhiteSpace(queue))
            warnings.Add("Protocolo LPR sem nome de fila especificado (ex.: 'lp' ou 'RAW').");

        if (snmpEnabled)
            warnings.Add("Estado SNMP ativado: pode causar falsos estados 'Offline' em impressoras que não respondem a SNMP.");

        return warnings;
    }

    internal static List<string> AnalyzeDriverHealth(
        string name,
        uint majorVersion,
        string driverPath,
        string dataFile,
        string configFile,
        bool driverFileExists,
        List<string> usedBy)
    {
        var issues = new List<string>();

        if (!driverFileExists)
            issues.Add($"Ficheiro principal do controlador em falta no disco: {driverPath}");

        if (!string.IsNullOrWhiteSpace(dataFile) && !File.Exists(dataFile))
            issues.Add($"Ficheiro de dados do controlador ausente: {dataFile}");

        if (!string.IsNullOrWhiteSpace(configFile) && !File.Exists(configFile))
            issues.Add($"Ficheiro de configuração do controlador ausente: {configFile}");

        if (majorVersion <= 2)
            issues.Add("Controlador legado Tipo 2 (arquitetura obsoleta, sujeito a falhas no Windows 10/11).");
        else if (majorVersion == 3 && !name.Contains("Microsoft", StringComparison.OrdinalIgnoreCase))
            issues.Add("Controlador Tipo 3 (v3): verificar compatibilidade com atualizações de segurança Print Spooler/Point and Print.");

        if (name.Contains("Generic / Text Only", StringComparison.OrdinalIgnoreCase) && usedBy.Count > 0)
            issues.Add("Controlador genérico de texto em uso: funcionalidade gráfica limitada.");

        return issues;
    }

    private static string ClassifyPortType(string portName)
    {
        if (portName.StartsWith("USB", StringComparison.OrdinalIgnoreCase)) return "USB";
        if (portName.StartsWith("WSD", StringComparison.OrdinalIgnoreCase)) return "WSD (Web Services)";
        if (portName.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) return "Paralela (LPT)";
        if (portName.StartsWith("COM", StringComparison.OrdinalIgnoreCase)) return "Série (COM)";
        if (portName.StartsWith("PORTPROMPT", StringComparison.OrdinalIgnoreCase) ||
            portName.StartsWith("FILE", StringComparison.OrdinalIgnoreCase) ||
            portName.StartsWith("NUL", StringComparison.OrdinalIgnoreCase) ||
            portName.StartsWith("SHRFAX", StringComparison.OrdinalIgnoreCase))
            return "Local / Virtual";
        if (portName.StartsWith("\\\\", StringComparison.OrdinalIgnoreCase)) return "Partilha de Rede (SMB)";
        return "Local / Personalizada";
    }

    private static string DescribeNonTcpPort(string portName) => ClassifyPortType(portName) switch
    {
        "USB" => "Porta Virtual USB de Impressora",
        "WSD (Web Services)" => "Porta WSD Dinâmica (pode perder ligação se o IP mudar)",
        "Local / Virtual" => "Porta Local ou Impressora Virtual (PDF/XPS/Ficheiro)",
        "Partilha de Rede (SMB)" => "Impressora Partilhada em Servidor/PC de Rede",
        _ => "Porta gerida pelo Windows Print Spooler"
    };
}
