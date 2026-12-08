using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;

namespace RotinaImpressao.Diagnostics;

public sealed class SmartDiagnosticsService : ISmartDiagnosticsService
{
    private readonly ISpoolerService _spoolerService;
    private readonly IPrinterManagementService _printerService;
    private readonly IPrintQueueService _queueService;
    private readonly IPortAndDriverService _portAndDriverService;
    private readonly INetworkDiagnosticsService _networkService;
    private readonly ISettingsService _settingsService;
    private readonly IActivityLogger _logger;

    public SmartDiagnosticsService(
        ISpoolerService spoolerService,
        IPrinterManagementService printerService,
        IPrintQueueService queueService,
        IPortAndDriverService portAndDriverService,
        INetworkDiagnosticsService networkService,
        ISettingsService settingsService,
        IActivityLogger logger)
    {
        _spoolerService = spoolerService;
        _printerService = printerService;
        _queueService = queueService;
        _portAndDriverService = portAndDriverService;
        _networkService = networkService;
        _settingsService = settingsService;
        _logger = logger;
    }

    public async Task<DiagnosticReport> RunPrinterDiagnosticsAsync(string printerName, CancellationToken ct = default)
    {
        var settings = _settingsService.Load();
        var report = new DiagnosticReport
        {
            Scope = $"Impressora: {printerName}",
            PrinterName = printerName,
            GeneratedAtUtc = DateTime.UtcNow
        };

        // 1. Spooler check
        var spooler = await _spoolerService.GetStatusAsync(ct);
        report.SpoolerStatus = spooler;
        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Serviço Windows Print Spooler",
            Passed = spooler.IsRunning,
            Status = spooler.Status,
            Details = $"Tipo de arranque: {spooler.StartType}"
        });

        if (!spooler.IsRunning)
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Spooler",
                Title = "Serviço Print Spooler parado",
                Description = $"O serviço Print Spooler encontra-se em estado '{spooler.Status}'. Nenhuma impressão funcionará até ser iniciado.",
                ProbableCause = "Falha anterior do serviço, conflito de controlador ou paragem manual.",
                Severity = DiagnosticSeverity.Critical,
                RecommendedSolution = "Iniciar o serviço Windows Print Spooler e verificar se permanece em execução.",
                CanAutoFix = true,
                AutoFixAction = "start_spooler",
                RequiresAdmin = true,
                TargetPrinter = printerName
            });
        }

        // 2. Printer existence & status
        var printer = await _printerService.GetPrinterAsync(printerName, ct);
        if (printer is null)
        {
            report.Checks.Add(new DiagnosticCheckItem
            {
                Name = "Presença da Impressora",
                Passed = false,
                Status = "Não encontrada",
                Details = $"A impressora '{printerName}' não foi encontrada no Windows."
            });
            FinalizeReportScore(report);
            return report;
        }

        report.PrinterSnapshot = printer;
        bool printerHealthy = !printer.IsOffline && !printer.IsPaused && printer.DetectedErrorState == "Nenhum";
        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Estado da Impressora",
            Passed = printerHealthy,
            Status = printer.StatusText,
            Details = $"Offline: {(printer.IsOffline ? "Sim" : "Não")} | Pausada: {(printer.IsPaused ? "Sim" : "Não")} | Erro: {printer.DetectedErrorState}"
        });

        if (printer.IsOffline)
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Estado",
                Title = "Impressora em estado Offline",
                Description = $"A impressora '{printer.Name}' está marcada como Offline no Windows.",
                ProbableCause = "Opção 'Trabalhar Offline' ativa, equipamento desligado, SNMP sem resposta ou falha de rede/cabo.",
                Severity = DiagnosticSeverity.High,
                RecommendedSolution = "Desativar o modo 'Trabalhar Offline' no Windows e verificar alimentação/ligação de rede ou USB.",
                CanAutoFix = true,
                AutoFixAction = "bring_out_of_offline",
                RequiresAdmin = false,
                TargetPrinter = printer.Name
            });
        }

        if (printer.IsPaused)
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Estado",
                Title = "Fila da impressora pausada",
                Description = $"A impressora '{printer.Name}' está pausada e não processará trabalhos pendentes.",
                ProbableCause = "Pausa manual do utilizador ou interrupção automática após erro anterior.",
                Severity = DiagnosticSeverity.Medium,
                RecommendedSolution = "Retomar a fila de impressão para permitir o envio imediato de documentos.",
                CanAutoFix = true,
                AutoFixAction = "resume_printer",
                RequiresAdmin = false,
                TargetPrinter = printer.Name
            });
        }

        if (printer.DetectedErrorState != "Nenhum")
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Hardware / Dispositivo",
                Title = $"Alerta reportado pela impressora: {printer.DetectedErrorState}",
                Description = $"O Windows recebeu o estado de erro '{printer.DetectedErrorState}' da impressora '{printer.Name}'.",
                ProbableCause = "Falta de papel, tampa aberta, nível crítico de consumível ou encravamento físico.",
                Severity = DiagnosticSeverity.High,
                RecommendedSolution = "Verifique fisicamente o painel e bandejas do equipamento antes de reenviar trabalhos.",
                CanAutoFix = false,
                TargetPrinter = printer.Name
            });
        }

        // 3. Port inspection
        var ports = await _portAndDriverService.GetAllPortsAsync(ct);
        var portInfo = ports.FirstOrDefault(p => string.Equals(p.Name, printer.PortName, StringComparison.OrdinalIgnoreCase));
        bool portOk = portInfo is not null && portInfo.ConfigurationWarnings.Count == 0 && !printer.PortName.StartsWith("WSD", StringComparison.OrdinalIgnoreCase);

        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Configuração da Porta",
            Passed = portOk,
            Status = portInfo?.PortType ?? "Desconhecida",
            Details = portInfo is not null
                ? $"{portInfo.Name} {(portInfo.IsTcpIp ? $"({portInfo.HostAddress}:{portInfo.PortNumber} / {portInfo.Protocol})" : "")}"
                : printer.PortName
        });

        if (printer.PortName.StartsWith("WSD", StringComparison.OrdinalIgnoreCase))
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Porta",
                Title = "Utilização de porta WSD dinâmica",
                Description = $"A impressora utiliza a porta '{printer.PortName}' (Web Services for Devices), conhecida por causar estados 'Offline' intermitentes.",
                ProbableCause = "Alteração de endereço IP via DHCP ou perda de descoberta multicast WSD na rede.",
                Severity = DiagnosticSeverity.Medium,
                RecommendedSolution = "Crie uma porta Standard TCP/IP com o IP fixo da impressora e associe-a na aba Portas.",
                CanAutoFix = false,
                TargetPrinter = printer.Name,
                TargetPort = printer.PortName
            });
        }

        if (portInfo is not null && portInfo.IsTcpIp)
        {
            if (portInfo.SnmpEnabled)
            {
                report.Findings.Add(new DiagnosticFinding
                {
                    Category = "Porta TCP/IP",
                    Title = "Estado SNMP ativado na porta TCP/IP",
                    Description = $"A porta '{portInfo.Name}' tem a monitorização SNMP ativa, o que frequentemente marca impressoras funcionais como Offline.",
                    ProbableCause = "Equipamento sem SNMP v1/public ativo ou bloqueado por firewall/VLAN.",
                    Severity = DiagnosticSeverity.Medium,
                    RecommendedSolution = "Desativar o Estado SNMP na configuração da porta TCP/IP.",
                    CanAutoFix = true,
                    AutoFixAction = "disable_port_snmp",
                    RequiresAdmin = true,
                    TargetPrinter = printer.Name,
                    TargetPort = portInfo.Name
                });
            }

            foreach (var warning in portInfo.ConfigurationWarnings.Where(w => !w.Contains("SNMP", StringComparison.OrdinalIgnoreCase)))
            {
                report.Findings.Add(new DiagnosticFinding
                {
                    Category = "Porta TCP/IP",
                    Title = "Anomalia na configuração da porta TCP/IP",
                    Description = warning,
                    ProbableCause = "Porta TCP/IP criada manualmente com parâmetros incorretos.",
                    Severity = DiagnosticSeverity.High,
                    RecommendedSolution = "Edite a porta no módulo Portas e valide o endereço IP, porta (9100/515/631) e protocolo.",
                    CanAutoFix = false,
                    TargetPrinter = printer.Name,
                    TargetPort = portInfo.Name
                });
            }
        }

        // 4 & 5. IP connectivity + TCP port availability
        var extraPorts = new List<int>(settings.DiagnosticTcpPorts);
        if (portInfo is not null && portInfo.PortNumber > 0) extraPorts.Add(portInfo.PortNumber);

        var conn = await _networkService.TestPrinterConnectivityAsync(printer, extraPorts, settings.TcpTimeoutMs, ct);
        report.Connectivity = conn;

        if (!string.IsNullOrWhiteSpace(printer.IpAddress))
        {
            report.Checks.Add(new DiagnosticCheckItem
            {
                Name = "Conectividade IP (ICMP Ping)",
                Passed = conn.Ping?.Success ?? false,
                Status = conn.Ping?.Success == true ? $"{conn.Ping.AvgLatencyMs} ms" : "Sem resposta",
                Details = conn.Ping?.StatusMessage ?? "Não testado"
            });

            var openTcp = conn.TcpPorts.Where(t => t.IsOpen).ToList();
            report.Checks.Add(new DiagnosticCheckItem
            {
                Name = "Disponibilidade de Portas TCP (9100/515/631)",
                Passed = openTcp.Count > 0,
                Status = openTcp.Count > 0 ? $"Abertas: {string.Join(", ", openTcp.Select(p => p.Port))}" : "Todas inacessíveis",
                Details = conn.Summary
            });

            if (conn.Ping?.Success == false && openTcp.Count == 0)
            {
                report.Findings.Add(new DiagnosticFinding
                {
                    Category = "Comunicação de Rede",
                    Title = $"Impressora inacessível no endereço {printer.IpAddress}",
                    Description = "Nem o Ping ICMP nem as portas TCP de impressão (9100, 515, 631) responderam.",
                    ProbableCause = "Impressora desligada, cabo de rede desligado, alteração de IP por DHCP ou VLAN/firewall sem rota.",
                    Severity = DiagnosticSeverity.Critical,
                    RecommendedSolution = "Verifique a ligação física, confirme o IP atual no painel da impressora ou use o Scanner de Rede para localizar o novo IP.",
                    CanAutoFix = false,
                    TargetPrinter = printer.Name,
                    TargetPort = printer.PortName
                });
            }
            else if (conn.Ping?.Success == true && openTcp.Count == 0)
            {
                report.Findings.Add(new DiagnosticFinding
                {
                    Category = "Comunicação de Rede",
                    Title = "IP responde a Ping mas portas de impressão estão fechadas",
                    Description = $"O endereço {printer.IpAddress} respondeu a ICMP, mas as portas 9100, 515 e 631 não aceitaram ligação.",
                    ProbableCause = "Serviços RAW/LPR/IPP desativados na impressora, conflito de IP com outro dispositivo ou firewall local.",
                    Severity = DiagnosticSeverity.High,
                    RecommendedSolution = "Confirme que o IP pertence realmente à impressora e que a porta 9100 (RAW) ou 631 (IPP) está ativa no equipamento.",
                    CanAutoFix = false,
                    TargetPrinter = printer.Name,
                    TargetPort = printer.PortName
                });
            }
        }
        else
        {
            report.Checks.Add(new DiagnosticCheckItem
            {
                Name = "Conectividade da Porta",
                Passed = conn.OverallReachable,
                Status = conn.PortType,
                Details = conn.Summary
            });
        }

        // 6. Stuck / error print jobs
        var jobs = await _queueService.GetPrintJobsAsync(printer.Name, settings.StuckJobThresholdMinutes, ct);
        var blockedJobs = jobs.Where(j => j.IsBlocked || j.HasError).ToList();
        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Fila e Trabalhos Bloqueados",
            Passed = blockedJobs.Count == 0,
            Status = blockedJobs.Count == 0 ? $"{jobs.Count} trabalho(s) normais" : $"{blockedJobs.Count} bloqueado(s)/erro",
            Details = blockedJobs.Count > 0
                ? $"Primeiro trabalho afetado: #{blockedJobs[0].JobId} ({blockedJobs[0].DocumentName})"
                : "Sem trabalhos retidos ou com erro."
        });

        if (blockedJobs.Count > 0)
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Fila de Impressão",
                Title = $"{blockedJobs.Count} trabalho(s) bloqueado(s) ou com erro na fila",
                Description = $"Existem trabalhos retidos que podem impedir a impressão de novos documentos em '{printer.Name}'.",
                ProbableCause = "Documento corrompido, falha momentânea de comunicação ou erro anterior do spooler.",
                Severity = DiagnosticSeverity.High,
                RecommendedSolution = "Limpar os trabalhos bloqueados da fila (mediante confirmação) e, se persistir, reiniciar o Print Spooler.",
                CanAutoFix = true,
                AutoFixAction = "clear_blocked_jobs",
                RequiresAdmin = false,
                IsDestructive = true,
                TargetPrinter = printer.Name
            });
        }

        // 7. Driver health
        var drivers = await _portAndDriverService.GetAllDriversAsync(ct);
        var driver = drivers.FirstOrDefault(d => string.Equals(d.Name, printer.DriverName, StringComparison.OrdinalIgnoreCase));
        bool driverOk = driver is not null && !driver.IsPotentiallyProblematic;

        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Estado do Controlador (Driver)",
            Passed = driverOk,
            Status = driver?.Version ?? "Não encontrado",
            Details = driver is not null
                ? (driver.Issues.Count == 0 ? $"{driver.Name} ({driver.Environment})" : string.Join(" | ", driver.Issues))
                : $"Controlador '{printer.DriverName}' não encontrado na lista WMI."
        });

        if (driver is not null && driver.IsPotentiallyProblematic)
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Controlador",
                Title = $"Controlador potencialmente problemático: {driver.Name}",
                Description = string.Join(" ", driver.Issues),
                ProbableCause = "Controlador desatualizado (v2/v3), ficheiros ausentes ou controlador genérico.",
                Severity = driver.DriverFileExists ? DiagnosticSeverity.Low : DiagnosticSeverity.Critical,
                RecommendedSolution = "Instale a versão mais recente do controlador oficial (preferencialmente v4/Universal) do fabricante.",
                CanAutoFix = false,
                TargetPrinter = printer.Name
            });
        }

        // 8. Advanced configuration check
        var adv = await _printerService.GetAdvancedPropertiesAsync(printer.Name, ct);
        if (adv is not null)
        {
            report.Checks.Add(new DiagnosticCheckItem
            {
                Name = "Configuração do Spooler da Impressora",
                Passed = adv.SpoolEnabled,
                Status = adv.SpoolEnabled ? "Spooling ativo" : "Impressão direta",
                Details = $"Processador: {adv.PrintProcessor} | Tipo: {adv.DataType} | Atributos: {adv.AttributesSummary}"
            });
        }

        FinalizeReportScore(report);
        _logger.Info("Diagnóstico", "Diagnóstico Inteligente", $"Diagnóstico concluído para '{printerName}' — Pontuação: {report.HealthScore}/100 ({report.Findings.Count} problema(s)).", printerName);
        return report;
    }

    public async Task<DiagnosticReport> RunSystemDiagnosticsAsync(CancellationToken ct = default)
    {
        var settings = _settingsService.Load();
        var report = new DiagnosticReport
        {
            Scope = "Sistema Completo Windows",
            GeneratedAtUtc = DateTime.UtcNow
        };

        var spooler = await _spoolerService.GetStatusAsync(ct);
        report.SpoolerStatus = spooler;
        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Serviço Windows Print Spooler",
            Passed = spooler.IsRunning,
            Status = spooler.Status,
            Details = $"Arranque: {spooler.StartType}"
        });

        if (!spooler.IsRunning)
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Spooler",
                Title = "Serviço Print Spooler não está em execução",
                Description = "O serviço central de impressão do Windows encontra-se parado.",
                ProbableCause = "Paragem manual ou erro interno do spooler.",
                Severity = DiagnosticSeverity.Critical,
                RecommendedSolution = "Iniciar imediatamente o serviço Windows Print Spooler.",
                CanAutoFix = true,
                AutoFixAction = "start_spooler",
                RequiresAdmin = true
            });
        }

        var printers = await _printerService.GetAllPrintersAsync(ct);
        var offlinePrinters = printers.Where(p => p.IsOffline).ToList();
        var pausedPrinters = printers.Where(p => p.IsPaused).ToList();

        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Impressoras Instaladas",
            Passed = offlinePrinters.Count == 0 && pausedPrinters.Count == 0,
            Status = $"{printers.Count} total · {offlinePrinters.Count} offline · {pausedPrinters.Count} pausadas",
            Details = printers.Count == 0 ? "Nenhuma impressora instalada." : $"Predefinida: {printers.FirstOrDefault(p => p.IsDefault)?.Name ?? "Nenhuma"}"
        });

        foreach (var p in offlinePrinters)
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Impressora Offline",
                Title = $"Impressora offline: {p.Name}",
                Description = $"'{p.Name}' (porta {p.PortName}) está offline.",
                ProbableCause = "Modo 'Trabalhar Offline', falha de rede ou equipamento desligado.",
                Severity = DiagnosticSeverity.High,
                RecommendedSolution = "Tentar colocar online e verificar conectividade física/rede.",
                CanAutoFix = true,
                AutoFixAction = "bring_out_of_offline",
                TargetPrinter = p.Name
            });
        }

        foreach (var p in pausedPrinters)
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Impressora Pausada",
                Title = $"Impressora pausada: {p.Name}",
                Description = $"A fila de '{p.Name}' está pausada.",
                ProbableCause = "Pausa manual ou bloqueio anterior.",
                Severity = DiagnosticSeverity.Medium,
                RecommendedSolution = "Retomar a fila da impressora.",
                CanAutoFix = true,
                AutoFixAction = "resume_printer",
                TargetPrinter = p.Name
            });
        }

        var allJobs = await _queueService.GetPrintJobsAsync(null, settings.StuckJobThresholdMinutes, ct);
        var blocked = allJobs.Where(j => j.IsBlocked || j.HasError).ToList();
        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Filas de Impressão Globais",
            Passed = blocked.Count == 0,
            Status = $"{allJobs.Count} pendente(s) · {blocked.Count} bloqueado(s)",
            Details = blocked.Count == 0 ? "Todas as filas operam sem bloqueios." : "Existem trabalhos retidos ou com erro."
        });

        if (blocked.Count > 0)
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Filas",
                Title = $"{blocked.Count} trabalho(s) bloqueado(s) no sistema",
                Description = $"Trabalhos com erro ou retidos há mais de {settings.StuckJobThresholdMinutes} min nas filas do Windows.",
                ProbableCause = "Documentos corrompidos ou impressoras offline durante submissão.",
                Severity = DiagnosticSeverity.High,
                RecommendedSolution = "Eliminar os trabalhos bloqueados após confirmação.",
                CanAutoFix = true,
                AutoFixAction = "clear_blocked_jobs",
                IsDestructive = true
            });
        }

        var portIssues = await _portAndDriverService.DetectMisconfiguredPortsAsync(settings.TcpTimeoutMs, ct);
        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Auditoria de Portas TCP/IP",
            Passed = portIssues.Count == 0,
            Status = portIssues.Count == 0 ? "Sem anomalias" : $"{portIssues.Count} alerta(s)",
            Details = portIssues.Count == 0 ? "Todas as portas TCP/IP validadas." : portIssues[0].Details
        });

        foreach (var pi in portIssues)
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Portas TCP/IP",
                Title = $"{pi.IssueTitle}: {pi.PortName}",
                Description = pi.Details,
                ProbableCause = "Alteração de IP, SNMP ativo ou porta desatualizada.",
                Severity = pi.Severity,
                RecommendedSolution = pi.Recommendation,
                CanAutoFix = pi.Details.Contains("SNMP", StringComparison.OrdinalIgnoreCase),
                AutoFixAction = pi.Details.Contains("SNMP", StringComparison.OrdinalIgnoreCase) ? "disable_port_snmp" : null,
                RequiresAdmin = pi.Details.Contains("SNMP", StringComparison.OrdinalIgnoreCase),
                TargetPort = pi.PortName
            });
        }

        var drivers = await _portAndDriverService.GetAllDriversAsync(ct);
        var badDrivers = drivers.Where(d => d.IsPotentiallyProblematic && d.UsedByPrinters.Count > 0).ToList();
        report.Checks.Add(new DiagnosticCheckItem
        {
            Name = "Controladores de Impressão",
            Passed = badDrivers.Count == 0,
            Status = $"{drivers.Count} instalado(s) · {badDrivers.Count} com alertas",
            Details = badDrivers.Count == 0 ? "Controladores em uso saudáveis." : $"Verificar: {badDrivers[0].Name}"
        });

        foreach (var d in badDrivers)
        {
            report.Findings.Add(new DiagnosticFinding
            {
                Category = "Controladores",
                Title = $"Controlador em uso com alerta: {d.Name}",
                Description = string.Join(" ", d.Issues),
                ProbableCause = "Controlador legado ou ficheiros de driver em falta.",
                Severity = d.DriverFileExists ? DiagnosticSeverity.Low : DiagnosticSeverity.Critical,
                RecommendedSolution = "Atualize o controlador a partir do pacote oficial do fabricante.",
                CanAutoFix = false
            });
        }

        FinalizeReportScore(report);
        _logger.Info("Diagnóstico", "Diagnóstico Global", $"Auditoria concluída — Pontuação: {report.HealthScore}/100 ({report.Findings.Count} alertas).");
        return report;
    }

    public async Task<OperationResult> ExecuteAutoFixAsync(string action, string? printerName, string? portName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(action))
            return OperationResult.Fail("Ação de correção não especificada.");

        var settings = _settingsService.Load();

        switch (action.Trim().ToLowerInvariant())
        {
            case "start_spooler":
                return await _spoolerService.StartSpoolerAsync(ct);

            case "restart_spooler":
                return await _spoolerService.RestartSpoolerAsync(ct);

            case "set_online":
                if (string.IsNullOrWhiteSpace(printerName)) return OperationResult.Fail("Impressora não indicada.");
                return await _printerService.SetPrinterOnlineAsync(printerName, ct);

            case "bring_out_of_offline":
                if (string.IsNullOrWhiteSpace(printerName)) return OperationResult.Fail("Impressora não indicada.");
                return await _printerService.BringPrinterOutOfOfflineAsync(printerName, ct);

            case "resume_printer":
                if (string.IsNullOrWhiteSpace(printerName)) return OperationResult.Fail("Impressora não indicada.");
                return await _printerService.ResumePrinterAsync(printerName, ct);

            case "clear_blocked_jobs":
                return await _queueService.ClearBlockedJobsAsync(printerName, settings.StuckJobThresholdMinutes, ct);

            case "clear_queue":
                if (string.IsNullOrWhiteSpace(printerName)) return OperationResult.Fail("Impressora não indicada.");
                return await _queueService.ClearQueueAsync(printerName, ct);

            case "disable_port_snmp":
                if (string.IsNullOrWhiteSpace(portName)) return OperationResult.Fail("Nome da porta não indicado.");
                var ports = await _portAndDriverService.GetAllPortsAsync(ct);
                var target = ports.FirstOrDefault(p => string.Equals(p.Name, portName, StringComparison.OrdinalIgnoreCase) && p.IsTcpIp);
                if (target is null) return OperationResult.Fail($"Porta TCP/IP '{portName}' não encontrada.");
                return await _portAndDriverService.UpdateTcpIpPortAsync(new UpdatePortRequest
                {
                    PortName = target.Name,
                    HostAddress = target.HostAddress,
                    PortNumber = target.PortNumber,
                    Protocol = target.Protocol,
                    QueueName = target.QueueName,
                    SnmpEnabled = false,
                    SnmpCommunity = target.SnmpCommunity,
                    ByteCountEnabled = target.ByteCountEnabled
                }, ct);

            default:
                return OperationResult.Fail($"Ação de correção '{action}' não suportada.");
        }
    }

    internal static void FinalizeReportScore(DiagnosticReport report)
    {
        int penalty = 0;
        foreach (var f in report.Findings)
        {
            penalty += f.Severity switch
            {
                DiagnosticSeverity.Critical => 35,
                DiagnosticSeverity.High => 20,
                DiagnosticSeverity.Medium => 10,
                DiagnosticSeverity.Low => 5,
                _ => 0
            };
        }

        report.HealthScore = Math.Clamp(100 - penalty, 0, 100);
        report.OverallStatus = report.HealthScore switch
        {
            >= 90 => "Excelente",
            >= 75 => "Saudável com observações",
            >= 50 => "Atenção necessária",
            _ => "Crítico"
        };

        report.Summary = report.Findings.Count == 0
            ? $"Todas as {report.Checks.Count} verificações passaram sem problemas detetados."
            : $"Detetados {report.Findings.Count} problema(s) em {report.Checks.Count} verificações. Pontuação de saúde: {report.HealthScore}/100.";
    }
}
