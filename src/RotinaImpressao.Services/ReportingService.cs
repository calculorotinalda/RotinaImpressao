using System.Net;
using System.Text;
using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;
using RotinaImpressao.Core.Validation;

namespace RotinaImpressao.Services;

public sealed class ReportingService : IReportingService
{
    private readonly IActivityLogger _logger;

    public ReportingService(IActivityLogger logger)
    {
        _logger = logger;
    }

    public Task<OperationResult> ExportInventoryCsvAsync(IEnumerable<PrinterInfo> printers, string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (valid, err) = InputValidator.ValidateExportPath(filePath, ".csv");
            if (!valid) return OperationResult.Fail(err!);

            try
            {
                var dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var sb = new StringBuilder();
                sb.AppendLine("Nome;Fabricante;Modelo;EnderecoIP;Porta;Controlador;Estado;Predefinida;Offline;Pausada;Partilhada;TrabalhosPendentes;TrabalhosBloqueados;Localizacao;Comentario");

                foreach (var p in printers)
                {
                    ct.ThrowIfCancellationRequested();
                    sb.AppendLine(string.Join(";",
                        CsvEscape(p.Name),
                        CsvEscape(p.Manufacturer),
                        CsvEscape(p.Model),
                        CsvEscape(p.IpAddress),
                        CsvEscape(p.PortName),
                        CsvEscape(p.DriverName),
                        CsvEscape(p.StatusText),
                        p.IsDefault ? "Sim" : "Não",
                        p.IsOffline ? "Sim" : "Não",
                        p.IsPaused ? "Sim" : "Não",
                        p.IsShared ? "Sim" : "Não",
                        p.JobCount.ToString(),
                        p.BlockedJobCount.ToString(),
                        CsvEscape(p.Location),
                        CsvEscape(p.Comment)));
                }

                // UTF-8 with BOM so Microsoft Excel renders Portuguese characters cleanly
                File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                _logger.Success("Relatórios", "Exportar CSV", $"Inventário exportado para CSV: {filePath}");
                return OperationResult.Ok($"Inventário CSV exportado com sucesso para:\n{filePath}", new { filePath });
            }
            catch (Exception ex)
            {
                _logger.Error("Relatórios", "Exportar CSV", "Erro ao exportar inventário CSV.", ex: ex);
                return OperationResult.Fail("Falha ao exportar inventário CSV.", ex.Message);
            }
        }, ct);
    }

    public Task<OperationResult> ExportInventoryHtmlAsync(IEnumerable<PrinterInfo> printers, DashboardSummary summary, string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (valid, err) = InputValidator.ValidateExportPath(filePath, ".html", ".htm");
            if (!valid) return OperationResult.Fail(err!);

            try
            {
                var dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var list = printers.ToList();
                var rows = new StringBuilder();
                foreach (var p in list)
                {
                    var badgeClass = p.HealthState switch
                    {
                        PrinterHealthState.Online => "badge-online",
                        PrinterHealthState.Printing => "badge-printing",
                        PrinterHealthState.Offline => "badge-offline",
                        PrinterHealthState.Warning => "badge-warning",
                        _ => "badge-gray"
                    };

                    rows.AppendLine($@"<tr>
  <td><strong>{Enc(p.Name)}</strong>{(p.IsDefault ? " <span class='tag-default'>Predefinida</span>" : "")}</td>
  <td>{Enc(p.Manufacturer)}</td>
  <td>{Enc(p.Model)}</td>
  <td><code>{Enc(string.IsNullOrEmpty(p.IpAddress) ? "-" : p.IpAddress)}</code></td>
  <td><code>{Enc(p.PortName)}</code></td>
  <td>{Enc(p.DriverName)}</td>
  <td><span class='badge {badgeClass}'>{Enc(p.StatusText)}</span></td>
  <td style='text-align:center'>{p.JobCount}</td>
</tr>");
                }

                var html = $@"<!DOCTYPE html>
<html lang='pt-PT'>
<head>
<meta charset='utf-8'>
<title>RotinaImpressao - Inventário de Impressoras</title>
<style>
  body {{ font-family: 'Segoe UI', system-ui, sans-serif; background: #f4f7fb; color: #0f172a; margin: 0; padding: 32px; }}
  .container {{ max-width: 1200px; margin: 0 auto; background: #fff; border-radius: 14px; box-shadow: 0 10px 30px rgba(11,25,44,.08); overflow: hidden; }}
  .header {{ background: linear-gradient(135deg, #0b192c, #0f2c52); color: #fff; padding: 28px 32px; border-bottom: 4px solid #00a8ff; display:flex; justify-content:space-between; align-items:center; }}
  .header h1 {{ margin: 0; font-size: 24px; letter-spacing: -.02em; }}
  .header p {{ margin: 4px 0 0; color: #9ec5fe; font-size: 13px; }}
  .kpis {{ display: grid; grid-template-columns: repeat(5, 1fr); gap: 14px; padding: 24px 32px; background: #f8fafc; border-bottom: 1px solid #e2e8f0; }}
  .kpi {{ background: #fff; border: 1px solid #e2e8f0; border-radius: 10px; padding: 14px 16px; }}
  .kpi-label {{ font-size: 12px; color: #64748b; text-transform: uppercase; letter-spacing: .04em; }}
  .kpi-val {{ font-size: 24px; font-weight: 700; margin-top: 4px; color: #0b192c; }}
  .content {{ padding: 24px 32px; }}
  table {{ width: 100%; border-collapse: collapse; font-size: 13px; }}
  th {{ text-align: left; background: #f1f5f9; color: #334155; padding: 11px 10px; border-bottom: 2px solid #cbd5e1; font-weight: 600; }}
  td {{ padding: 10px; border-bottom: 1px solid #e2e8f0; vertical-align: middle; }}
  tr:hover td {{ background: #f8fafc; }}
  code {{ background: #eef4fc; color: #0b4a8c; padding: 2px 6px; border-radius: 4px; font-size: 12px; }}
  .badge {{ display: inline-block; padding: 3px 9px; border-radius: 999px; font-size: 11px; font-weight: 600; }}
  .badge-online {{ background: #dcfce7; color: #166534; }}
  .badge-offline {{ background: #fee2e2; color: #991b1b; }}
  .badge-warning {{ background: #fef3c7; color: #92400e; }}
  .badge-printing {{ background: #dbeafe; color: #1e40af; }}
  .badge-gray {{ background: #e2e8f0; color: #475569; }}
  .tag-default {{ background: #007bff; color: #fff; font-size: 10px; padding: 2px 6px; border-radius: 4px; margin-left: 6px; }}
  .footer {{ padding: 16px 32px; font-size: 12px; color: #64748b; border-top: 1px solid #e2e8f0; display:flex; justify-content:space-between; }}
</style>
</head>
<body>
<div class='container'>
  <div class='header'>
    <div>
      <h1>RotinaImpressao — Inventário de Impressoras</h1>
      <p>Controlo total. Impressão sem complicações.</p>
    </div>
    <div style='text-align:right;font-size:12px;color:#cbd5e1'>
      <div>Computador: <strong>{Enc(Environment.MachineName)}</strong></div>
      <div>Gerado em: {DateTime.Now:yyyy-MM-dd HH:mm:ss}</div>
    </div>
  </div>
  <div class='kpis'>
    <div class='kpi'><div class='kpi-label'>Total Impressoras</div><div class='kpi-val'>{summary.TotalPrinters}</div></div>
    <div class='kpi'><div class='kpi-label'>Online</div><div class='kpi-val' style='color:#16a34a'>{summary.OnlinePrinters}</div></div>
    <div class='kpi'><div class='kpi-label'>Offline</div><div class='kpi-val' style='color:#dc2626'>{summary.OfflinePrinters}</div></div>
    <div class='kpi'><div class='kpi-label'>Com Problemas</div><div class='kpi-val' style='color:#d97706'>{summary.ProblemPrinters}</div></div>
    <div class='kpi'><div class='kpi-label'>Print Spooler</div><div class='kpi-val' style='font-size:16px;margin-top:9px'>{Enc(summary.Spooler.Status)}</div></div>
  </div>
  <div class='content'>
    <table>
      <thead>
        <tr><th>Impressora</th><th>Fabricante</th><th>Modelo</th><th>IP</th><th>Porta</th><th>Controlador</th><th>Estado</th><th style='text-align:center'>Fila</th></tr>
      </thead>
      <tbody>
        {rows}
      </tbody>
    </table>
  </div>
  <div class='footer'>
    <span>RotinaImpressao — Professional Printer Management</span>
    <span>Utilizador: {Enc(Environment.UserName)}</span>
  </div>
</div>
</body>
</html>";

                File.WriteAllText(filePath, html, Encoding.UTF8);
                _logger.Success("Relatórios", "Exportar HTML", $"Inventário exportado para HTML: {filePath}");
                return OperationResult.Ok($"Inventário HTML exportado com sucesso para:\n{filePath}", new { filePath });
            }
            catch (Exception ex)
            {
                _logger.Error("Relatórios", "Exportar HTML", "Erro ao exportar inventário HTML.", ex: ex);
                return OperationResult.Fail("Falha ao exportar inventário HTML.", ex.Message);
            }
        }, ct);
    }

    public Task<OperationResult> ExportDiagnosticPdfAsync(DiagnosticReport report, string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (valid, err) = InputValidator.ValidateExportPath(filePath, ".pdf");
            if (!valid) return OperationResult.Fail(err!);

            try
            {
                var dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var pdf = new PdfDocumentBuilder();
                pdf.AddHeaderBanner(
                    "RotinaImpressao - Relatorio de Diagnostico",
                    "Professional Printer Management | Controlo total. Impressao sem complicacoes.",
                    $"ID: {report.ReportId} | {report.GeneratedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}");

                var scoreColor = report.HealthScore >= 85
                    ? (0.08f, 0.65f, 0.35f)
                    : report.HealthScore >= 50
                        ? (0.88f, 0.58f, 0.05f)
                        : (0.85f, 0.18f, 0.20f);

                pdf.AddKpiRow(
                    ("Pontuacao de Saude", $"{report.HealthScore} / 100", scoreColor),
                    ("Estado Global", report.OverallStatus, scoreColor),
                    ("Print Spooler", report.SpoolerStatus.Status, report.SpoolerStatus.IsRunning ? (0.08f, 0.65f, 0.35f) : (0.85f, 0.18f, 0.20f)),
                    ("Problemas Detetados", report.Findings.Count.ToString(), report.Findings.Count == 0 ? (0.08f, 0.65f, 0.35f) : (0.88f, 0.35f, 0.10f)));

                pdf.AddSectionTitle("1. Resumo Executivo");
                pdf.AddKeyValueLine("Ambito", report.Scope);
                pdf.AddKeyValueLine("Computador", $"{Environment.MachineName} ({Environment.UserName})");
                pdf.AddKeyValueLine("Conclusao", report.Summary);

                if (report.PrinterSnapshot is not null)
                {
                    var p = report.PrinterSnapshot;
                    pdf.AddSectionTitle("2. Especificacoes da Impressora");
                    pdf.AddKeyValueLine("Nome", p.Name);
                    pdf.AddKeyValueLine("Fabricante / Modelo", $"{p.Manufacturer} — {p.Model}");
                    pdf.AddKeyValueLine("Controlador", p.DriverName);
                    pdf.AddKeyValueLine("Porta / Endereco IP", $"{p.PortName} {(string.IsNullOrEmpty(p.IpAddress) ? "" : $"({p.IpAddress})")}");
                    pdf.AddKeyValueLine("Estado Atual", $"{p.StatusText} (Trabalhos: {p.JobCount}, Bloqueados: {p.BlockedJobCount})");
                }

                pdf.AddSectionTitle("3. Verificacoes Tecnicas Executadas");
                foreach (var chk in report.Checks)
                {
                    ct.ThrowIfCancellationRequested();
                    pdf.AddCheckRow(chk.Name, chk.Passed, chk.Status, chk.Details);
                }

                pdf.AddSectionTitle("4. Problemas Identificados e Recomendacoes");
                if (report.Findings.Count == 0)
                {
                    pdf.AddParagraph("Nenhum problema tecnico foi identificado durante esta auditoria. Todos os subsistemas avaliados encontram-se operacionais.");
                }
                else
                {
                    foreach (var f in report.Findings)
                    {
                        ct.ThrowIfCancellationRequested();
                        pdf.AddFindingCard(
                            f.Severity.ToString(),
                            f.Category,
                            f.Title,
                            f.Description,
                            f.ProbableCause,
                            f.RecommendedSolution);
                    }
                }

                var bytes = pdf.BuildBytes();
                File.WriteAllBytes(filePath, bytes);

                _logger.Success("Relatórios", "Exportar PDF", $"Relatório técnico PDF gerado: {filePath}", report.PrinterName);
                return OperationResult.Ok($"Relatório PDF guardado com sucesso em:\n{filePath}", new { filePath, sizeBytes = bytes.Length });
            }
            catch (Exception ex)
            {
                _logger.Error("Relatórios", "Exportar PDF", "Erro ao gerar relatório PDF.", report.PrinterName, ex);
                return OperationResult.Fail("Falha ao gerar o relatório PDF.", ex.Message);
            }
        }, ct);
    }

    private static string CsvEscape(string? val)
    {
        if (string.IsNullOrEmpty(val)) return string.Empty;
        if (val.Contains(';') || val.Contains('"') || val.Contains('\n') || val.Contains('\r'))
            return "\"" + val.Replace("\"", "\"\"") + "\"";
        return val;
    }

    private static string Enc(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
}
