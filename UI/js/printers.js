/* RotinaImpressao — Printers Fleet, Individual Printer Management (7 Tabs + 9 Quick Actions), Ports & Drivers */
window.RIPrinters = (() => {
  let currentDetail = null;
  let currentPrinterDiag = null;
  let currentConnResult = null;

  function renderList(container, animate = true) {
    const q = RI.state.search.trim().toLowerCase();
    const filter = RI.state.printerFilter || 'all';

    const list = (RI.state.printers || []).filter(p => {
      if (filter === 'online' && !(p.healthState === 'Online' || p.healthState === 'Printing')) return false;
      if (filter === 'offline' && !p.isOffline) return false;
      if (filter === 'paused' && !p.isPaused) return false;
      if (filter === 'problems' && !(p.healthState === 'Warning' || p.isPaused || p.blockedJobCount > 0 || p.detectedErrorState !== 'Nenhum')) return false;
      if (!q) return true;
      return (p.name || '').toLowerCase().includes(q) ||
             (p.manufacturer || '').toLowerCase().includes(q) ||
             (p.model || '').toLowerCase().includes(q) ||
             (p.ipAddress || '').toLowerCase().includes(q) ||
             (p.portName || '').toLowerCase().includes(q) ||
             (p.driverName || '').toLowerCase().includes(q);
    });

    container.innerHTML = `
      <div class="${animate ? 'view-enter' : ''}">
        <div class="page-header">
          <div>
            <h1 class="page-title">Gestão de Impressoras</h1>
            <p class="page-subtitle">Selecione qualquer impressora para abrir o painel detalhado com 7 separadores e ações rápidas.</p>
          </div>
          <div class="page-actions">
            <button class="btn" onclick="RI.navigate('ports')">Gerir Portas &amp; Drivers</button>
            <button class="btn btn-primary" onclick="RI.refreshSnapshot(true)">Atualizar Lista</button>
          </div>
        </div>

        <div class="card">
          <div class="card-header">
            <div class="filter-bar">
              <button class="chip ${filter === 'all' ? 'active' : ''}" onclick="RIPrinters.setFilter('all')">Todas (${RI.state.printers.length})</button>
              <button class="chip ${filter === 'online' ? 'active' : ''}" onclick="RIPrinters.setFilter('online')">Online (${RI.state.printers.filter(p => p.healthState === 'Online' || p.healthState === 'Printing').length})</button>
              <button class="chip ${filter === 'offline' ? 'active' : ''}" onclick="RIPrinters.setFilter('offline')">Offline (${RI.state.printers.filter(p => p.isOffline).length})</button>
              <button class="chip ${filter === 'paused' ? 'active' : ''}" onclick="RIPrinters.setFilter('paused')">Pausadas (${RI.state.printers.filter(p => p.isPaused).length})</button>
              <button class="chip ${filter === 'problems' ? 'active' : ''}" onclick="RIPrinters.setFilter('problems')">Atenção (${RI.state.printers.filter(p => p.healthState === 'Warning' || p.isPaused || p.blockedJobCount > 0).length})</button>
            </div>
          </div>

          ${list.length === 0 ? `
            <div class="empty-state">
              <h4>Nenhuma impressora corresponde ao filtro</h4>
              <p>Limpe a pesquisa ou altere o filtro de estado.</p>
            </div>
          ` : `
            <div class="table-wrap">
              <table class="data-table">
                <thead>
                  <tr>
                    <th>Impressora</th>
                    <th>Fabricante / Modelo</th>
                    <th>IP / Porta</th>
                    <th>Controlador</th>
                    <th>Estado</th>
                    <th style="text-align:center">Pendentes</th>
                    <th>Ações Rápidas</th>
                  </tr>
                </thead>
                <tbody>
                  ${list.map(p => `
                    <tr class="clickable" onclick="RI.navigate('printer-detail', { printerName: '${RI.escape(p.name)}', tab: 'general' })">
                      <td>
                        <strong>${RI.escape(p.name)}</strong>
                        ${p.isDefault ? `<span class="tag tag-blue" style="margin-left:6px">Predefinida</span>` : ''}
                        ${p.isShared ? `<span class="tag" style="margin-left:4px">Partilhada</span>` : ''}
                      </td>
                      <td>
                        <div>${RI.escape(p.manufacturer)}</div>
                        <div style="font-size:11.5px;color:var(--text-muted)">${RI.escape(p.model)}</div>
                      </td>
                      <td>
                        <div><code>${RI.escape(p.portName)}</code></div>
                        ${p.ipAddress ? `<div style="font-size:11.5px;color:var(--accent-electric);margin-top:2px">${RI.escape(p.ipAddress)}</div>` : ''}
                      </td>
                      <td style="font-size:12px;max-width:200px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap" title="${RI.escape(p.driverName)}">${RI.escape(p.driverName)}</td>
                      <td>${RI.renderStatusPill(p.healthState, p.statusText)}</td>
                      <td style="text-align:center"><span class="tag ${p.blockedJobCount > 0 ? 'tag-err' : ''}">${p.jobCount}</span></td>
                      <td onclick="event.stopPropagation()">
                        <div style="display:flex;gap:5px;flex-wrap:wrap">
                          <button class="btn btn-sm btn-primary" onclick="RI.navigate('printer-detail', { printerName: '${RI.escape(p.name)}', tab: 'general' })">Detalhes</button>
                          <button class="btn btn-sm" onclick="RIPrinters.quickPrintTest('${RI.escape(p.name)}')">Teste</button>
                          ${!p.isDefault ? `<button class="btn btn-sm" onclick="RIPrinters.quickSetDefault('${RI.escape(p.name)}')">Predefinir</button>` : ''}
                        </div>
                      </td>
                    </tr>
                  `).join('')}
                </tbody>
              </table>
            </div>
          `}
        </div>
      </div>
    `;
  }

  function setFilter(f) {
    RI.state.printerFilter = f;
    renderList(document.getElementById('view-container'), false);
  }

  async function quickSetOnline(name) {
    const res = await RI.invoke('printers.bringOutOfOffline', { printerName: name });
    RI.handleOpResult(res, () => RI.refreshSnapshot());
  }

  async function quickSetDefault(name) {
    const res = await RI.invoke('printers.setDefault', { printerName: name });
    RI.handleOpResult(res, () => RI.refreshSnapshot());
  }

  async function quickPrintTest(name) {
    const res = await RI.invoke('printers.printTestPage', { printerName: name });
    RI.handleOpResult(res, () => RI.refreshSnapshot());
  }

  // ==================== INDIVIDUAL PRINTER DETAIL (7 TABS + 9 QUICK ACTIONS) ====================
  async function renderDetail(container, printerName, tab = 'general', animate = true) {
    if (!printerName) {
      RI.navigate('printers');
      return;
    }

    container.innerHTML = `<div class="empty-state"><h4>A carregar detalhes de ${RI.escape(printerName)}...</h4></div>`;
    try {
      currentDetail = await RI.invoke('printers.details', { printerName });
      if (!currentDetail || !currentDetail.printer) {
        RI.toast('Impressora não encontrada', `A impressora '${printerName}' não está disponível.`, 'error');
        RI.navigate('printers');
        return;
      }
      if (currentPrinterDiag && currentPrinterDiag.printerName !== printerName) currentPrinterDiag = null;
      if (currentConnResult && currentConnResult.printerName !== printerName) currentConnResult = null;
      paintDetail(container, tab, animate);
    } catch (err) {
      container.innerHTML = `<div class="card"><h3>Erro</h3><p>${RI.escape(err.message)}</p></div>`;
    }
  }

  async function reloadDetail() {
    if (!RI.state.selectedPrinter) return;
    await renderDetail(document.getElementById('view-container'), RI.state.selectedPrinter, RI.state.selectedPrinterTab, false);
  }

  function switchTab(tab) {
    RI.state.selectedPrinterTab = tab;
    paintDetail(document.getElementById('view-container'), tab, false);
  }

  function paintDetail(container, tab, animate) {
    const d = currentDetail;
    const p = d.printer;
    const tabs = [
      { id: 'general', label: '1. Geral' },
      { id: 'status', label: '2. Estado' },
      { id: 'queues', label: `3. Filas de Impressão (${(d.jobs || []).length})` },
      { id: 'ports', label: '4. Portas' },
      { id: 'drivers', label: '5. Controladores' },
      { id: 'diagnostics', label: '6. Diagnóstico' },
      { id: 'history', label: `7. Histórico (${(d.history || []).length})` }
    ];

    container.innerHTML = `
      <div class="${animate ? 'view-enter' : ''}">
        <div class="page-header">
          <div>
            <div style="display:flex;align-items:center;gap:10px;margin-bottom:6px">
              <button class="btn btn-sm" onclick="RI.navigate('printers')">← Voltar</button>
              ${RI.renderStatusPill(p.healthState, p.statusText)}
              ${p.isDefault ? `<span class="tag tag-blue">Impressora Predefinida</span>` : ''}
            </div>
            <h1 class="page-title">${RI.escape(p.name)}</h1>
            <p class="page-subtitle">${RI.escape(p.manufacturer)} · ${RI.escape(p.model)} · Porta <code>${RI.escape(p.portName)}</code> ${p.ipAddress ? `· IP <code>${RI.escape(p.ipAddress)}</code>` : ''}</p>
          </div>
          <div class="page-actions">
            <button class="btn btn-sm" onclick="RIPrinters.reloadDetail()">Atualizar</button>
          </div>
        </div>

        <!-- 9 Required Quick Action Buttons -->
        <div class="quick-actions-grid">
          <button class="btn btn-sm btn-success" id="qa-online">Colocar Online</button>
          <button class="btn btn-sm btn-primary" id="qa-default" ${p.isDefault ? 'disabled' : ''}>Definir como Predefinida</button>
          <button class="btn btn-sm" id="qa-open-queue">Abrir Fila</button>
          <button class="btn btn-sm btn-danger" id="qa-clear-queue">Limpar Fila</button>
          <button class="btn btn-sm" id="qa-test-page">Imprimir Página de Teste</button>
          <button class="btn btn-sm" id="qa-test-conn">Testar Conectividade</button>
          <button class="btn btn-sm" id="qa-change-port">Alterar Porta</button>
          <button class="btn btn-sm btn-primary" id="qa-diagnose">Diagnosticar</button>
          <button class="btn btn-sm btn-warning" id="qa-restart-spooler">Reiniciar Spooler</button>
        </div>

        <!-- 7 Tabs -->
        <div class="tabs-bar">
          ${tabs.map(t => `<button class="tab-btn ${tab === t.id ? 'active' : ''}" onclick="RIPrinters.switchTab('${t.id}')">${t.label}</button>`).join('')}
        </div>

        <div id="printer-tab-content">
          ${renderDetailTab(tab, d)}
        </div>
      </div>
    `;

    bindDetailQuickActions(p, d);
    bindTabActions(tab, d);
  }

  function renderDetailTab(tab, d) {
    const p = d.printer;
    const adv = d.advanced || {};
    const jobs = d.jobs || [];
    const port = d.port;
    const driver = d.driver;
    const history = d.history || [];

    if (tab === 'general') {
      return `
        <div class="two-col-grid">
          <div class="card">
            <div class="card-header"><h3 class="card-title">Identificação &amp; Propriedades</h3></div>
            <div class="specs-grid">
              <div class="spec-box"><div class="spec-label">Fabricante</div><div class="spec-val">${RI.escape(p.manufacturer)}</div></div>
              <div class="spec-box"><div class="spec-label">Modelo</div><div class="spec-val">${RI.escape(p.model)}</div></div>
              <div class="spec-box"><div class="spec-label">Controlador</div><div class="spec-val">${RI.escape(p.driverName)}</div></div>
              <div class="spec-box"><div class="spec-label">Porta / IP</div><div class="spec-val"><code>${RI.escape(p.portName)}</code> ${p.ipAddress ? `(${RI.escape(p.ipAddress)})` : ''}</div></div>
              <div class="spec-box"><div class="spec-label">Resolução</div><div class="spec-val">${adv.horizontalResolutionDpi ? `${adv.horizontalResolutionDpi} × ${adv.verticalResolutionDpi} DPI` : 'Padrão do Driver'}</div></div>
              <div class="spec-box"><div class="spec-label">Capacidades</div><div class="spec-val">${adv.supportsColor ? 'Cores' : 'Monocromática'} · ${adv.supportsDuplex ? 'Duplex (Frente/Verso)' : 'Simplex'}</div></div>
              <div class="spec-box"><div class="spec-label">Processador / Tipo</div><div class="spec-val">${RI.escape(adv.printProcessor || '—')} · ${RI.escape(adv.dataType || 'RAW')}</div></div>
              <div class="spec-box"><div class="spec-label">Partilha de Rede</div><div class="spec-val">${p.isShared ? `Sim (${RI.escape(p.shareName)})` : 'Não partilhada'}</div></div>
            </div>
            ${(adv.supportedPaperSizes || []).length ? `
              <div style="margin-top:14px">
                <div class="spec-label" style="margin-bottom:6px">Formatos de Papel Suportados</div>
                <div style="display:flex;gap:6px;flex-wrap:wrap">${adv.supportedPaperSizes.map(s => `<span class="tag">${RI.escape(s)}</span>`).join('')}</div>
              </div>` : ''}
          </div>

          <div class="card">
            <div class="card-header"><h3 class="card-title">Propriedades Avançadas &amp; Metadados</h3></div>
            <div class="specs-grid" style="margin-bottom:14px">
              <div class="spec-box"><div class="spec-label">Spooling</div><div class="spec-val">${adv.spoolEnabled ? 'Ativo' : 'Impressão Direta'}</div></div>
              <div class="spec-box"><div class="spec-label">Bidirecional</div><div class="spec-val">${adv.enableBidi ? 'Ativo' : 'Desativado'}</div></div>
              <div class="spec-box"><div class="spec-label">Manter Documentos</div><div class="spec-val">${adv.keepPrintedDocuments ? 'Sim' : 'Não'}</div></div>
              <div class="spec-box"><div class="spec-label">Prioridade</div><div class="spec-val">${adv.priority || 1}</div></div>
            </div>
            <div class="form-field" style="margin-bottom:10px">
              <label>Localização Física</label>
              <input id="edit-printer-location" class="form-control" value="${RI.escape(p.location || '')}" placeholder="Ex.: Piso 2 - Contabilidade" />
            </div>
            <div class="form-field" style="margin-bottom:12px">
              <label>Comentário / Notas Técnicas</label>
              <input id="edit-printer-comment" class="form-control" value="${RI.escape(p.comment || '')}" placeholder="Notas de manutenção ou série..." />
            </div>
            <button class="btn btn-primary btn-sm" id="btn-save-printer-meta">Guardar Localização e Comentário</button>
          </div>
        </div>
      `;
    }

    if (tab === 'status') {
      return `
        <div class="card">
          <div class="card-header">
            <h3 class="card-title">Estado Operacional em Tempo Real</h3>
            <div style="display:flex;gap:8px">
              <button class="btn btn-sm btn-success" id="tab-bring-online">Retirar de Offline</button>
              ${p.isPaused
                ? `<button class="btn btn-sm btn-primary" id="tab-resume">Retomar Fila</button>`
                : `<button class="btn btn-sm btn-warning" id="tab-pause">Pausar Fila</button>`}
            </div>
          </div>
          <div class="specs-grid">
            <div class="spec-box"><div class="spec-label">Estado Atual</div><div class="spec-val">${RI.renderStatusPill(p.healthState, p.statusText)}</div></div>
            <div class="spec-box"><div class="spec-label">Estado Estendido Windows</div><div class="spec-val">${RI.escape(p.extendedPrinterStatus || 'Normal')}</div></div>
            <div class="spec-box"><div class="spec-label">Erro Detetado</div><div class="spec-val">${RI.escape(p.detectedErrorState)}</div></div>
            <div class="spec-box"><div class="spec-label">Modo Offline</div><div class="spec-val">${p.isOffline ? 'Ativo (Offline)' : 'Não (Online)'}</div></div>
            <div class="spec-box"><div class="spec-label">Fila Pausada</div><div class="spec-val">${p.isPaused ? 'Sim' : 'Não'}</div></div>
            <div class="spec-box"><div class="spec-label">Trabalhos na Fila</div><div class="spec-val">${p.jobCount} total · ${p.blockedJobCount} bloqueado(s)</div></div>
            <div class="spec-box" style="grid-column:1/-1"><div class="spec-label">Atributos do Spooler</div><div class="spec-val">${RI.escape(adv.attributesSummary || '—')}</div></div>
          </div>
          ${currentConnResult ? `
            <div style="margin-top:16px" class="finding-card ${currentConnResult.overallReachable ? 'Low' : 'High'}">
              <strong>Último Teste de Conectividade (${RI.formatDate(currentConnResult.testedAtUtc)})</strong>
              <div style="margin-top:4px;font-size:13px">${RI.escape(currentConnResult.summary)}</div>
              ${currentConnResult.tcpPorts?.length ? `
                <div style="display:flex;gap:8px;flex-wrap:wrap;margin-top:8px">
                  ${currentConnResult.tcpPorts.map(t => `<span class="tag ${t.isOpen ? 'tag-ok' : 'tag-err'}">TCP ${t.port} (${RI.escape(t.serviceLabel)}): ${t.isOpen ? `${t.latencyMs} ms` : 'Fechada'}</span>`).join('')}
                </div>` : ''}
            </div>
          ` : ''}
        </div>
      `;
    }

    if (tab === 'queues') {
      return `
        <div class="card">
          <div class="card-header">
            <h3 class="card-title">Fila de Impressão — ${RI.escape(p.name)}</h3>
            <div style="display:flex;gap:8px">
              <button class="btn btn-sm" onclick="RIPrinters.reloadDetail()">Atualizar</button>
              ${jobs.some(j => j.isBlocked || j.hasError) ? `<button class="btn btn-sm btn-warning" id="tab-clear-blocked">Limpar Bloqueados</button>` : ''}
              <button class="btn btn-sm btn-danger" id="tab-clear-all-jobs">Limpar Toda a Fila</button>
            </div>
          </div>
          ${jobs.length === 0 ? `<div class="empty-state"><h4>Fila vazia</h4><p>Não existem trabalhos pendentes nesta impressora.</p></div>` : `
            <div class="table-wrap">
              <table class="data-table">
                <thead><tr><th>ID</th><th>Documento</th><th>Utilizador</th><th>Estado</th><th>Submetido</th><th>Páginas</th><th>Ações</th></tr></thead>
                <tbody>
                  ${jobs.map(j => `
                    <tr>
                      <td><code>#${j.jobId}</code></td>
                      <td><strong>${RI.escape(j.documentName)}</strong>${j.problemReason ? `<div style="font-size:11.5px;color:var(--status-warning)">⚠ ${RI.escape(j.problemReason)}</div>` : ''}</td>
                      <td>${RI.escape(j.owner)}</td>
                      <td><span class="tag ${j.hasError ? 'tag-err' : j.isBlocked ? 'tag-admin' : 'tag-blue'}">${RI.escape(j.statusText)}</span></td>
                      <td style="font-size:12px">${RI.formatDate(j.submittedAt)}</td>
                      <td>${j.totalPages || '—'}</td>
                      <td>
                        <button class="btn btn-sm" onclick='RI.inspectJob(${JSON.stringify(j).replace(/'/g, "&#39;")})'>Detalhes</button>
                        <button class="btn btn-sm btn-danger" onclick="RI.deleteJobConfirm('${RI.escape(p.name)}', ${j.jobId}, '${RI.escape(j.documentName)}')">Eliminar</button>
                      </td>
                    </tr>
                  `).join('')}
                </tbody>
              </table>
            </div>
          `}
        </div>
      `;
    }

    if (tab === 'ports') {
      return `
        <div class="two-col-grid">
          <div class="card">
            <div class="card-header">
              <h3 class="card-title">Porta Atual</h3>
              ${port?.isTcpIp ? `<button class="btn btn-sm" id="tab-edit-port">Editar Porta TCP/IP</button>` : ''}
            </div>
            <div class="specs-grid">
              <div class="spec-box"><div class="spec-label">Nome da Porta</div><div class="spec-val"><code>${RI.escape(p.portName)}</code></div></div>
              <div class="spec-box"><div class="spec-label">Tipo</div><div class="spec-val">${RI.escape(port?.portType || 'Sistema')}</div></div>
              <div class="spec-box"><div class="spec-label">Endereço IP / Host</div><div class="spec-val">${RI.escape(port?.hostAddress || p.ipAddress || 'Não aplicável')}</div></div>
              <div class="spec-box"><div class="spec-label">Porta TCP / Protocolo</div><div class="spec-val">${port?.isTcpIp ? `${port.portNumber} (${port.protocol})` : '—'}</div></div>
              <div class="spec-box"><div class="spec-label">SNMP Ativado</div><div class="spec-val">${port?.isTcpIp ? (port.snmpEnabled ? 'Sim (atenção a falsos offline)' : 'Não') : '—'}</div></div>
              <div class="spec-box"><div class="spec-label">Fila LPR</div><div class="spec-val">${RI.escape(port?.queueName || '—')}</div></div>
            </div>
            ${port?.configurationWarnings?.length ? `
              <div class="finding-card Medium" style="margin-top:14px;margin-bottom:0">
                <strong>Alertas de Configuração:</strong>
                <ul style="margin:6px 0 0 18px;font-size:12.5px">${port.configurationWarnings.map(w => `<li>${RI.escape(w)}</li>`).join('')}</ul>
              </div>` : ''}
          </div>

          <div class="card">
            <div class="card-header"><h3 class="card-title">Alterar Porta da Impressora</h3></div>
            <p style="font-size:13px;color:var(--text-secondary)">Selecione outra porta instalada no Windows para associar a <strong>${RI.escape(p.name)}</strong>.</p>
            <div class="form-field" style="margin-bottom:12px">
              <label>Nova Porta de Impressão</label>
              <select id="select-new-port" class="form-control">
                ${(d.availablePorts || []).map(ap => `<option value="${RI.escape(ap.name)}" ${ap.name === p.portName ? 'selected' : ''}>${RI.escape(ap.name)} — ${RI.escape(ap.portType)} ${ap.hostAddress ? `(${RI.escape(ap.hostAddress)}:${ap.portNumber})` : ''}</option>`).join('')}
              </select>
            </div>
            <div style="display:flex;gap:8px;flex-wrap:wrap">
              <button class="btn btn-primary" id="btn-apply-new-port">Aplicar Nova Porta</button>
              <button class="btn" id="btn-new-tcp-port-inline">+ Criar Nova Porta TCP/IP</button>
            </div>
          </div>
        </div>
      `;
    }

    if (tab === 'drivers') {
      return `
        <div class="card">
          <div class="card-header">
            <h3 class="card-title">Controlador Instalado</h3>
            ${driver ? `<span class="tag ${driver.isPotentiallyProblematic ? 'tag-admin' : 'tag-ok'}">${driver.isPotentiallyProblematic ? 'Verificar Alertas' : 'Controlador Saudável'}</span>` : ''}
          </div>
          ${!driver ? `<p style="color:var(--text-secondary)">Controlador: <strong>${RI.escape(p.driverName)}</strong> (detalhes WMI adicionais indisponíveis).</p>` : `
            <div class="specs-grid">
              <div class="spec-box"><div class="spec-label">Nome</div><div class="spec-val">${RI.escape(driver.name)}</div></div>
              <div class="spec-box"><div class="spec-label">Arquitetura / Versão</div><div class="spec-val">${RI.escape(driver.version)} · ${RI.escape(driver.environment)}</div></div>
              <div class="spec-box"><div class="spec-label">Fabricante</div><div class="spec-val">${RI.escape(driver.manufacturer)}</div></div>
              <div class="spec-box"><div class="spec-label">Integridade do Ficheiro</div><div class="spec-val">${driver.driverFileExists ? 'Ficheiro presente no disco' : 'Ficheiro EM FALTA'}</div></div>
              <div class="spec-box" style="grid-column:1/-1"><div class="spec-label">Caminho do Driver</div><div class="spec-val selectable" style="font-size:12px"><code>${RI.escape(driver.driverPath || '—')}</code></div></div>
              <div class="spec-box" style="grid-column:1/-1"><div class="spec-label">Utilizado pelas Impressoras</div><div class="spec-val">${(driver.usedByPrinters || []).map(x => `<span class="tag">${RI.escape(x)}</span>`).join(' ') || '—'}</div></div>
            </div>
            ${driver.issues?.length ? `
              <div class="finding-card Medium" style="margin-top:14px;margin-bottom:0">
                <strong>Observações do Controlador:</strong>
                <ul style="margin:6px 0 0 18px;font-size:12.5px">${driver.issues.map(i => `<li>${RI.escape(i)}</li>`).join('')}</ul>
              </div>` : ''}
          `}
        </div>
      `;
    }

    if (tab === 'diagnostics') {
      return `
        <div class="card">
          <div class="card-header">
            <h3 class="card-title">Diagnóstico Inteligente — ${RI.escape(p.name)}</h3>
            <div style="display:flex;gap:8px">
              <button class="btn btn-primary btn-sm" id="btn-run-printer-diag">Executar Diagnóstico Completo</button>
              ${currentPrinterDiag ? `<button class="btn btn-sm" id="btn-export-printer-pdf">Exportar PDF</button>` : ''}
            </div>
          </div>
          ${!currentPrinterDiag ? `
            <div class="empty-state">
              <h4>Pronto para diagnosticar ${RI.escape(p.name)}</h4>
              <p>Clique em "Executar Diagnóstico Completo" para validar Spooler, estado, porta, Ping ICMP, portas TCP, fila e controlador.</p>
            </div>
          ` : window.RIDiagnostics.renderReportMarkup(currentPrinterDiag)}
        </div>
      `;
    }

    // tab === 'history'
    return `
      <div class="card">
        <div class="card-header"><h3 class="card-title">Histórico de Operações — ${RI.escape(p.name)}</h3></div>
        ${history.length === 0 ? `<div class="empty-state"><h4>Sem registos para esta impressora</h4><p>As ações executadas nesta impressora serão registadas aqui.</p></div>` : `
          <div class="table-wrap">
            <table class="data-table">
              <thead><tr><th>Data/Hora</th><th>Nível</th><th>Ação</th><th>Detalhes</th><th>Utilizador</th></tr></thead>
              <tbody>
                ${history.map(h => `
                  <tr>
                    <td style="white-space:nowrap;font-size:12px">${RI.formatDate(h.timestampUtc)}</td>
                    <td><span class="tag ${h.level === 'Error' ? 'tag-err' : h.level === 'Success' ? 'tag-ok' : ''}">${RI.escape(h.level)}</span></td>
                    <td><strong>${RI.escape(h.action)}</strong></td>
                    <td>${RI.escape(h.message)}</td>
                    <td style="font-size:12px">${RI.escape(h.userName)}</td>
                  </tr>
                `).join('')}
              </tbody>
            </table>
          </div>
        `}
      </div>
    `;
  }

  function bindDetailQuickActions(p, d) {
    document.getElementById('qa-online').onclick = async () => {
      const res = await RI.invoke('printers.bringOutOfOffline', { printerName: p.name });
      RI.handleOpResult(res, () => { RI.refreshSnapshot(); reloadDetail(); });
    };
    document.getElementById('qa-default').onclick = async () => {
      const res = await RI.invoke('printers.setDefault', { printerName: p.name });
      RI.handleOpResult(res, () => { RI.refreshSnapshot(); reloadDetail(); });
    };
    document.getElementById('qa-open-queue').onclick = async () => {
      const res = await RI.invoke('printers.openQueue', { printerName: p.name });
      RI.handleOpResult(res);
    };
    document.getElementById('qa-clear-queue').onclick = () => RI.confirmAction({
      title: 'Limpar Fila de Impressão',
      message: `Eliminar todos os trabalhos pendentes da fila de "${p.name}"?`,
      confirmLabel: 'Limpar Fila',
      onConfirm: async () => {
        const res = await RI.invoke('queues.clearQueue', { printerName: p.name });
        RI.handleOpResult(res, () => { RI.refreshSnapshot(); reloadDetail(); });
      }
    });
    document.getElementById('qa-test-page').onclick = async () => {
      const res = await RI.invoke('printers.printTestPage', { printerName: p.name });
      RI.handleOpResult(res, () => { RI.refreshSnapshot(); reloadDetail(); });
    };
    document.getElementById('qa-test-conn').onclick = async () => {
      RI.toast('Conectividade', `A testar ligação à porta de ${p.name}...`, 'info');
      currentConnResult = await RI.invoke('network.testPrinter', { printerName: p.name });
      RI.toast(currentConnResult.overallReachable ? 'Ligação OK' : 'Sem Comunicação', currentConnResult.summary, currentConnResult.overallReachable ? 'success' : 'warning');
      switchTab('status');
    };
    document.getElementById('qa-change-port').onclick = () => switchTab('ports');
    document.getElementById('qa-diagnose').onclick = async () => {
      switchTab('diagnostics');
      RI.toast('Diagnóstico', `A executar diagnóstico inteligente em ${p.name}...`, 'info');
      currentPrinterDiag = await RI.invoke('diagnostics.runPrinter', { printerName: p.name });
      paintDetail(document.getElementById('view-container'), 'diagnostics', false);
    };
    document.getElementById('qa-restart-spooler').onclick = () => RI.confirmAction({
      title: 'Reiniciar Print Spooler',
      message: 'Reiniciar o serviço Windows Print Spooler agora?',
      confirmLabel: 'Reiniciar',
      danger: false,
      onConfirm: async () => {
        const res = await RI.invoke('spooler.restart');
        RI.handleOpResult(res, () => { RI.refreshSnapshot(); reloadDetail(); });
      }
    });
  }

  function bindTabActions(tab, d) {
    const p = d.printer;
    if (tab === 'general') {
      const saveMeta = document.getElementById('btn-save-printer-meta');
      if (saveMeta) saveMeta.onclick = async () => {
        const res = await RI.invoke('printers.updateMetadata', {
          printerName: p.name,
          location: document.getElementById('edit-printer-location').value,
          comment: document.getElementById('edit-printer-comment').value
        });
        RI.handleOpResult(res, () => reloadDetail());
      };
    } else if (tab === 'status') {
      const bOn = document.getElementById('tab-bring-online');
      if (bOn) bOn.onclick = async () => {
        const res = await RI.invoke('printers.bringOutOfOffline', { printerName: p.name });
        RI.handleOpResult(res, () => reloadDetail());
      };
      const bP = document.getElementById('tab-pause');
      if (bP) bP.onclick = async () => {
        const res = await RI.invoke('printers.pause', { printerName: p.name });
        RI.handleOpResult(res, () => reloadDetail());
      };
      const bR = document.getElementById('tab-resume');
      if (bR) bR.onclick = async () => {
        const res = await RI.invoke('printers.resume', { printerName: p.name });
        RI.handleOpResult(res, () => reloadDetail());
      };
    } else if (tab === 'queues') {
      const bBlk = document.getElementById('tab-clear-blocked');
      if (bBlk) bBlk.onclick = () => RI.confirmAction({
        title: 'Limpar trabalhos bloqueados',
        message: `Eliminar os trabalhos bloqueados ou com erro de "${p.name}"?`,
        confirmLabel: 'Eliminar Bloqueados',
        onConfirm: async () => {
          const res = await RI.invoke('queues.clearBlocked', { printerName: p.name });
          RI.handleOpResult(res, () => { RI.refreshSnapshot(); reloadDetail(); });
        }
      });
      const bAll = document.getElementById('tab-clear-all-jobs');
      if (bAll) bAll.onclick = () => RI.confirmAction({
        title: 'Limpar fila',
        message: `Eliminar todos os trabalhos de "${p.name}"?`,
        confirmLabel: 'Limpar Fila',
        onConfirm: async () => {
          const res = await RI.invoke('queues.clearQueue', { printerName: p.name });
          RI.handleOpResult(res, () => { RI.refreshSnapshot(); reloadDetail(); });
        }
      });
    } else if (tab === 'ports') {
      const bApply = document.getElementById('btn-apply-new-port');
      if (bApply) bApply.onclick = async () => {
        const newPortName = document.getElementById('select-new-port').value;
        const res = await RI.invoke('printers.changePort', { printerName: p.name, newPortName });
        RI.handleOpResult(res, () => { RI.refreshSnapshot(); reloadDetail(); });
      };
      const bEdit = document.getElementById('tab-edit-port');
      if (bEdit && d.port) bEdit.onclick = () => openPortModal(d.port, () => reloadDetail());
      const bNew = document.getElementById('btn-new-tcp-port-inline');
      if (bNew) bNew.onclick = () => openPortModal(null, () => reloadDetail());
    } else if (tab === 'diagnostics') {
      const bRun = document.getElementById('btn-run-printer-diag');
      if (bRun) bRun.onclick = async () => {
        bRun.disabled = true;
        bRun.textContent = 'A diagnosticar...';
        currentPrinterDiag = await RI.invoke('diagnostics.runPrinter', { printerName: p.name });
        paintDetail(document.getElementById('view-container'), 'diagnostics', false);
      };
      const bPdf = document.getElementById('btn-export-printer-pdf');
      if (bPdf) bPdf.onclick = async () => {
        const res = await RI.invoke('reports.exportDiagnosticPdf', { printerName: p.name });
        RI.handleOpResult(res);
      };
      window.RIDiagnostics.bindAutoFixButtons(() => reloadDetail());
    }
  }

  // ==================== PORTS & DRIVERS MODULE ====================
  async function renderPortsAndDrivers(container, animate = true) {
    container.innerHTML = `<div class="empty-state"><h4>A carregar portas de impressão e controladores...</h4></div>`;
    const [ports, drivers] = await Promise.all([
      RI.invoke('ports.list'),
      RI.invoke('drivers.list')
    ]);
    RI.state.ports = ports || [];
    RI.state.drivers = drivers || [];

    const q = RI.state.search.trim().toLowerCase();
    const fPorts = RI.state.ports.filter(p => !q || (p.name + p.hostAddress + p.portType).toLowerCase().includes(q));
    const fDrivers = RI.state.drivers.filter(d => !q || (d.name + d.manufacturer + d.version).toLowerCase().includes(q));

    container.innerHTML = `
      <div class="${animate ? 'view-enter' : ''}">
        <div class="page-header">
          <div>
            <h1 class="page-title">Portas de Impressão &amp; Controladores</h1>
            <p class="page-subtitle">Crie, edite e audite portas Standard TCP/IP, elimine portas órfãs e inspecione controladores instalados.</p>
          </div>
          <div class="page-actions">
            <button class="btn btn-warning" id="btn-audit-ports">Auditar Portas TCP/IP</button>
            <button class="btn btn-primary" id="btn-create-tcp-port">+ Nova Porta TCP/IP</button>
          </div>
        </div>

        <div id="port-audit-banner"></div>

        <div class="card" style="margin-bottom:20px">
          <div class="card-header">
            <h3 class="card-title">Portas Configuradas (${fPorts.length})</h3>
            <span class="tag">${fPorts.filter(x => x.isTcpIp).length} TCP/IP · ${fPorts.filter(x => !x.isInUse && x.isTcpIp).length} não utilizadas</span>
          </div>
          <div class="table-wrap">
            <table class="data-table">
              <thead><tr><th>Porta</th><th>Tipo</th><th>Host / IP</th><th>TCP / Protocolo</th><th>SNMP</th><th>Impressoras Associadas</th><th>Ações</th></tr></thead>
              <tbody>
                ${fPorts.map(pt => `
                  <tr>
                    <td>
                      <code>${RI.escape(pt.name)}</code>
                      ${pt.configurationWarnings?.length ? `<div style="font-size:11px;color:var(--status-warning);margin-top:3px">⚠ ${RI.escape(pt.configurationWarnings[0])}</div>` : ''}
                    </td>
                    <td>${RI.escape(pt.portType)}</td>
                    <td>${pt.hostAddress ? `<strong>${RI.escape(pt.hostAddress)}</strong>` : '—'}</td>
                    <td>${pt.isTcpIp ? `${pt.portNumber} · ${RI.escape(pt.protocol)}` : '—'}</td>
                    <td>${pt.isTcpIp ? (pt.snmpEnabled ? `<span class="tag tag-admin">Ativo</span>` : `<span class="tag">Inativo</span>`) : '—'}</td>
                    <td>${pt.assignedPrinters?.length ? pt.assignedPrinters.map(n => `<span class="tag">${RI.escape(n)}</span>`).join(' ') : `<span class="tag">Não utilizada</span>`}</td>
                    <td>
                      <div style="display:flex;gap:5px">
                        ${pt.isTcpIp ? `<button class="btn btn-sm" onclick='RIPrinters.openPortModal(${JSON.stringify(pt).replace(/'/g, "&#39;")})'>Editar</button>` : ''}
                        ${pt.isTcpIp && !pt.isInUse ? `<button class="btn btn-sm btn-danger" onclick="RIPrinters.deletePortConfirm('${RI.escape(pt.name)}')">Eliminar</button>` : ''}
                      </div>
                    </td>
                  </tr>
                `).join('')}
              </tbody>
            </table>
          </div>
        </div>

        <div class="card">
          <div class="card-header">
            <h3 class="card-title">Controladores Instalados (${fDrivers.length})</h3>
            <span class="tag ${fDrivers.some(d => d.isPotentiallyProblematic) ? 'tag-admin' : 'tag-ok'}">
              ${fDrivers.filter(d => d.isPotentiallyProblematic).length} potencialmente problemático(s)
            </span>
          </div>
          <div class="table-wrap">
            <table class="data-table">
              <thead><tr><th>Controlador</th><th>Versão</th><th>Arquitetura</th><th>Estado</th><th>Impressoras em Uso</th></tr></thead>
              <tbody>
                ${fDrivers.map(dr => `
                  <tr>
                    <td>
                      <strong>${RI.escape(dr.name)}</strong>
                      ${dr.issues?.length ? `<div style="font-size:11.5px;color:var(--status-warning);margin-top:2px">⚠ ${RI.escape(dr.issues.join(' | '))}</div>` : ''}
                    </td>
                    <td>${RI.escape(dr.version)}</td>
                    <td>${RI.escape(dr.environment)}</td>
                    <td>
                      ${dr.isPotentiallyProblematic
                        ? `<span class="tag ${dr.driverFileExists ? 'tag-admin' : 'tag-err'}">${dr.driverFileExists ? 'Atenção' : 'Ficheiro em falta'}</span>`
                        : `<span class="tag tag-ok">Saudável</span>`}
                    </td>
                    <td>${dr.usedByPrinters?.length ? dr.usedByPrinters.map(n => `<span class="tag">${RI.escape(n)}</span>`).join(' ') : `<span style="color:var(--text-muted)">Não utilizado</span>`}</td>
                  </tr>
                `).join('')}
              </tbody>
            </table>
          </div>
        </div>
      </div>
    `;

    document.getElementById('btn-create-tcp-port').onclick = () => openPortModal(null);
    document.getElementById('btn-audit-ports').onclick = async () => {
      const btn = document.getElementById('btn-audit-ports');
      btn.disabled = true;
      btn.textContent = 'A auditar portas...';
      const issues = await RI.invoke('ports.audit');
      btn.disabled = false;
      btn.textContent = 'Auditar Portas TCP/IP';

      const banner = document.getElementById('port-audit-banner');
      if (!issues || issues.length === 0) {
        banner.innerHTML = `<div class="finding-card Low" style="margin-bottom:16px"><strong>Auditoria concluída:</strong> Nenhuma anomalia detetada nas portas TCP/IP configuradas.</div>`;
      } else {
        banner.innerHTML = `<div class="card" style="margin-bottom:18px"><div class="card-header"><h3 class="card-title">Resultado da Auditoria de Portas (${issues.length} alerta(s))</h3></div>${
          issues.map(i => `
            <div class="finding-card ${RI.escape(i.severity)}">
              <div class="finding-header"><strong>${RI.escape(i.issueTitle)} — <code>${RI.escape(i.portName)}</code></strong><span class="tag">${RI.escape(i.severity)}</span></div>
              <div style="font-size:13px">${RI.escape(i.details)}</div>
              <div style="font-size:12px;color:var(--text-secondary);margin-top:4px"><strong>Recomendação:</strong> ${RI.escape(i.recommendation)}</div>
            </div>
          `).join('')
        }</div>`;
      }
    };
  }

  function openPortModal(existingPort = null, onSaved = null, prefillIp = '') {
    const isEdit = !!existingPort;
    RI.openModal({
      title: isEdit ? `Editar Porta TCP/IP — ${existingPort.name}` : 'Criar Nova Porta Standard TCP/IP',
      bodyHtml: `
        <div class="form-grid">
          <div class="form-field full">
            <label>Nome da Porta</label>
            <input id="pm-name" class="form-control" value="${RI.escape(isEdit ? existingPort.name : (prefillIp ? `IP_${prefillIp}` : ''))}" ${isEdit ? 'readonly' : ''} placeholder="Ex.: IP_192.168.1.50" />
          </div>
          <div class="form-field">
            <label>Endereço IP ou Hostname</label>
            <input id="pm-host" class="form-control" value="${RI.escape(isEdit ? existingPort.hostAddress : prefillIp)}" placeholder="192.168.1.50" />
          </div>
          <div class="form-field">
            <label>Porta TCP</label>
            <input id="pm-port" type="number" class="form-control" min="1" max="65535" value="${isEdit ? existingPort.portNumber : 9100}" />
          </div>
          <div class="form-field">
            <label>Protocolo</label>
            <select id="pm-proto" class="form-control">
              <option value="RAW" ${(!isEdit || existingPort.protocol === 'RAW') ? 'selected' : ''}>RAW (JetDirect - 9100)</option>
              <option value="LPR" ${(isEdit && existingPort.protocol === 'LPR') ? 'selected' : ''}>LPR / LPD (515)</option>
            </select>
          </div>
          <div class="form-field">
            <label>Nome da Fila (apenas LPR)</label>
            <input id="pm-queue" class="form-control" value="${RI.escape(isEdit ? existingPort.queueName : '')}" placeholder="Ex.: lp ou RAW" />
          </div>
          <div class="form-field full">
            <div class="switch-row">
              <div><strong>Estado SNMP Ativado</strong><div style="font-size:11.5px;color:var(--text-secondary)">Desativar recomenda-se para evitar falsos estados Offline</div></div>
              <label class="switch"><input type="checkbox" id="pm-snmp" ${isEdit && existingPort.snmpEnabled ? 'checked' : ''}><span class="slider"></span></label>
            </div>
          </div>
        </div>
      `,
      footerHtml: `
        <button class="btn" onclick="RI.closeModal()">Cancelar</button>
        <button class="btn btn-primary" id="pm-save-btn">${isEdit ? 'Guardar Alterações' : 'Criar Porta'}</button>
      `
    });

    document.getElementById('pm-save-btn').onclick = async () => {
      const payload = {
        portName: document.getElementById('pm-name').value.trim(),
        hostAddress: document.getElementById('pm-host').value.trim(),
        portNumber: parseInt(document.getElementById('pm-port').value, 10) || 9100,
        protocol: document.getElementById('pm-proto').value,
        queueName: document.getElementById('pm-queue').value.trim(),
        snmpEnabled: document.getElementById('pm-snmp').checked,
        snmpCommunity: 'public'
      };
      const res = await RI.invoke(isEdit ? 'ports.update' : 'ports.create', payload);
      RI.handleOpResult(res, () => {
        RI.closeModal();
        if (onSaved) onSaved();
        else if (RI.state.view === 'ports') renderPortsAndDrivers(document.getElementById('view-container'), false);
      });
    };
  }

  function deletePortConfirm(portName) {
    RI.confirmAction({
      title: `Eliminar Porta ${portName}`,
      message: `Confirma a eliminação permanente da porta TCP/IP não utilizada "${portName}"?`,
      confirmLabel: 'Eliminar Porta',
      onConfirm: async () => {
        const res = await RI.invoke('ports.delete', { portName });
        RI.handleOpResult(res, () => renderPortsAndDrivers(document.getElementById('view-container'), false));
      }
    });
  }

  return {
    renderList,
    renderDetail,
    reloadDetail,
    switchTab,
    setFilter,
    quickSetOnline,
    quickSetDefault,
    quickPrintTest,
    renderPortsAndDrivers,
    openPortModal,
    deletePortConfirm
  };
})();
