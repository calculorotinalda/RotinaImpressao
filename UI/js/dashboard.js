/* RotinaImpressao — Dashboard Module */
window.RIDashboard = (() => {
  function render(container, animate = true) {
    const s = RI.state.summary || {
      totalPrinters: 0, onlinePrinters: 0, offlinePrinters: 0, problemPrinters: 0,
      pendingJobs: 0, printingJobs: 0, blockedJobs: 0,
      spooler: { status: 'Desconhecido', isRunning: false, startType: '—' }
    };

    const q = RI.state.search.trim().toLowerCase();
    const printers = (RI.state.printers || []).filter(p => {
      if (!q) return true;
      return (p.name || '').toLowerCase().includes(q) ||
             (p.manufacturer || '').toLowerCase().includes(q) ||
             (p.model || '').toLowerCase().includes(q) ||
             (p.ipAddress || '').toLowerCase().includes(q) ||
             (p.portName || '').toLowerCase().includes(q) ||
             (p.driverName || '').toLowerCase().includes(q);
    });

    const activity = (RI.state.activity || []).slice(0, 18);

    container.innerHTML = `
      <div class="${animate ? 'view-enter' : ''}">
        <div class="page-header">
          <div>
            <h1 class="page-title">Dashboard Operacional</h1>
            <p class="page-subtitle">
              Computador <strong>${RI.escape(RI.state.machineName)}</strong> · Monitorização em tempo real do parque de impressoras Windows
            </p>
          </div>
          <div class="page-actions">
            <button class="btn" onclick="RI.navigate('network')">Scanner de Rede</button>
            <button class="btn" onclick="RI.navigate('reports')">Exportar Inventário</button>
            <button class="btn btn-primary" onclick="RI.navigate('diagnostics')">Diagnóstico Inteligente</button>
          </div>
        </div>

        <!-- 8 Required KPI Indicators -->
        <div class="kpi-grid">
          <div class="kpi-card" style="--kpi-accent: linear-gradient(135deg,#007bff,#00d2ff)">
            <div class="kpi-top"><span class="kpi-label">Total de Impressoras</span></div>
            <div class="kpi-value">${s.totalPrinters}</div>
            <div class="kpi-meta">Instaladas no Windows</div>
          </div>

          <div class="kpi-card" style="--kpi-accent: #10b981">
            <div class="kpi-top"><span class="kpi-label">Impressoras Online</span></div>
            <div class="kpi-value" style="color:var(--status-online)">${s.onlinePrinters}</div>
            <div class="kpi-meta">Prontas ou em impressão</div>
          </div>

          <div class="kpi-card" style="--kpi-accent: #ef4444">
            <div class="kpi-top"><span class="kpi-label">Impressoras Offline</span></div>
            <div class="kpi-value" style="color:var(--status-offline)">${s.offlinePrinters}</div>
            <div class="kpi-meta">Inativas ou sem ligação</div>
          </div>

          <div class="kpi-card" style="--kpi-accent: #f59e0b">
            <div class="kpi-top"><span class="kpi-label">Com Problemas</span></div>
            <div class="kpi-value" style="color:var(--status-warning)">${s.problemPrinters}</div>
            <div class="kpi-meta">Pausadas, alertas ou bloqueios</div>
          </div>

          <div class="kpi-card" style="--kpi-accent: #6366f1">
            <div class="kpi-top"><span class="kpi-label">Trabalhos Pendentes</span></div>
            <div class="kpi-value">${s.pendingJobs}</div>
            <div class="kpi-meta">Total em todas as filas</div>
          </div>

          <div class="kpi-card" style="--kpi-accent: #38bdf8">
            <div class="kpi-top"><span class="kpi-label">Em Impressão</span></div>
            <div class="kpi-value" style="color:var(--status-printing)">${s.printingJobs}</div>
            <div class="kpi-meta">A processar agora</div>
          </div>

          <div class="kpi-card" style="--kpi-accent: #f97316">
            <div class="kpi-top"><span class="kpi-label">Trabalhos Bloqueados</span></div>
            <div class="kpi-value" style="color:${s.blockedJobs > 0 ? 'var(--status-offline)' : 'var(--text-primary)'}">${s.blockedJobs}</div>
            <div class="kpi-meta">Retidos ou com erros</div>
          </div>

          <div class="kpi-card" style="--kpi-accent: ${s.spooler?.isRunning ? '#10b981' : '#ef4444'}">
            <div class="kpi-top"><span class="kpi-label">Print Spooler</span></div>
            <div class="kpi-value" style="font-size:20px;margin-top:4px;color:${s.spooler?.isRunning ? 'var(--status-online)' : 'var(--status-offline)'}">
              ${RI.escape(s.spooler?.status || '—')}
            </div>
            <div class="kpi-meta">Arranque: ${RI.escape(s.spooler?.startType || '—')}</div>
          </div>
        </div>

        <div class="dashboard-split">
          <!-- Installed Printers Fleet Table -->
          <div class="card">
            <div class="card-header">
              <h3 class="card-title">Impressoras Instaladas</h3>
              <div style="display:flex;gap:8px;align-items:center">
                <span class="tag"><span class="live-pulse"></span> ${printers.length} impressora(s)</span>
                <button class="btn btn-sm" onclick="RI.navigate('printers')">Ver Todas</button>
              </div>
            </div>

            ${printers.length === 0 ? `
              <div class="empty-state">
                <h4>Nenhuma impressora encontrada</h4>
                <p>Verifique o filtro de pesquisa ou o estado do serviço Print Spooler.</p>
              </div>
            ` : `
              <div class="table-wrap">
                <table class="data-table">
                  <thead>
                    <tr>
                      <th>Nome</th>
                      <th>Fabricante</th>
                      <th>Modelo</th>
                      <th>IP</th>
                      <th>Porta</th>
                      <th>Estado</th>
                      <th style="text-align:center">Fila</th>
                      <th>Ações</th>
                    </tr>
                  </thead>
                  <tbody>
                    ${printers.map(p => `
                      <tr class="clickable" onclick="RI.navigate('printer-detail', { printerName: '${RI.escape(p.name)}', tab: 'general' })">
                        <td>
                          <strong>${RI.escape(p.name)}</strong>
                          ${p.isDefault ? `<span class="tag tag-blue" style="margin-left:6px">Predefinida</span>` : ''}
                        </td>
                        <td>${RI.escape(p.manufacturer)}</td>
                        <td style="max-width:170px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap" title="${RI.escape(p.model)}">${RI.escape(p.model)}</td>
                        <td>${p.ipAddress ? `<code>${RI.escape(p.ipAddress)}</code>` : `<span style="color:var(--text-muted)">Local</span>`}</td>
                        <td><code>${RI.escape(p.portName)}</code></td>
                        <td>${RI.renderStatusPill(p.healthState, p.statusText)}</td>
                        <td style="text-align:center">
                          <span class="tag ${p.blockedJobCount > 0 ? 'tag-err' : p.jobCount > 0 ? 'tag-blue' : ''}">${p.jobCount}</span>
                        </td>
                        <td onclick="event.stopPropagation()">
                          <div style="display:flex;gap:5px">
                            ${p.isOffline ? `<button class="btn btn-sm btn-success" onclick="RIPrinters.quickSetOnline('${RI.escape(p.name)}')">Online</button>` : ''}
                            <button class="btn btn-sm" onclick="RI.navigate('printer-detail', { printerName: '${RI.escape(p.name)}', tab: 'general' })">Gerir</button>
                          </div>
                        </td>
                      </tr>
                    `).join('')}
                  </tbody>
                </table>
              </div>
            `}
          </div>

          <!-- Recent Activity -->
          <div class="card">
            <div class="card-header">
              <h3 class="card-title">Atividade Recente</h3>
              <button class="btn btn-sm" onclick="RI.navigate('settings')">Registos</button>
            </div>
            ${activity.length === 0 ? `
              <div class="empty-state"><p>Sem eventos registados nesta sessão.</p></div>
            ` : `
              <div class="activity-list">
                ${activity.map(a => `
                  <div class="activity-item">
                    <span class="activity-dot ${RI.escape(a.isAdminOperation ? 'Admin' : a.level)}"></span>
                    <div class="activity-body">
                      <div class="activity-title">${RI.escape(a.category)} · ${RI.escape(a.action)}</div>
                      <div class="activity-msg">${RI.escape(a.message)}</div>
                      <div class="activity-time">${RI.formatDate(a.timestampUtc)}</div>
                    </div>
                  </div>
                `).join('')}
              </div>
            `}
          </div>
        </div>
      </div>
    `;
  }

  return { render };
})();
