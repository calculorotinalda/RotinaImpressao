/* RotinaImpressao — Core Frontend Controller, RPC Bridge, Queues, Reports & Settings */
window.RI = (() => {
  const pending = new Map();
  let reqCounter = 1;

  const state = {
    view: 'dashboard',
    selectedPrinter: null,
    selectedPrinterTab: 'general',
    printerDetailData: null,
    search: '',
    printerFilter: 'all',
    queuePrinterFilter: '',
    isAdmin: false,
    machineName: '',
    userName: '',
    settings: {
      theme: 'dark',
      autoRefreshEnabled: true,
      autoRefreshIntervalSeconds: 8,
      language: 'pt-PT',
      notificationsEnabled: true,
      startWithWindows: false,
      pingTimeoutMs: 1500,
      tcpTimeoutMs: 2000,
      stuckJobThresholdMinutes: 10,
      diagnosticTcpPorts: [9100, 515, 631]
    },
    summary: null,
    printers: [],
    jobs: [],
    activity: [],
    ports: [],
    drivers: [],
    portAuditIssues: [],
    lastDiagnosticReport: null,
    scanResults: [],
    scanProgress: null
  };

  function invoke(method, params = {}) {
    return new Promise((resolve, reject) => {
      if (!window.chrome || !window.chrome.webview) {
        reject(new Error('Ponte WebView2 indisponível.'));
        return;
      }
      const id = `req_${reqCounter++}_${Date.now()}`;
      pending.set(id, { resolve, reject });
      window.chrome.webview.postMessage({ id, method, params });
    });
  }

  function initBridgeListener() {
    if (!window.chrome || !window.chrome.webview) return;
    window.chrome.webview.addEventListener('message', (evt) => {
      const msg = typeof evt.data === 'string' ? JSON.parse(evt.data) : evt.data;
      if (msg.type === 'response') {
        const entry = pending.get(msg.id);
        if (!entry) return;
        pending.delete(msg.id);
        if (msg.ok) entry.resolve(msg.data);
        else entry.reject(new Error(msg.error || 'Erro desconhecido.'));
      } else if (msg.type === 'event') {
        handlePushEvent(msg.event, msg.data);
      }
    });
  }

  function handlePushEvent(name, data) {
    if (name === 'snapshotUpdated' && data) {
      state.summary = data.summary;
      state.printers = data.printers || [];
      state.jobs = data.jobs || [];
      state.activity = data.activity || [];
      updateChromeBadges();

      if (state.view === 'dashboard' || state.view === 'printers' || state.view === 'queues') {
        renderCurrentView(false);
      }
    } else if (name === 'scanProgress' && data) {
      state.scanProgress = data;
      const bar = document.getElementById('scan-progress-bar');
      const txt = document.getElementById('scan-progress-text');
      if (bar && data.total > 0) {
        bar.style.width = `${Math.round((data.completed / data.total) * 100)}%`;
      }
      if (txt) txt.textContent = data.message;
    }
  }

  function escape(str) {
    if (str === null || str === undefined) return '';
    return String(str)
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  function formatDate(iso) {
    if (!iso) return '—';
    try {
      const d = new Date(iso);
      return d.toLocaleString('pt-PT', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', second: '2-digit' });
    } catch { return iso; }
  }

  function formatBytes(bytes) {
    if (!bytes || bytes <= 0) return '—';
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1048576) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${(bytes / 1048576).toFixed(2)} MB`;
  }

  function renderStatusPill(healthState, statusText) {
    const cls = `status-${healthState || 'Unavailable'}`;
    return `<span class="status-pill ${cls}"><span class="status-dot"></span>${escape(statusText || 'Desconhecido')}</span>`;
  }

  function toast(title, message = '', type = 'info') {
    if (!state.settings.notificationsEnabled && type === 'info') return;
    const root = document.getElementById('toast-root');
    if (!root) return;

    const el = document.createElement('div');
    el.className = `toast ${type}`;
    el.innerHTML = `
      <div style="flex:1">
        <div class="toast-title">${escape(title)}</div>
        ${message ? `<div class="toast-msg">${escape(message)}</div>` : ''}
      </div>
      <button class="btn btn-sm btn-icon" style="border:none;background:transparent;color:var(--text-muted)" onclick="this.parentElement.remove()">✕</button>
    `;
    root.appendChild(el);
    setTimeout(() => el.remove(), type === 'error' ? 6500 : 4200);
  }

  function handleOpResult(res, onSuccess) {
    if (!res) return;
    if (res.errorCode === 'CANCELLED') return;
    if (res.success) {
      toast('Operação concluída', res.message + (res.details ? `\n${res.details}` : ''), 'success');
      if (onSuccess) onSuccess(res);
    } else {
      toast(res.requiresAdmin ? 'Privilégios Administrativos Necessários' : 'Operação não concluída',
        res.message + (res.details ? `\n${res.details}` : ''),
        res.requiresAdmin ? 'warning' : 'error');
    }
  }

  function openModal({ title, bodyHtml, footerHtml = '' }) {
    const root = document.getElementById('modal-root');
    root.innerHTML = `
      <div class="modal-backdrop" id="active-modal">
        <div class="modal-card">
          <div class="modal-header">
            <h3>${escape(title)}</h3>
            <button class="btn btn-sm btn-icon" onclick="RI.closeModal()">✕</button>
          </div>
          <div class="modal-body">${bodyHtml}</div>
          ${footerHtml ? `<div class="modal-footer">${footerHtml}</div>` : ''}
        </div>
      </div>
    `;
    document.getElementById('active-modal').addEventListener('click', (e) => {
      if (e.target.id === 'active-modal') closeModal();
    });
  }

  function closeModal() {
    const root = document.getElementById('modal-root');
    if (root) root.innerHTML = '';
  }

  function confirmAction({ title, message, confirmLabel = 'Confirmar', danger = true, onConfirm }) {
    openModal({
      title,
      bodyHtml: `<p style="margin:0;color:var(--text-secondary);line-height:1.6">${escape(message)}</p>`,
      footerHtml: `
        <button class="btn" onclick="RI.closeModal()">Cancelar</button>
        <button class="btn ${danger ? 'btn-danger' : 'btn-primary'}" id="modal-confirm-btn">${escape(confirmLabel)}</button>
      `
    });
    document.getElementById('modal-confirm-btn').onclick = async () => {
      closeModal();
      await onConfirm();
    };
  }

  function updateChromeBadges() {
    const pBadge = document.getElementById('nav-printers-count');
    const jBadge = document.getElementById('nav-jobs-count');
    if (pBadge) pBadge.textContent = state.printers.length;
    if (jBadge) {
      jBadge.textContent = state.jobs.length;
      jBadge.classList.toggle('alert', state.jobs.some(j => j.isBlocked || j.hasError));
    }

    const spPill = document.getElementById('spooler-pill');
    const spText = document.getElementById('spooler-pill-text');
    if (state.summary && state.summary.spooler && spPill && spText) {
      const running = state.summary.spooler.isRunning;
      spPill.className = `status-pill ${running ? 'status-Online' : 'status-Offline'}`;
      spText.textContent = `Spooler: ${state.summary.spooler.status}`;
    }

    const admBtn = document.getElementById('btn-admin-badge');
    const admTxt = document.getElementById('admin-badge-text');
    if (admBtn && admTxt) {
      if (state.isAdmin) {
        admBtn.className = 'btn btn-sm btn-success';
        admTxt.textContent = 'Administrador';
      } else {
        admBtn.className = 'btn btn-sm btn-warning';
        admTxt.textContent = 'Elevar UAC';
      }
    }
  }

  function applyTheme(theme) {
    document.documentElement.setAttribute('data-theme', theme === 'light' ? 'light' : 'dark');
  }

  async function refreshSnapshot(showToast = false) {
    const icon = document.getElementById('refresh-icon');
    if (icon) icon.classList.add('spin');
    try {
      const snap = await invoke('dashboard.snapshot');
      state.summary = snap.summary;
      state.printers = snap.printers || [];
      state.jobs = snap.jobs || [];
      state.activity = snap.activity || [];
      state.isAdmin = snap.summary?.isAdministrator ?? state.isAdmin;
      updateChromeBadges();
      renderCurrentView(false);
      if (showToast) toast('Atualizado', 'Estado das impressoras e filas atualizado em tempo real.', 'info');
    } catch (err) {
      toast('Erro ao atualizar', err.message, 'error');
    } finally {
      if (icon) icon.classList.remove('spin');
    }
  }

  function navigate(view, opts = {}) {
    state.view = view;
    if (opts.printerName !== undefined) state.selectedPrinter = opts.printerName;
    if (opts.tab !== undefined) state.selectedPrinterTab = opts.tab;

    document.querySelectorAll('.nav-item').forEach(btn => {
      const target = btn.getAttribute('data-view');
      const active = target === view || (view === 'printer-detail' && target === 'printers');
      btn.classList.toggle('active', active);
    });

    renderCurrentView(true);
  }

  function renderCurrentView(animate = true) {
    const container = document.getElementById('view-container');
    if (!container) return;

    switch (state.view) {
      case 'dashboard':
        window.RIDashboard.render(container, animate);
        break;
      case 'printers':
        window.RIPrinters.renderList(container, animate);
        break;
      case 'printer-detail':
        window.RIPrinters.renderDetail(container, state.selectedPrinter, state.selectedPrinterTab, animate);
        break;
      case 'queues':
        renderQueuesView(container, animate);
        break;
      case 'diagnostics':
        window.RIDiagnostics.renderCenter(container, animate);
        break;
      case 'network':
        window.RIDiagnostics.renderNetwork(container, animate);
        break;
      case 'ports':
        window.RIPrinters.renderPortsAndDrivers(container, animate);
        break;
      case 'reports':
        renderReportsView(container, animate);
        break;
      case 'settings':
        renderSettingsView(container, animate);
        break;
    }
  }

  // ==================== PRINT QUEUES MODULE ====================
  function renderQueuesView(container, animate) {
    const q = state.search.trim().toLowerCase();
    const filtered = state.jobs.filter(j => {
      if (state.queuePrinterFilter && j.printerName !== state.queuePrinterFilter) return false;
      if (!q) return true;
      return (j.documentName || '').toLowerCase().includes(q) ||
             (j.printerName || '').toLowerCase().includes(q) ||
             (j.owner || '').toLowerCase().includes(q) ||
             (j.statusText || '').toLowerCase().includes(q);
    });

    const blockedCount = filtered.filter(j => j.isBlocked || j.hasError).length;
    const printerOptions = state.printers.map(p =>
      `<option value="${escape(p.Name || p.name)}" ${state.queuePrinterFilter === (p.name) ? 'selected' : ''}>${escape(p.name)} (${p.jobCount})</option>`
    ).join('');

    container.innerHTML = `
      <div class="${animate ? 'view-enter' : ''}">
        <div class="page-header">
          <div>
            <h1 class="page-title">Gestão de Filas de Impressão</h1>
            <p class="page-subtitle">Monitorização em tempo real de documentos, deteção de trabalhos bloqueados e controlo de filas.</p>
          </div>
          <div class="page-actions">
            <select id="queue-printer-select" class="form-control" style="min-width:220px">
              <option value="">Todas as impressoras (${state.jobs.length})</option>
              ${printerOptions}
            </select>
            ${blockedCount > 0 ? `<button class="btn btn-warning" id="btn-clear-blocked-jobs">Limpar Bloqueados (${blockedCount})</button>` : ''}
            ${state.queuePrinterFilter ? `
              <button class="btn" id="btn-pause-selected-queue">Pausar Fila</button>
              <button class="btn btn-success" id="btn-resume-selected-queue">Retomar Fila</button>
              <button class="btn btn-danger" id="btn-purge-selected-queue">Limpar Toda a Fila</button>
            ` : ''}
            <button class="btn btn-primary" onclick="RI.refreshSnapshot(true)">Atualizar Filas</button>
          </div>
        </div>

        <div class="kpi-grid">
          <div class="kpi-card"><div class="kpi-top"><span class="kpi-label">Trabalhos na Fila</span></div><div class="kpi-value">${filtered.length}</div><div class="kpi-meta">Monitorização ativa</div></div>
          <div class="kpi-card" style="--kpi-accent:#38bdf8"><div class="kpi-top"><span class="kpi-label">Em Impressão</span></div><div class="kpi-value" style="color:var(--status-printing)">${filtered.filter(j => j.isPrinting).length}</div><div class="kpi-meta">A enviar para o dispositivo</div></div>
          <div class="kpi-card" style="--kpi-accent:#f59e0b"><div class="kpi-top"><span class="kpi-label">Bloqueados / Retidos</span></div><div class="kpi-value" style="color:var(--status-warning)">${filtered.filter(j => j.isBlocked).length}</div><div class="kpi-meta">Limite: ${state.settings.stuckJobThresholdMinutes} min</div></div>
          <div class="kpi-card" style="--kpi-accent:#ef4444"><div class="kpi-top"><span class="kpi-label">Com Erros</span></div><div class="kpi-value" style="color:var(--status-offline)">${filtered.filter(j => j.hasError).length}</div><div class="kpi-meta">Requerem intervenção</div></div>
        </div>

        <div class="card">
          <div class="card-header">
            <h3 class="card-title">Trabalhos de Impressão Ativos</h3>
            <span class="tag"><span class="live-pulse"></span> Atualização automática</span>
          </div>
          ${filtered.length === 0 ? `
            <div class="empty-state">
              <h4>Nenhum trabalho pendente na fila</h4>
              <p>Todas as filas selecionadas estão limpas e sem bloqueios.</p>
            </div>
          ` : `
            <div class="table-wrap">
              <table class="data-table">
                <thead>
                  <tr>
                    <th>ID</th>
                    <th>Documento</th>
                    <th>Impressora</th>
                    <th>Utilizador</th>
                    <th>Estado</th>
                    <th>Submetido</th>
                    <th>Páginas</th>
                    <th>Ações</th>
                  </tr>
                </thead>
                <tbody>
                  ${filtered.map(j => `
                    <tr>
                      <td><code>#${j.jobId}</code></td>
                      <td>
                        <strong>${escape(j.documentName)}</strong>
                        ${j.problemReason ? `<div style="font-size:11.5px;color:var(--status-warning);margin-top:2px">⚠ ${escape(j.problemReason)}</div>` : ''}
                      </td>
                      <td><a href="#" style="color:var(--accent-electric);text-decoration:none;font-weight:600" onclick="event.preventDefault();RI.navigate('printer-detail',{printerName:'${escape(j.printerName)}',tab:'queues'})">${escape(j.printerName)}</a></td>
                      <td>${escape(j.owner)}</td>
                      <td>
                        ${j.hasError ? `<span class="tag tag-err">${escape(j.statusText)}</span>` :
                          j.isBlocked ? `<span class="tag tag-admin">${escape(j.statusText)}</span>` :
                          j.isPrinting ? `<span class="tag tag-blue">${escape(j.statusText)}</span>` :
                          `<span class="tag">${escape(j.statusText)}</span>`}
                      </td>
                      <td style="font-size:12px;color:var(--text-secondary)">${formatDate(j.submittedAt)}</td>
                      <td>${j.totalPages > 0 ? `${j.pagesPrinted}/${j.totalPages}` : '—'}</td>
                      <td>
                        <div style="display:flex;gap:6px">
                          <button class="btn btn-sm" onclick='RI.inspectJob(${JSON.stringify(j).replace(/'/g, "&#39;")})'>Detalhes</button>
                          <button class="btn btn-sm btn-danger" onclick="RI.deleteJobConfirm('${escape(j.printerName)}', ${j.jobId}, '${escape(j.documentName)}')">Eliminar</button>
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

    const sel = document.getElementById('queue-printer-select');
    if (sel) sel.onchange = () => { state.queuePrinterFilter = sel.value; renderQueuesView(container, false); };

    const btnClrBlk = document.getElementById('btn-clear-blocked-jobs');
    if (btnClrBlk) btnClrBlk.onclick = () => confirmAction({
      title: 'Limpar trabalhos bloqueados',
      message: `Confirma a eliminação de ${blockedCount} trabalho(s) bloqueado(s) ou com erros? Esta ação não pode ser anulada.`,
      confirmLabel: 'Eliminar Bloqueados',
      onConfirm: async () => {
        const res = await invoke('queues.clearBlocked', { printerName: state.queuePrinterFilter || null });
        handleOpResult(res, () => refreshSnapshot());
      }
    });

    const btnPause = document.getElementById('btn-pause-selected-queue');
    if (btnPause) btnPause.onclick = async () => {
      const res = await invoke('printers.pause', { printerName: state.queuePrinterFilter });
      handleOpResult(res, () => refreshSnapshot());
    };

    const btnResume = document.getElementById('btn-resume-selected-queue');
    if (btnResume) btnResume.onclick = async () => {
      const res = await invoke('printers.resume', { printerName: state.queuePrinterFilter });
      handleOpResult(res, () => refreshSnapshot());
    };

    const btnPurge = document.getElementById('btn-purge-selected-queue');
    if (btnPurge) btnPurge.onclick = () => confirmAction({
      title: 'Limpar fila completa',
      message: `Pretende eliminar TODOS os trabalhos pendentes da impressora '${state.queuePrinterFilter}'?`,
      confirmLabel: 'Limpar Fila',
      onConfirm: async () => {
        const res = await invoke('queues.clearQueue', { printerName: state.queuePrinterFilter });
        handleOpResult(res, () => refreshSnapshot());
      }
    });
  }

  function inspectJob(job) {
    openModal({
      title: `Detalhes do Trabalho #${job.jobId}`,
      bodyHtml: `
        <div class="specs-grid">
          <div class="spec-box"><div class="spec-label">Documento</div><div class="spec-val">${escape(job.documentName)}</div></div>
          <div class="spec-box"><div class="spec-label">Impressora</div><div class="spec-val">${escape(job.printerName)}</div></div>
          <div class="spec-box"><div class="spec-label">Utilizador</div><div class="spec-val">${escape(job.owner)}</div></div>
          <div class="spec-box"><div class="spec-label">Estado</div><div class="spec-val">${escape(job.statusText)}</div></div>
          <div class="spec-box"><div class="spec-label">Submissão</div><div class="spec-val">${formatDate(job.submittedAt)} (${job.ageMinutes} min)</div></div>
          <div class="spec-box"><div class="spec-label">Páginas / Tamanho</div><div class="spec-val">${job.totalPages || '—'} pág. · ${formatBytes(job.sizeBytes)}</div></div>
          <div class="spec-box"><div class="spec-label">Tipo de Dados</div><div class="spec-val">${escape(job.dataType || 'RAW')}</div></div>
          <div class="spec-box"><div class="spec-label">Prioridade</div><div class="spec-val">${job.priority}</div></div>
        </div>
        ${job.problemReason ? `<div class="finding-card High" style="margin-top:14px;margin-bottom:0"><strong>Diagnóstico do Trabalho:</strong><div style="margin-top:4px;font-size:13px">${escape(job.problemReason)}</div></div>` : ''}
      `,
      footerHtml: `
        <button class="btn" onclick="RI.closeModal()">Fechar</button>
        <button class="btn btn-danger" onclick="RI.closeModal();RI.deleteJobConfirm('${escape(job.printerName)}', ${job.jobId}, '${escape(job.documentName)}')">Eliminar Trabalho</button>
      `
    });
  }

  function deleteJobConfirm(printerName, jobId, docName) {
    confirmAction({
      title: `Eliminar Trabalho #${jobId}`,
      message: `Tem a certeza que pretende cancelar e eliminar "${docName}" da fila de "${printerName}"?`,
      confirmLabel: 'Eliminar Trabalho',
      onConfirm: async () => {
        const res = await invoke('queues.deleteJob', { printerName, jobId });
        handleOpResult(res, () => {
          refreshSnapshot();
          if (state.view === 'printer-detail') window.RIPrinters.reloadDetail();
        });
      }
    });
  }

  // ==================== REPORTS & BACKUPS MODULE ====================
  function renderReportsView(container, animate) {
    container.innerHTML = `
      <div class="${animate ? 'view-enter' : ''}">
        <div class="page-header">
          <div>
            <h1 class="page-title">Relatórios, Exportação &amp; Cópias de Segurança</h1>
            <p class="page-subtitle">Exporte inventários comerciais (CSV/HTML), relatórios técnicos de diagnóstico em PDF e salvaguarde configurações.</p>
          </div>
        </div>

        <div class="three-col-grid" style="margin-bottom:20px">
          <div class="card">
            <h3 class="card-title">Inventário CSV</h3>
            <p style="color:var(--text-secondary);font-size:13px;min-height:42px">Exporta todas as impressoras, IPs, portas, controladores e estados em formato compatível com Microsoft Excel (UTF-8).</p>
            <button class="btn btn-primary" style="width:100%" id="btn-export-csv">Exportar Inventário CSV</button>
          </div>

          <div class="card">
            <h3 class="card-title">Relatório Inventário HTML</h3>
            <p style="color:var(--text-secondary);font-size:13px;min-height:42px">Gera uma página HTML corporativa autónoma pronta para partilha, arquivamento ou impressão.</p>
            <button class="btn btn-primary" style="width:100%" id="btn-export-html">Exportar Relatório HTML</button>
          </div>

          <div class="card">
            <h3 class="card-title">Relatório Técnico PDF</h3>
            <p style="color:var(--text-secondary);font-size:13px;min-height:42px">Executa ou utiliza o Diagnóstico Inteligente atual e gera um relatório técnico profissional em PDF.</p>
            <button class="btn btn-primary" style="width:100%" id="btn-export-pdf">Gerar Relatório PDF</button>
          </div>
        </div>

        <div class="two-col-grid">
          <div class="card">
            <div class="card-header">
              <h3 class="card-title">Criar Cópia de Segurança</h3>
              <span class="tag tag-blue">JSON Estruturado</span>
            </div>
            <p style="color:var(--text-secondary);font-size:13px">
              Guarda o inventário completo das impressoras instaladas, a impressora predefinida, localizações, comentários, partilhas e toda a configuração das portas Standard TCP/IP (IP, porta, RAW/LPR, fila e SNMP).
            </p>
            <button class="btn btn-success" id="btn-create-backup">Criar Cópia de Segurança Agora</button>
          </div>

          <div class="card">
            <div class="card-header">
              <h3 class="card-title">Restaurar Configurações</h3>
              <span class="tag tag-admin">Requer Admin para Portas</span>
            </div>
            <p style="color:var(--text-secondary);font-size:13px">
              Selecione um ficheiro de cópia de segurança previamente guardado para pré-visualizar e restaurar portas TCP/IP, atribuições de portas, metadados e impressora predefinida.
            </p>
            <button class="btn btn-warning" id="btn-restore-backup">Selecionar Ficheiro de Backup...</button>
          </div>
        </div>
      </div>
    `;

    document.getElementById('btn-export-csv').onclick = async () => {
      const res = await invoke('reports.exportCsv');
      handleOpResult(res);
    };

    document.getElementById('btn-export-html').onclick = async () => {
      const res = await invoke('reports.exportHtml');
      handleOpResult(res);
    };

    document.getElementById('btn-export-pdf').onclick = async () => {
      toast('A gerar PDF...', 'A compilar verificações técnicas e relatório PDF.', 'info');
      const res = await invoke('reports.exportDiagnosticPdf', {});
      handleOpResult(res);
    };

    document.getElementById('btn-create-backup').onclick = async () => {
      const res = await invoke('backup.create');
      handleOpResult(res);
    };

    document.getElementById('btn-restore-backup').onclick = async () => {
      const inspect = await invoke('backup.selectAndInspect');
      if (!inspect || inspect.cancelled) return;
      if (!inspect.valid || !inspect.package) {
        toast('Backup inválido', 'O ficheiro selecionado não é uma cópia de segurança válida do RotinaImpressao.', 'error');
        return;
      }
      const pkg = inspect.package;
      openModal({
        title: 'Confirmar Restauro de Configurações',
        bodyHtml: `
          <div class="specs-grid" style="margin-bottom:14px">
            <div class="spec-box"><div class="spec-label">Origem</div><div class="spec-val">${escape(pkg.machineName)} (${escape(pkg.userName)})</div></div>
            <div class="spec-box"><div class="spec-label">Data do Backup</div><div class="spec-val">${formatDate(pkg.createdAtUtc)}</div></div>
            <div class="spec-box"><div class="spec-label">Portas TCP/IP</div><div class="spec-val">${(pkg.tcpIpPorts || []).length} porta(s)</div></div>
            <div class="spec-box"><div class="spec-label">Impressoras</div><div class="spec-val">${(pkg.printers || []).length} impressora(s)</div></div>
          </div>
          <p style="font-size:12.5px;color:var(--text-secondary)">
            O restauro irá recriar/atualizar portas TCP/IP suportadas e reaplicar portas, metadados e predefinição às impressoras instaladas. Impressoras cujo controlador não esteja instalado serão listadas no resumo.
          </p>
        `,
        footerHtml: `
          <button class="btn" onclick="RI.closeModal()">Cancelar</button>
          <button class="btn btn-warning" id="btn-confirm-restore">Executar Restauro</button>
        `
      });
      document.getElementById('btn-confirm-restore').onclick = async () => {
        closeModal();
        const res = await invoke('backup.restore', { filePath: inspect.filePath });
        const summaryHtml = `
          <div class="specs-grid" style="margin-bottom:12px">
            <div class="spec-box"><div class="spec-label">Portas Criadas</div><div class="spec-val">${res.portsCreated}</div></div>
            <div class="spec-box"><div class="spec-label">Portas Atualizadas</div><div class="spec-val">${res.portsUpdated}</div></div>
            <div class="spec-box"><div class="spec-label">Impressoras Atualizadas</div><div class="spec-val">${res.printersUpdated}</div></div>
            <div class="spec-box"><div class="spec-label">Em Falta (Controlador)</div><div class="spec-val">${res.printersSkippedMissing}</div></div>
          </div>
          ${(res.messages || []).length ? `<h4 style="margin:8px 0 6px;font-size:13px">Aplicado:</h4><ul style="margin:0 0 10px 18px;font-size:12.5px;color:var(--status-online)">${res.messages.map(m => `<li>${escape(m)}</li>`).join('')}</ul>` : ''}
          ${(res.warnings || []).length ? `<h4 style="margin:8px 0 6px;font-size:13px">Avisos / Ações Manuais:</h4><ul style="margin:0 0 0 18px;font-size:12.5px;color:var(--status-warning)">${res.warnings.map(w => `<li>${escape(w)}</li>`).join('')}</ul>` : ''}
        `;
        openModal({ title: 'Resultado do Restauro', bodyHtml: summaryHtml, footerHtml: `<button class="btn btn-primary" onclick="RI.closeModal()">Concluir</button>` });
        refreshSnapshot();
      };
    };
  }

  // ==================== SETTINGS MODULE ====================
  async function renderSettingsView(container, animate) {
    const s = state.settings;
    const logs = await invoke('logs.recent', { maxCount: 80 }).catch(() => state.activity);

    container.innerHTML = `
      <div class="${animate ? 'view-enter' : ''}">
        <div class="page-header">
          <div>
            <h1 class="page-title">Definições da Aplicação</h1>
            <p class="page-subtitle">Personalize tema, atualização automática, parâmetros de diagnóstico, arranque com o Windows e registos.</p>
          </div>
          <div class="page-actions">
            <button class="btn btn-primary" id="btn-save-settings">Guardar Definições</button>
          </div>
        </div>

        <div class="two-col-grid" style="margin-bottom:20px">
          <div class="card">
            <div class="card-header"><h3 class="card-title">Aparência &amp; Comportamento</h3></div>
            <div style="display:flex;flex-direction:column;gap:12px">
              <div class="form-field">
                <label>Tema Visual</label>
                <select id="set-theme" class="form-control">
                  <option value="dark" ${s.theme === 'dark' ? 'selected' : ''}>Tema Escuro (Profissional Navy)</option>
                  <option value="light" ${s.theme === 'light' ? 'selected' : ''}>Tema Claro (Corporativo)</option>
                </select>
              </div>
              <div class="form-field">
                <label>Idioma da Interface</label>
                <select id="set-lang" class="form-control">
                  <option value="pt-PT" ${s.language === 'pt-PT' ? 'selected' : ''}>Português (Portugal)</option>
                  <option value="pt-BR" ${s.language === 'pt-BR' ? 'selected' : ''}>Português (Brasil)</option>
                  <option value="en-US" ${s.language === 'en-US' ? 'selected' : ''}>English (US)</option>
                </select>
              </div>
              <div class="switch-row">
                <div><strong>Atualização Automática</strong><div style="font-size:12px;color:var(--text-secondary)">Atualizar estado das impressoras e filas em tempo real</div></div>
                <label class="switch"><input type="checkbox" id="set-autorefresh" ${s.autoRefreshEnabled ? 'checked' : ''}><span class="slider"></span></label>
              </div>
              <div class="form-field">
                <label>Intervalo de Atualização Automática (segundos)</label>
                <input type="number" id="set-interval" class="form-control" min="3" max="300" value="${s.autoRefreshIntervalSeconds}" />
              </div>
              <div class="switch-row">
                <div><strong>Notificações Toast</strong><div style="font-size:12px;color:var(--text-secondary)">Apresentar notificações visuais de operações e alertas</div></div>
                <label class="switch"><input type="checkbox" id="set-notifs" ${s.notificationsEnabled ? 'checked' : ''}><span class="slider"></span></label>
              </div>
              <div class="switch-row">
                <div><strong>Iniciar com o Windows</strong><div style="font-size:12px;color:var(--text-secondary)">Abrir RotinaImpressao automaticamente ao iniciar sessão</div></div>
                <label class="switch"><input type="checkbox" id="set-startup" ${s.startWithWindows ? 'checked' : ''}><span class="slider"></span></label>
              </div>
            </div>
          </div>

          <div class="card">
            <div class="card-header"><h3 class="card-title">Parâmetros de Diagnóstico &amp; Dados</h3></div>
            <div style="display:flex;flex-direction:column;gap:12px">
              <div class="form-field">
                <label>Timeout de Ping ICMP (ms)</label>
                <input type="number" id="set-ping-timeout" class="form-control" min="300" max="10000" value="${s.pingTimeoutMs}" />
              </div>
              <div class="form-field">
                <label>Timeout de Teste TCP (ms)</label>
                <input type="number" id="set-tcp-timeout" class="form-control" min="500" max="15000" value="${s.tcpTimeoutMs}" />
              </div>
              <div class="form-field">
                <label>Limite para Trabalho Bloqueado (minutos)</label>
                <input type="number" id="set-stuck-min" class="form-control" min="1" max="240" value="${s.stuckJobThresholdMinutes}" />
              </div>
              <div class="form-field">
                <label>Portas TCP Padrão de Diagnóstico (separadas por vírgula)</label>
                <input type="text" id="set-tcp-ports" class="form-control" value="${(s.diagnosticTcpPorts || [9100, 515, 631]).join(', ')}" />
              </div>
              <div style="display:flex;gap:8px;flex-wrap:wrap;padding-top:6px">
                <button class="btn btn-sm" onclick="RI.navigate('reports')">Exportar Dados / Backups</button>
                <button class="btn btn-sm" id="btn-open-logs-folder">Abrir Pasta de Registos</button>
                <button class="btn btn-sm btn-danger" id="btn-clear-logs">Limpar Histórico em Memória</button>
              </div>
            </div>
          </div>
        </div>

        <div class="card">
          <div class="card-header">
            <h3 class="card-title">Registos de Atividade &amp; Auditoria Administrativa</h3>
            <span class="tag">${logs.length} registo(s)</span>
          </div>
          <div class="table-wrap" style="max-height:340px;overflow-y:auto">
            <table class="data-table">
              <thead><tr><th>Data/Hora</th><th>Nível</th><th>Categoria</th><th>Ação</th><th>Descrição</th><th>Utilizador</th></tr></thead>
              <tbody>
                ${logs.map(l => `
                  <tr>
                    <td style="white-space:nowrap;font-size:12px">${formatDate(l.timestampUtc)}</td>
                    <td><span class="tag ${l.level === 'Error' ? 'tag-err' : l.level === 'Success' ? 'tag-ok' : l.isAdminOperation ? 'tag-admin' : ''}">${escape(l.isAdminOperation ? 'Admin' : l.level)}</span></td>
                    <td>${escape(l.category)}</td>
                    <td><strong>${escape(l.action)}</strong></td>
                    <td style="font-size:12.5px">${escape(l.message)}</td>
                    <td style="font-size:12px;color:var(--text-secondary)">${escape(l.userName)}</td>
                  </tr>
                `).join('')}
              </tbody>
            </table>
          </div>
        </div>
      </div>
    `;

    document.getElementById('set-theme').onchange = (e) => applyTheme(e.target.value);

    document.getElementById('btn-save-settings').onclick = async () => {
      const portsRaw = document.getElementById('set-tcp-ports').value
        .split(',').map(x => parseInt(x.trim(), 10)).filter(n => !isNaN(n) && n >= 1 && n <= 65535);

      const updated = {
        ...state.settings,
        theme: document.getElementById('set-theme').value,
        language: document.getElementById('set-lang').value,
        autoRefreshEnabled: document.getElementById('set-autorefresh').checked,
        autoRefreshIntervalSeconds: parseInt(document.getElementById('set-interval').value, 10) || 8,
        notificationsEnabled: document.getElementById('set-notifs').checked,
        startWithWindows: document.getElementById('set-startup').checked,
        pingTimeoutMs: parseInt(document.getElementById('set-ping-timeout').value, 10) || 1500,
        tcpTimeoutMs: parseInt(document.getElementById('set-tcp-timeout').value, 10) || 2000,
        stuckJobThresholdMinutes: parseInt(document.getElementById('set-stuck-min').value, 10) || 10,
        diagnosticTcpPorts: portsRaw.length ? portsRaw : [9100, 515, 631]
      };

      const res = await invoke('settings.save', updated);
      handleOpResult(res, () => {
        state.settings = updated;
        applyTheme(updated.theme);
      });
    };

    document.getElementById('btn-open-logs-folder').onclick = () => invoke('logs.openFolder');
    document.getElementById('btn-clear-logs').onclick = async () => {
      const res = await invoke('logs.clear');
      handleOpResult(res, () => renderSettingsView(container, false));
    };
  }

  // ==================== BOOTSTRAP ====================
  async function boot() {
    initBridgeListener();

    document.querySelectorAll('.nav-item').forEach(btn => {
      btn.addEventListener('click', () => navigate(btn.getAttribute('data-view')));
    });

    const searchInput = document.getElementById('global-search');
    if (searchInput) {
      searchInput.addEventListener('input', (e) => {
        state.search = e.target.value || '';
        renderCurrentView(false);
      });
    }

    document.getElementById('btn-refresh-now').addEventListener('click', () => refreshSnapshot(true));

    document.getElementById('btn-restart-spooler-top').addEventListener('click', () => {
      confirmAction({
        title: 'Reiniciar Windows Print Spooler',
        message: 'Reiniciar o serviço Print Spooler interrompe temporariamente impressões em curso e restabelece a comunicação do sistema de impressão. Continuar?',
        confirmLabel: 'Reiniciar Spooler',
        danger: false,
        onConfirm: async () => {
          toast('Print Spooler', 'A reiniciar o serviço Windows Print Spooler...', 'info');
          const res = await invoke('spooler.restart');
          handleOpResult(res, () => refreshSnapshot());
        }
      });
    });

    document.getElementById('btn-admin-badge').addEventListener('click', async () => {
      if (state.isAdmin) {
        toast('Privilégios Administrativos Ativos', 'O RotinaImpressao está em execução como Administrador.', 'success');
        return;
      }
      const res = await invoke('security.requestElevation');
      handleOpResult(res);
    });

    try {
      const init = await invoke('app.init');
      state.isAdmin = init.isAdmin;
      state.machineName = init.machineName;
      state.userName = init.userName;
      state.settings = init.settings || state.settings;
      state.summary = init.summary;
      state.printers = init.printers || [];
      state.jobs = init.jobs || [];
      state.activity = init.activity || [];

      applyTheme(state.settings.theme);
      updateChromeBadges();
      renderCurrentView(true);
    } catch (err) {
      document.getElementById('view-container').innerHTML = `
        <div class="card">
          <h3>Erro de inicialização</h3>
          <p style="color:var(--status-offline)">${escape(err.message)}</p>
        </div>
      `;
    }
  }

  document.addEventListener('DOMContentLoaded', boot);

  return {
    state,
    invoke,
    escape,
    formatDate,
    formatBytes,
    renderStatusPill,
    toast,
    handleOpResult,
    openModal,
    closeModal,
    confirmAction,
    refreshSnapshot,
    navigate,
    inspectJob,
    deleteJobConfirm
  };
})();
