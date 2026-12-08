/* RotinaImpressao — Intelligent Diagnostics Center & Network Scanner / Connectivity Tools */
window.RIDiagnostics = (() => {
  let selectedScope = '';
  let lastPingResult = null;
  let lastTcpResults = [];
  let lastIpDetection = null;

  function renderReportMarkup(report) {
    if (!report) return '';
    const radius = 58;
    const circumference = 2 * Math.PI * radius;
    const offset = circumference * (1 - (report.healthScore / 100));
    const scoreColor = report.healthScore >= 85 ? '#10b981' : report.healthScore >= 50 ? '#f59e0b' : '#ef4444';

    return `
      <div class="health-hero" style="margin-bottom:20px;padding:16px;border-radius:12px;background:var(--bg-surface-2);border:1px solid var(--border-subtle)">
        <div class="gauge-wrap">
          <svg class="gauge-svg" viewBox="0 0 140 140">
            <circle class="gauge-track" cx="70" cy="70" r="${radius}" />
            <circle class="gauge-fill" cx="70" cy="70" r="${radius}"
                    stroke="${scoreColor}"
                    stroke-dasharray="${circumference.toFixed(1)}"
                    stroke-dashoffset="${offset.toFixed(1)}" />
          </svg>
          <div class="gauge-center">
            <div class="gauge-score" style="color:${scoreColor}">${report.healthScore}</div>
            <div class="gauge-sub">SAÚDE / 100</div>
          </div>
        </div>
        <div>
          <div style="display:flex;align-items:center;gap:8px;flex-wrap:wrap;margin-bottom:6px">
            <span class="tag tag-blue">Relatório #${RI.escape(report.reportId)}</span>
            <span class="tag">${RI.escape(report.scope)}</span>
            <span class="tag">${RI.formatDate(report.generatedAtUtc)}</span>
          </div>
          <h3 style="margin:0 0 6px;font-size:18px;color:${scoreColor}">${RI.escape(report.overallStatus)}</h3>
          <p style="margin:0;color:var(--text-secondary);font-size:13.5px">${RI.escape(report.summary)}</p>
        </div>
      </div>

      <h4 style="margin:0 0 10px;font-size:14px">Verificações Executadas (${(report.checks || []).length})</h4>
      <div class="table-wrap" style="margin-bottom:20px">
        <table class="data-table">
          <thead><tr><th>Estado</th><th>Verificação</th><th>Resultado</th><th>Detalhes Técnicos</th></tr></thead>
          <tbody>
            ${(report.checks || []).map(c => `
              <tr>
                <td><span class="tag ${c.passed ? 'tag-ok' : 'tag-err'}">${c.passed ? 'OK' : 'ALERTA'}</span></td>
                <td><strong>${RI.escape(c.name)}</strong></td>
                <td>${RI.escape(c.status)}</td>
                <td style="font-size:12.5px;color:var(--text-secondary)">${RI.escape(c.details)}</td>
              </tr>
            `).join('')}
          </tbody>
        </table>
      </div>

      <h4 style="margin:0 0 10px;font-size:14px">Problemas Identificados &amp; Correções (${(report.findings || []).length})</h4>
      ${(!report.findings || report.findings.length === 0) ? `
        <div class="finding-card Low">
          <strong>Sistema sem problemas detetados</strong>
          <div style="font-size:13px;color:var(--text-secondary);margin-top:4px">Todas as verificações concluíram com sucesso.</div>
        </div>
      ` : report.findings.map(f => `
        <div class="finding-card ${RI.escape(f.severity)}">
          <div class="finding-header">
            <div style="display:flex;align-items:center;gap:8px;flex-wrap:wrap">
              <span class="tag ${f.severity === 'Critical' || f.severity === 'High' ? 'tag-err' : f.severity === 'Medium' ? 'tag-admin' : 'tag-blue'}">${RI.escape(f.severity)}</span>
              <span class="tag">${RI.escape(f.category)}</span>
              <strong>${RI.escape(f.title)}</strong>
            </div>
            ${f.canAutoFix && f.autoFixAction ? `
              <button class="btn btn-sm ${f.isDestructive ? 'btn-warning' : 'btn-primary'} js-autofix-btn"
                      data-action="${RI.escape(f.autoFixAction)}"
                      data-printer="${RI.escape(f.targetPrinter || '')}"
                      data-port="${RI.escape(f.targetPort || '')}"
                      data-destructive="${f.isDestructive ? '1' : '0'}"
                      data-title="${RI.escape(f.title)}">
                ${f.requiresAdmin ? '🛡 ' : ''}Tentar Corrigir Automaticamente
              </button>
            ` : ''}
          </div>
          <div style="font-size:13px">${RI.escape(f.description)}</div>
          <div class="finding-meta">
            <div><span style="color:var(--text-muted)">Causa provável:</span><br/>${RI.escape(f.probableCause)}</div>
            <div><span style="color:var(--status-online);font-weight:600">Solução recomendada:</span><br/>${RI.escape(f.recommendedSolution)}</div>
          </div>
        </div>
      `).join('')}
    `;
  }

  function bindAutoFixButtons(onAfterFix) {
    document.querySelectorAll('.js-autofix-btn').forEach(btn => {
      btn.onclick = () => {
        const action = btn.getAttribute('data-action');
        const printerName = btn.getAttribute('data-printer') || null;
        const portName = btn.getAttribute('data-port') || null;
        const destructive = btn.getAttribute('data-destructive') === '1';
        const title = btn.getAttribute('data-title');

        const execute = async () => {
          btn.disabled = true;
          btn.textContent = 'A corrigir...';
          const res = await RI.invoke('diagnostics.autoFix', { action, printerName, portName });
          RI.handleOpResult(res, async () => {
            await RI.refreshSnapshot();
            if (onAfterFix) await onAfterFix();
          });
          btn.disabled = false;
        };

        if (destructive) {
          RI.confirmAction({
            title: 'Confirmar Correção Automática',
            message: `A ação para "${title}" irá remover trabalhos bloqueados ou alterar filas. Pretende autorizar e continuar?`,
            confirmLabel: 'Autorizar e Corrigir',
            onConfirm: execute
          });
        } else {
          execute();
        }
      };
    });
  }

  function renderCenter(container, animate = true) {
    const report = RI.state.lastDiagnosticReport;
    const printerOpts = (RI.state.printers || []).map(p =>
      `<option value="${RI.escape(p.name)}" ${selectedScope === p.name ? 'selected' : ''}>Impressora: ${RI.escape(p.name)}</option>`
    ).join('');

    container.innerHTML = `
      <div class="${animate ? 'view-enter' : ''}">
        <div class="page-header">
          <div>
            <h1 class="page-title">Centro de Diagnóstico Inteligente</h1>
            <p class="page-subtitle">Auditoria automatizada ao Spooler, impressoras, portas TCP/IP, Ping ICMP, filas bloqueadas e controladores.</p>
          </div>
          <div class="page-actions">
            <select id="diag-scope-select" class="form-control" style="min-width:250px">
              <option value="" ${selectedScope === '' ? 'selected' : ''}>Sistema Completo Windows</option>
              ${printerOpts}
            </select>
            <button class="btn btn-primary" id="btn-run-smart-diag">Executar Diagnóstico</button>
            ${report ? `<button class="btn btn-success" id="btn-export-diag-pdf">Exportar Relatório PDF</button>` : ''}
          </div>
        </div>

        <div class="card">
          ${!report ? `
            <div class="empty-state">
              <h4>Diagnóstico Inteligente Pronto</h4>
              <p>Escolha uma impressora específica ou "Sistema Completo Windows" e clique em <strong>Executar Diagnóstico</strong>.</p>
            </div>
          ` : renderReportMarkup(report)}
        </div>
      </div>
    `;

    document.getElementById('diag-scope-select').onchange = (e) => { selectedScope = e.target.value; };
    document.getElementById('btn-run-smart-diag').onclick = async () => {
      const btn = document.getElementById('btn-run-smart-diag');
      btn.disabled = true;
      btn.textContent = 'A analisar sistema...';
      try {
        RI.state.lastDiagnosticReport = selectedScope
          ? await RI.invoke('diagnostics.runPrinter', { printerName: selectedScope })
          : await RI.invoke('diagnostics.runSystem');
        renderCenter(container, false);
      } catch (err) {
        RI.toast('Erro no Diagnóstico', err.message, 'error');
        btn.disabled = false;
        btn.textContent = 'Executar Diagnóstico';
      }
    };

    const btnPdf = document.getElementById('btn-export-diag-pdf');
    if (btnPdf) btnPdf.onclick = async () => {
      const res = await RI.invoke('reports.exportDiagnosticPdf', { printerName: selectedScope || null });
      RI.handleOpResult(res);
    };

    bindAutoFixButtons(async () => {
      RI.state.lastDiagnosticReport = selectedScope
        ? await RI.invoke('diagnostics.runPrinter', { printerName: selectedScope })
        : await RI.invoke('diagnostics.runSystem');
      renderCenter(container, false);
    });
  }

  // ==================== NETWORK SCANNER & CONNECTIVITY TOOLS ====================
  function renderNetwork(container, animate = true) {
    const found = RI.state.scanResults || [];

    container.innerHTML = `
      <div class="${animate ? 'view-enter' : ''}">
        <div class="page-header">
          <div>
            <h1 class="page-title">Rede, Scanner de Impressoras &amp; Conectividade</h1>
            <p class="page-subtitle">Descubra impressoras na rede local, detete por endereço IP, execute Ping ICMP e teste portas TCP (9100, 515, 631).</p>
          </div>
        </div>

        <!-- Automatic Local Network Scanner -->
        <div class="card" style="margin-bottom:20px">
          <div class="card-header">
            <h3 class="card-title">Scanner Automático de Impressoras na Rede Local</h3>
            <span class="tag tag-blue">Portas 9100 · 515 · 631</span>
          </div>
          <div style="display:flex;gap:10px;flex-wrap:wrap;align-items:flex-end;margin-bottom:14px">
            <div class="form-field" style="flex:1;min-width:240px">
              <label>Sub-rede (deixe vazio para deteção automática da rede local)</label>
              <input id="scan-subnet-input" class="form-control" placeholder="Automático (ou ex.: 192.168.1.0/24)" />
            </div>
            <button class="btn btn-primary" id="btn-start-net-scan">Iniciar Scanner de Rede</button>
          </div>

          <div id="scan-progress-wrap" style="display:none;margin-bottom:14px">
            <div style="display:flex;justify-content:space-between;font-size:12px;color:var(--text-secondary);margin-bottom:6px">
              <span id="scan-progress-text">A iniciar varrimento...</span>
            </div>
            <div class="progress-track"><div id="scan-progress-bar" class="progress-bar" style="width:4%"></div></div>
          </div>

          ${found.length === 0 ? `
            <div class="empty-state" style="padding:20px">
              <p style="margin:0">Inicie o scanner para detetar impressoras ativas na sua rede local.</p>
            </div>
          ` : `
            <div class="table-wrap">
              <table class="data-table">
                <thead><tr><th>Endereço IP</th><th>Hostname</th><th>Modelo / Banner</th><th>Portas Abertas</th><th>Latência</th><th>Estado Windows</th><th>Ação</th></tr></thead>
                <tbody>
                  ${found.map(d => `
                    <tr>
                      <td><code>${RI.escape(d.ipAddress)}</code></td>
                      <td>${RI.escape(d.hostname)}</td>
                      <td>
                        <strong>${RI.escape(d.detectedModel)}</strong>
                        <div style="font-size:11.5px;color:var(--text-muted)">${RI.escape(d.manufacturerHint)}</div>
                      </td>
                      <td>${(d.openPorts || []).map(pt => `<span class="tag tag-ok">${pt}</span>`).join(' ')}</td>
                      <td>${d.latencyMs} ms</td>
                      <td>${d.alreadyInstalled ? `<span class="tag tag-blue">Instalada: ${RI.escape(d.installedPrinterName)}</span>` : `<span class="tag">Nova na rede</span>`}</td>
                      <td>
                        <button class="btn btn-sm btn-primary" onclick="RIPrinters.openPortModal(null, null, '${RI.escape(d.ipAddress)}')">Criar Porta TCP/IP</button>
                      </td>
                    </tr>
                  `).join('')}
                </tbody>
              </table>
            </div>
          `}
        </div>

        <!-- 3 Targeted Tools: Detect by IP, ICMP Ping, TCP Port Tester -->
        <div class="three-col-grid">
          <!-- Detect by IP -->
          <div class="card">
            <div class="card-header"><h3 class="card-title">Deteção por IP</h3></div>
            <div class="form-field" style="margin-bottom:10px">
              <label>Endereço IP da Impressora</label>
              <input id="detect-ip-input" class="form-control" placeholder="Ex.: 192.168.1.100" />
            </div>
            <button class="btn btn-primary" style="width:100%" id="btn-detect-ip">Detetar Impressora</button>
            <div id="detect-ip-result" style="margin-top:12px">
              ${lastIpDetection ? renderIpDetectionCard(lastIpDetection) : ''}
            </div>
          </div>

          <!-- ICMP Ping -->
          <div class="card">
            <div class="card-header"><h3 class="card-title">Teste ICMP (Ping)</h3></div>
            <div class="form-field" style="margin-bottom:10px">
              <label>IP ou Hostname</label>
              <input id="ping-host-input" class="form-control" placeholder="Ex.: 192.168.1.100" />
            </div>
            <button class="btn btn-primary" style="width:100%" id="btn-run-ping">Executar Ping (4 pacotes)</button>
            <div id="ping-result" style="margin-top:12px">
              ${lastPingResult ? renderPingCard(lastPingResult) : ''}
            </div>
          </div>

          <!-- TCP Ports Tester -->
          <div class="card">
            <div class="card-header"><h3 class="card-title">Teste Portas TCP</h3></div>
            <div class="form-grid" style="margin-bottom:10px">
              <div class="form-field">
                <label>IP / Host</label>
                <input id="tcp-host-input" class="form-control" placeholder="192.168.1.100" />
              </div>
              <div class="form-field">
                <label>Porta Personalizada</label>
                <input id="tcp-port-input" type="number" class="form-control" value="9100" min="1" max="65535" />
              </div>
            </div>
            <div style="display:flex;gap:6px">
              <button class="btn btn-primary" style="flex:1" id="btn-test-tcp-standard">Testar 9100 / 515 / 631</button>
              <button class="btn" id="btn-test-tcp-single">Testar Porta</button>
            </div>
            <div id="tcp-result" style="margin-top:12px">
              ${lastTcpResults.length ? lastTcpResults.map(renderTcpRow).join('') : ''}
            </div>
          </div>
        </div>
      </div>
    `;

    document.getElementById('btn-start-net-scan').onclick = async () => {
      const btn = document.getElementById('btn-start-net-scan');
      const wrap = document.getElementById('scan-progress-wrap');
      const subnet = document.getElementById('scan-subnet-input').value.trim() || null;
      btn.disabled = true;
      btn.textContent = 'A pesquisar rede...';
      wrap.style.display = 'block';
      try {
        RI.state.scanResults = await RI.invoke('network.scan', { subnet });
        RI.toast('Scanner Concluído', `${RI.state.scanResults.length} impressora(s) de rede detetada(s).`, 'success');
        renderNetwork(container, false);
      } catch (err) {
        RI.toast('Erro no Scanner', err.message, 'error');
        btn.disabled = false;
        btn.textContent = 'Iniciar Scanner de Rede';
      }
    };

    document.getElementById('btn-detect-ip').onclick = async () => {
      const ip = document.getElementById('detect-ip-input').value.trim();
      if (!ip) return RI.toast('Validação', 'Introduza um endereço IP válido.', 'warning');
      const btn = document.getElementById('btn-detect-ip');
      btn.disabled = true;
      btn.textContent = 'A sondar IP...';
      try {
        lastIpDetection = await RI.invoke('network.detectByIp', { ipAddress: ip });
        document.getElementById('detect-ip-result').innerHTML = renderIpDetectionCard(lastIpDetection);
      } catch (err) {
        RI.toast('Erro', err.message, 'error');
      } finally {
        btn.disabled = false;
        btn.textContent = 'Detetar Impressora';
      }
    };

    document.getElementById('btn-run-ping').onclick = async () => {
      const target = document.getElementById('ping-host-input').value.trim();
      if (!target) return RI.toast('Validação', 'Introduza um IP ou hostname.', 'warning');
      const btn = document.getElementById('btn-run-ping');
      btn.disabled = true;
      btn.textContent = 'A enviar Ping...';
      try {
        lastPingResult = await RI.invoke('network.ping', { target, count: 4 });
        document.getElementById('ping-result').innerHTML = renderPingCard(lastPingResult);
      } finally {
        btn.disabled = false;
        btn.textContent = 'Executar Ping (4 pacotes)';
      }
    };

    document.getElementById('btn-test-tcp-standard').onclick = async () => {
      const host = document.getElementById('tcp-host-input').value.trim();
      if (!host) return RI.toast('Validação', 'Introduza o IP ou hostname.', 'warning');
      const out = document.getElementById('tcp-result');
      out.innerHTML = `<div style="font-size:12px;color:var(--text-muted)">A testar portas 9100, 515 e 631...</div>`;
      lastTcpResults = await Promise.all([9100, 515, 631].map(port => RI.invoke('network.testTcp', { host, port })));
      out.innerHTML = lastTcpResults.map(renderTcpRow).join('');
    };

    document.getElementById('btn-test-tcp-single').onclick = async () => {
      const host = document.getElementById('tcp-host-input').value.trim();
      const port = parseInt(document.getElementById('tcp-port-input').value, 10) || 9100;
      if (!host) return RI.toast('Validação', 'Introduza o IP ou hostname.', 'warning');
      const res = await RI.invoke('network.testTcp', { host, port });
      lastTcpResults = [res];
      document.getElementById('tcp-result').innerHTML = renderTcpRow(res);
    };
  }

  function renderIpDetectionCard(res) {
    if (!res.found || !res.device) {
      return `<div class="finding-card High" style="margin:0"><strong>Nenhum serviço de impressão detetado</strong><div style="font-size:12px;margin-top:4px">As portas 9100, 515 e 631 não responderam neste IP.</div></div>`;
    }
    const d = res.device;
    return `
      <div class="finding-card Low" style="margin:0">
        <strong>${RI.escape(d.detectedModel)}</strong>
        <div style="font-size:12px;color:var(--text-secondary);margin:4px 0">Host: ${RI.escape(d.hostname)} · Latência: ${d.latencyMs} ms</div>
        <div style="display:flex;gap:5px;flex-wrap:wrap;margin-bottom:8px">${(d.openPorts || []).map(pt => `<span class="tag tag-ok">TCP ${pt}</span>`).join(' ')}</div>
        <button class="btn btn-sm btn-primary" onclick="RIPrinters.openPortModal(null, null, '${RI.escape(d.ipAddress)}')">Criar Porta TCP/IP</button>
      </div>
    `;
  }

  function renderPingCard(p) {
    return `
      <div class="finding-card ${p.success ? 'Low' : 'High'}" style="margin:0">
        <strong>${p.success ? 'Ping bem-sucedido' : 'Sem resposta ICMP'}</strong>
        <div style="font-size:12px;margin-top:4px">${RI.escape(p.statusMessage)}</div>
        <div style="font-size:11.5px;color:var(--text-secondary);margin-top:6px">
          Enviados: ${p.sent} · Recebidos: ${p.received} · Perda: ${p.packetLossPercent}%
          ${p.success ? `<br/>Min: ${p.minLatencyMs} ms · Média: ${p.avgLatencyMs} ms · Máx: ${p.maxLatencyMs} ms ${p.ttl ? `· TTL: ${p.ttl}` : ''}` : ''}
        </div>
      </div>
    `;
  }

  function renderTcpRow(t) {
    return `
      <div style="display:flex;align-items:center;justify-content:space-between;padding:7px 10px;border-radius:8px;background:var(--bg-surface-2);border:1px solid var(--border-subtle);margin-bottom:6px;font-size:12.5px">
        <div><strong>TCP ${t.port}</strong> <span style="color:var(--text-muted)">(${RI.escape(t.serviceLabel)})</span></div>
        <span class="tag ${t.isOpen ? 'tag-ok' : 'tag-err'}">${t.isOpen ? `Aberta · ${t.latencyMs} ms` : 'Fechada'}</span>
      </div>
    `;
  }

  return {
    renderCenter,
    renderNetwork,
    renderReportMarkup,
    bindAutoFixButtons
  };
})();
