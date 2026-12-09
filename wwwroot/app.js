// ============================================================================
// Petrol Pump Queueing System - Web Controller & SVG Visualizer
// Unified single-source-of-truth controller communicating with C# backend:
//   1. Tab Navigation (Analytical Models vs Discrete Simulator)
//   2. Analytical Queueing Calculator (M/M/1, M/M/c, M/G/1, M/G/c, G/G/1, G/G/c)
//   3. Discrete-Event Simulator (12 combinations, FCFS & Non-preemptive Priority)
//   4. Interactive Visualizations (Gantt Chart + 4 Compulsory Graphs)
// ============================================================================

const $ = (id) => document.getElementById(id);

const METRIC_CONFIG = {
  rho: { icon: '⚡', label: 'Utilization (ρ)', desc: 'Pump capacity load fraction', colorClass: 'metric-rho' },
  Lq:  { icon: '🚗', label: 'Mean Number in Queue (Lq)', desc: 'Average vehicles waiting in line', colorClass: 'metric-lq' },
  Wq:  { icon: '⏳', label: 'Mean Wait in Queue (Wq)', desc: 'Average delay before fueling starts', colorClass: 'metric-wq' },
  L:   { icon: '⛽', label: 'Mean Number in System (L)', desc: 'Total vehicles at station (line + pump)', colorClass: 'metric-l' },
  W:   { icon: '⏱️', label: 'Mean Wait in System (W)', desc: 'Total duration (waiting + fueling)', colorClass: 'metric-w' },
  p0:  { icon: '💤', label: 'Idle Probability (P₀)', desc: 'Probability pump has zero customers', colorClass: 'metric-p0' }
};

const simState = {
  model: 'MM1',
  servers: 1,
  timeUnit: 'seconds',
  priorityMode: 'None', // 'None' (FCFS) or 'Priority'
  arrType: 'time',
  svcType: 'time'
};

document.addEventListener('DOMContentLoaded', () => {
  setupTabs();
  setupAnalyticalCalculator();
  setupDiscreteSimulator();
});

// ----------------------------------------------------------------------------
// Tab Navigation
// ----------------------------------------------------------------------------
function setupTabs() {
  const tabBtns = document.querySelectorAll('.tab-btn');
  tabBtns.forEach((btn) => {
    btn.addEventListener('click', () => {
      tabBtns.forEach((b) => b.classList.remove('active'));
      document.querySelectorAll('.tab-pane').forEach((p) => p.classList.remove('active'));

      btn.classList.add('active');
      const targetPane = $(btn.dataset.tab);
      if (targetPane) targetPane.classList.add('active');
    });
  });
}

// ----------------------------------------------------------------------------
// TAB 1: Analytical Queueing Calculator
// ----------------------------------------------------------------------------
function setupAnalyticalCalculator() {
  const modelSelect = $('model');
  if (modelSelect) {
    modelSelect.addEventListener('change', refreshAnalyticalForm);
  }

  $('arrType')?.addEventListener('change', refreshAnalyticalForm);
  $('arrUnit')?.addEventListener('change', refreshAnalyticalForm);
  $('svcType')?.addEventListener('change', refreshAnalyticalForm);
  $('svcUnit')?.addEventListener('change', refreshAnalyticalForm);
  $('displayUnit')?.addEventListener('change', refreshAnalyticalForm);

  $('calcBtn')?.addEventListener('click', handleCalculateAnalytical);
  $('loadPresetAnalyticalBtn')?.addEventListener('click', loadPresetAnalytical);
  $('clearBtn')?.addEventListener('click', clearAnalyticalForm);
  $('toggleStepsBtn')?.addEventListener('click', toggleStepsVisibility);

  refreshAnalyticalForm();
}

function refreshAnalyticalForm() {
  const model = $('model')?.value || 'GG1';
  const arrType = $('arrType')?.value || 'time';
  const svcType = $('svcType')?.value || 'time';
  const arrUnit = $('arrUnit')?.value || 'minutes';
  const svcUnit = $('svcUnit')?.value || 'minutes';

  // Show servers input for multi-server models
  const isMultiServer = ['MMC', 'MGC', 'GGC'].includes(model);
  const serversGroup = $('serversGroup');
  if (serversGroup) serversGroup.hidden = !isMultiServer;

  // Toggle Standard Deviation inputs
  const arrSdRow = $('arrSdRow');
  if (arrSdRow) arrSdRow.hidden = !model.startsWith('GG');

  const svcSdRow = $('svcSdRow');
  if (svcSdRow) svcSdRow.hidden = (model === 'MM1' || model === 'MMC');

  // Dynamic labels
  const arrValueLabel = $('arrValueLabel');
  if (arrValueLabel) {
    arrValueLabel.textContent = arrType === 'rate'
      ? `Arrival rate λ (vehicles / ${arrUnit.slice(0, -1)})`
      : `Mean inter-arrival time (${arrUnit})`;
  }

  const svcValueLabel = $('svcValueLabel');
  if (svcValueLabel) {
    svcValueLabel.textContent = svcType === 'rate'
      ? `Service rate μ (vehicles / ${svcUnit.slice(0, -1)})`
      : `Mean service time (${svcUnit})`;
  }
}

async function handleCalculateAnalytical() {
  const model = $('model').value;
  const isMultiServer = ['MMC', 'MGC', 'GGC'].includes(model);
  const servers = isMultiServer ? Math.max(1, parseInt($('serversInput')?.value || '2', 10)) : 1;
  const displayUnit = $('displayUnit').value;

  const arrVal = parseFloat($('arrValue')?.value);
  const arrSd = parseFloat($('arrSd')?.value);
  const svcVal = parseFloat($('svcValue')?.value);
  const svcSd = parseFloat($('svcSd')?.value);

  if (!arrVal || arrVal <= 0 || !svcVal || svcVal <= 0) {
    showAnalyticalError('Please enter valid positive values for arrival and service.');
    return;
  }

  const payload = {
    model,
    servers,
    displayUnit,
    arrival: {
      unit: $('arrUnit').value,
      type: $('arrType').value,
      value: arrVal,
      sd: isNaN(arrSd) ? 0 : arrSd
    },
    service: {
      unit: $('svcUnit').value,
      type: $('svcType').value,
      value: svcVal,
      sd: isNaN(svcSd) ? 0 : svcSd
    }
  };

  try {
    const res = await fetch('/api/calculate', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload)
    });

    const data = await res.json();
    if (!res.ok) {
      showAnalyticalError(data.error || 'Calculation failed.');
      return;
    }

    renderAnalyticalResults(data);
  } catch (err) {
    showAnalyticalError('Network or server error: ' + err.message);
  }
}

function renderAnalyticalResults(data) {
  $('message').hidden = true;
  $('gaugeBox').hidden = false;
  $('cards').hidden = false;

  const rhoItem = data.results.find((r) => r.key === 'rho');
  const rho = rhoItem ? rhoItem.value : 0;
  const pct = Math.min(100, Math.max(0, rho * 100));

  $('gaugeFill').style.width = pct + '%';
  $('gaugeText').textContent = pct.toFixed(1) + '%';

  const statusPill = $('gaugeStatusPill');
  const systemStatus = $('systemStatus');

  if (rho >= 1.0 || !data.isStable) {
    $('gaugeFill').style.background = 'linear-gradient(90deg, #f59e0b, #ef4444)';
    statusPill.className = 'gauge-pill pill-hot';
    statusPill.textContent = 'Overloaded (ρ ≥ 1.0)';
    systemStatus.className = 'status-badge status-unstable';
    systemStatus.textContent = 'Unstable in Theory';
  } else if (rho >= 0.85) {
    $('gaugeFill').style.background = 'linear-gradient(90deg, #eab308, #f97316)';
    statusPill.className = 'gauge-pill pill-warn';
    statusPill.textContent = 'Heavy Load';
    systemStatus.className = 'status-badge status-warn';
    systemStatus.textContent = 'Heavy Congestion';
  } else {
    $('gaugeFill').style.background = 'linear-gradient(90deg, #10b981, #ffd500)';
    statusPill.className = 'gauge-pill pill-ok';
    statusPill.textContent = 'Optimal Flow';
    systemStatus.className = 'status-badge status-ready';
    systemStatus.textContent = 'Operational';
  }

  // Render Metric Cards
  const cardsHtml = data.results.map((item) => {
    const meta = METRIC_CONFIG[item.key] || { icon: '📊', label: item.label, desc: '', colorClass: '' };
    return `
      <div class="card ${meta.colorClass}">
        <div class="card-head">
          <span class="card-icon">${meta.icon}</span>
          <span class="card-label">${meta.label}</span>
        </div>
        <div class="card-val">${item.value.toFixed(4)} <span class="card-unit">${item.unit}</span></div>
        <div class="card-desc">${meta.desc}</div>
      </div>
    `;
  }).join('');
  $('cards').innerHTML = cardsHtml;

  // Render Derivation Steps
  const stepsBox = $('stepsBox');
  const stepsList = $('stepsList');
  if (data.steps && data.steps.length > 0) {
    stepsBox.hidden = false;
    stepsList.innerHTML = data.steps.map((s) => `<li>${escapeHtml(s)}</li>`).join('');
  } else {
    stepsBox.hidden = true;
  }
}

function showAnalyticalError(msg) {
  $('message').hidden = false;
  $('message').textContent = '⚠️ ' + msg;
  $('message').style.color = '#f87171';
  $('gaugeBox').hidden = true;
  $('cards').hidden = true;
  $('stepsBox').hidden = true;
  $('systemStatus').className = 'status-badge status-unstable';
  $('systemStatus').textContent = 'Error';
}

function clearAnalyticalForm() {
  $('arrValue').value = '';
  $('arrSd').value = '';
  $('svcValue').value = '';
  $('svcSd').value = '';
  $('message').hidden = false;
  $('message').textContent = 'Enter arrival and service parameters on the left and click Calculate Metrics.';
  $('message').style.color = 'var(--muted)';
  $('gaugeBox').hidden = true;
  $('cards').hidden = true;
  $('stepsBox').hidden = true;
  $('systemStatus').className = 'status-badge status-ready';
  $('systemStatus').textContent = 'Ready';
}

async function loadPresetAnalytical() {
  try {
    const res = await fetch('/api/petrol-data');
    const preset = await res.json();
    $('model').value = 'GG1';
    $('arrUnit').value = 'seconds';
    $('arrType').value = 'time';
    $('arrValue').value = preset.interArrival.meanSec.toFixed(2);
    $('arrSd').value = preset.interArrival.sdSec.toFixed(2);
    $('svcUnit').value = 'seconds';
    $('svcType').value = 'time';
    $('svcValue').value = preset.service.meanSec.toFixed(2);
    $('svcSd').value = preset.service.sdSec.toFixed(2);
    $('displayUnit').value = 'minutes';
    refreshAnalyticalForm();
    await handleCalculateAnalytical();
  } catch (e) {
    showAnalyticalError('Failed to load empirical baseline: ' + e.message);
  }
}

function toggleStepsVisibility() {
  const stepsList = $('stepsList');
  const btn = $('toggleStepsBtn');
  if (!stepsList || !btn) return;
  const isHidden = stepsList.style.display === 'none';
  stepsList.style.display = isHidden ? 'flex' : 'none';
  btn.textContent = isHidden ? 'Hide Steps' : 'Show Steps';
}

// ----------------------------------------------------------------------------
// TAB 2: Discrete-Event Simulator
// ----------------------------------------------------------------------------
function setupDiscreteSimulator() {
  // Model selector toggles
  const modelBtns = document.querySelectorAll('.model-toggle-btn');
  modelBtns.forEach((btn) => {
    btn.addEventListener('click', () => {
      modelBtns.forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      simState.model = btn.dataset.simModel;

      // Adjust servers default based on model
      const isMulti = ['MMC', 'MGC', 'GGC'].includes(simState.model);
      $('simServers').value = isMulti ? '2' : '1';
      syncSimDistributions();
    });
  });

  // Time unit toggle
  const timeBtns = $('simTimeUnitGroup')?.querySelectorAll('.btn-toggle');
  timeBtns?.forEach((btn) => {
    btn.addEventListener('click', () => {
      timeBtns.forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      simState.timeUnit = btn.dataset.unit;
      updateSimLabels();
    });
  });

  // Priority toggle
  const prioBtns = $('simPriorityGroup')?.querySelectorAll('.btn-toggle');
  prioBtns?.forEach((btn) => {
    btn.addEventListener('click', () => {
      prioBtns.forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      simState.priorityMode = btn.dataset.prio;
    });
  });

  // Rate/Time toggles
  $('simArrTypeGroup')?.querySelectorAll('.btn-toggle').forEach((btn) => {
    btn.addEventListener('click', () => {
      $('simArrTypeGroup').querySelectorAll('.btn-toggle').forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      simState.arrType = btn.dataset.type;
      updateSimLabels();
    });
  });

  $('simSvcTypeGroup')?.querySelectorAll('.btn-toggle').forEach((btn) => {
    btn.addEventListener('click', () => {
      $('simSvcTypeGroup').querySelectorAll('.btn-toggle').forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      simState.svcType = btn.dataset.type;
      updateSimLabels();
    });
  });

  // Distribution changes
  $('simArrDist')?.addEventListener('change', updateDistExtraFields);
  $('simSvcDist')?.addEventListener('change', updateDistExtraFields);
  $('simStoppingRule')?.addEventListener('change', updateStoppingRuleInputs);

  // Buttons
  $('runSimBtn')?.addEventListener('click', handleRunSimulation);
  $('loadLawPresetBtn')?.addEventListener('click', loadLawPresetSimulator);
  $('testPriorityBtn')?.addEventListener('click', handleRunPriorityTest);
  $('loadPresetSimBtn')?.addEventListener('click', loadPresetSimulator);
  $('clearSimBtn')?.addEventListener('click', clearSimulator);
  $('copyTraceBtn')?.addEventListener('click', copyTraceTable);

  syncSimDistributions();
  updateStoppingRuleInputs();
  updateSimLabels();
}

function updateStoppingRuleInputs() {
  const rule = $('simStoppingRule')?.value || 'CustomersCompleted';
  const countItem = $('simCustomerCountItem');
  const timeItem = $('simTimeEndItem');
  const label = $('simCountLabel');
  if (rule === 'FixedTime') {
    if (countItem) countItem.hidden = true;
    if (timeItem) timeItem.hidden = false;
  } else {
    if (countItem) countItem.hidden = false;
    if (timeItem) timeItem.hidden = true;
    if (label) {
      label.textContent = rule === 'DelaysCompleted' ? 'Target Delays (n):' : 'Vehicles (N):';
    }
  }
}

function syncSimDistributions() {
  const model = simState.model;
  const arrDist = $('simArrDist');
  const svcDist = $('simSvcDist');
  if (!arrDist || !svcDist) return;

  if (model.startsWith('MM')) {
    arrDist.value = 'Exponential';
    svcDist.value = 'Exponential';
  } else if (model.startsWith('MG')) {
    arrDist.value = 'Exponential';
    if (svcDist.value === 'Exponential') svcDist.value = 'Uniform';
  } else if (model.startsWith('GG')) {
    if (arrDist.value === 'Exponential') arrDist.value = 'Uniform';
    if (svcDist.value === 'Exponential') svcDist.value = 'Uniform';
  }
  updateDistExtraFields();
}

function updateDistExtraFields() {
  const arrDist = $('simArrDist')?.value || 'Exponential';
  const svcDist = $('simSvcDist')?.value || 'Exponential';

  const arrExtra = $('simArrExtraRow');
  const svcExtra = $('simSvcExtraRow');

  if (arrExtra) {
    arrExtra.hidden = (arrDist === 'Exponential' || arrDist === 'Deterministic');
    const pA = $('simArrParamALabel');
    const pB = $('simArrParamBLabel');
    if (pA && pB) {
      if (arrDist === 'Uniform') { pA.textContent = 'Min (a)'; pB.textContent = 'Max (b)'; }
      else if (arrDist === 'Gamma') { pA.textContent = 'Shape (k)'; pB.textContent = 'Scale (θ) / Std Dev'; }
      else { pA.textContent = 'Param A'; pB.textContent = 'Std Dev (σ)'; }
    }
  }

  if (svcExtra) {
    svcExtra.hidden = (svcDist === 'Exponential' || svcDist === 'Deterministic');
    const pA = $('simSvcParamALabel');
    const pB = $('simSvcParamBLabel');
    if (pA && pB) {
      if (svcDist === 'Uniform') { pA.textContent = 'Min (a)'; pB.textContent = 'Max (b)'; }
      else if (svcDist === 'Gamma') { pA.textContent = 'Shape (k)'; pB.textContent = 'Scale (θ) / Std Dev'; }
      else { pA.textContent = 'Param A'; pB.textContent = 'Std Dev (σ)'; }
    }
  }
}

function updateSimLabels() {
  const unit = simState.timeUnit.slice(0, -1);
  const arrValLabel = $('simArrValLabel');
  if (arrValLabel) {
    arrValLabel.textContent = simState.arrType === 'rate'
      ? `Arrival rate λ (veh / ${unit})`
      : `Mean inter-arrival (${simState.timeUnit})`;
  }

  const svcValLabel = $('simSvcValLabel');
  if (svcValLabel) {
    svcValLabel.textContent = simState.svcType === 'rate'
      ? `Service rate μ (veh / ${unit})`
      : `Mean service time (${simState.timeUnit})`;
  }

  document.querySelectorAll('.sim-unit-txt').forEach((el) => {
    el.textContent = unit;
  });
}

async function handleRunSimulation() {
  const servers = Math.max(1, parseInt($('simServers')?.value || '1', 10));
  const stoppingRule = $('simStoppingRule')?.value || 'CustomersCompleted';
  const customerCount = Math.max(1, parseInt($('simCustomerCount')?.value || '15', 10));
  const timeEndRaw = parseFloat($('simTimeEnd')?.value);
  const timeEnd = stoppingRule === 'FixedTime' ? timeEndRaw : null;
  const firstArrivalMode = $('simFirstArrival')?.value || 'AfterFirstInterArrival';
  const serverSelectionRule = $('simServerRule')?.value || 'LowestId';
  const replications = Math.max(1, parseInt($('simReplications')?.value || '1', 10));
  const delayRaw = $('simDelayThreshold')?.value;
  const delayThreshold = delayRaw && delayRaw.trim() !== '' && !isNaN(parseFloat(delayRaw)) ? parseFloat(delayRaw) : null;
  const seedVal = $('simSeed')?.value;
  const seed = seedVal && seedVal.trim() !== '' ? parseInt(seedVal, 10) : null;

  const arrVal = parseFloat($('simArrValue')?.value);
  const svcVal = parseFloat($('simSvcValue')?.value);

  if (!arrVal || arrVal <= 0 || !svcVal || svcVal <= 0) {
    alert('Please enter valid positive values for arrival and service.');
    return;
  }
  if (stoppingRule === 'FixedTime' && (!timeEnd || timeEnd <= 0)) {
    alert('Please enter a positive fixed run length (End Time T_end).');
    return;
  }

  const arrA = parseFloat($('simArrParamA')?.value);
  const arrB = parseFloat($('simArrParamB')?.value);
  const svcA = parseFloat($('simSvcParamA')?.value);
  const svcB = parseFloat($('simSvcParamB')?.value);

  const payload = {
    model: simState.model,
    servers,
    customerCount,
    stoppingRule,
    timeEnd,
    firstArrivalMode,
    serverSelectionRule,
    replications,
    delayThreshold,
    timeUnit: simState.timeUnit,
    priorityMode: simState.priorityMode,
    seed,
    arrival: {
      distType: $('simArrDist').value,
      unit: simState.timeUnit,
      type: simState.arrType,
      value: arrVal,
      sd: !isNaN(arrB) ? arrB : 0,
      paramA: !isNaN(arrA) ? arrA : null,
      paramB: !isNaN(arrB) ? arrB : null
    },
    service: {
      distType: $('simSvcDist').value,
      unit: simState.timeUnit,
      type: simState.svcType,
      value: svcVal,
      sd: !isNaN(svcB) ? svcB : 0,
      paramA: !isNaN(svcA) ? svcA : null,
      paramB: !isNaN(svcB) ? svcB : null
    }
  };

  try {
    const res = await fetch('/api/simulate', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload)
    });

    const data = await res.json();
    if (!res.ok) {
      alert('Simulation error: ' + (data.error || 'Failed to simulate.'));
      return;
    }

    renderSimulationResults(data);
  } catch (err) {
    alert('Network or server error: ' + err.message);
  }
}

async function handleRunPriorityTest() {
  // Deterministic Professor / Viva Test:
  // C1: Arr 0, Svc 10, Priority 2 (Normal)
  // C2: Arr 1, Svc 2, Priority 3 (Low)
  // C3: Arr 2, Svc 2, Priority 1 (High)
  // Expected FCFS: C1 -> C2 -> C3
  // Expected Priority: C1 -> C3 -> C2
  const mode = simState.priorityMode; // None or Priority
  try {
    const res = await fetch(`/api/test-priority?mode=${mode}`);
    const data = await res.json();
    renderSimulationResults(data);
    alert(`🧪 Priority Test Completed!\nScheduling Discipline: ${data.priorityMode}\nExecution Order:\n${data.rows.map(r => `C${r.customerId} (Start: ${r.serviceStartTime}s, End: ${r.serviceEndTime}s, Prio: ${r.priorityName})`).join('  ➜  ')}`);
  } catch (err) {
    alert('Priority test error: ' + err.message);
  }
}

function renderSimulationResults(data) {
  const panel = $('simResultPanel');
  if (!panel) return;
  panel.hidden = false;

  // Header
  const stopTag = data.stoppingRule === 'FixedTime' ? `T=${data.totalSimulationTime.toFixed(1)}`
    : (data.stoppingRule === 'DelaysCompleted' ? `n=${data.numCustsDelayed} Delays` : `N=${data.customerCount} Served`);
  $('simModelBadge').textContent = `${data.model} (${data.servers} Pump${data.servers > 1 ? 's' : ''} • ${stopTag})`;
  $('simPrioBadge').textContent = data.priorityMode;
  $('simPrioBadge').className = data.priorityMode.includes('Priority') ? 'sim-badge badge-prio prio-active' : 'sim-badge badge-prio';
  $('simTotalTime').textContent = data.totalSimulationTime.toFixed(2);
  $('simThroughput').textContent = data.throughput.toFixed(4);
  $('simCustomerCountVal').textContent = `${data.numCustsDelayed} (${data.customersArrived} arr)`;

  // Utilization
  const utilPct = (data.simulatedUtilization * 100).toFixed(1);
  $('simUtilVal').textContent = utilPct + '%';
  $('simUtilFill').style.width = Math.min(100, Math.max(0, data.simulatedUtilization * 100)) + '%';
  $('simUtilFormula').textContent = `û = ∫B(t)dt / (${data.servers} × T) • ${data.stoppingRule} • t₁: ${data.firstArrivalMode === 'AtZero' ? '0' : 'A₁'}`;

  // Server breakdown pills
  const srvHtml = data.serverStats.map((s) => `
    <span class="server-pill">Pump ${s.serverId}: <strong>${(s.utilization * 100).toFixed(1)}%</strong> (${s.customersServed} veh, idle: ${s.idleTime.toFixed(1)}${data.timeUnit.slice(0, 1)})</span>
  `).join('');
  $('simServerBreakdown').innerHTML = srvHtml;

  // Theory vs Simulation alert
  renderTheoryComparison(data);

  // 4 Category Metric Cards
  $('simLqVal').textContent = data.avgQueueLength.toFixed(4);
  $('simWqVal').textContent = data.avgWaitQueue.toFixed(4);
  $('simMaxWaitVal').textContent = data.maxWaitTime.toFixed(2);
  $('simMaxQueueVal').textContent = data.maxQueueLength;
  const exLabel = $('simExcessDelayLabel');
  if (exLabel) exLabel.innerHTML = `Delayed &gt; ${data.delayThreshold.toFixed(2)} ${data.timeUnit.slice(0, -1)}`;
  if ($('simExcessDelayVal')) $('simExcessDelayVal').textContent = `${(data.excessDelayProportion * 100).toFixed(1)}%`;

  $('simLVal').textContent = data.avgNumberSystem.toFixed(4);
  $('simWVal').textContent = data.avgTimeSystem.toFixed(4);
  if ($('simIndirectWVal')) {
    $('simIndirectWVal').textContent = (data.indirectAvgTimeSystem !== null && data.indirectAvgTimeSystem !== undefined)
      ? data.indirectAvgTimeSystem.toFixed(4) : '—';
  }
  if ($('simMaxTimeSysVal')) $('simMaxTimeSysVal').textContent = data.maxTimeSystem.toFixed(2);
  $('simTotalSimVal').textContent = data.totalSimulationTime.toFixed(2);
  $('simWaitedVal').textContent = `${data.customersWaitedCount} / ${data.customerCount}`;
  $('simWaitedPct').textContent = `(${data.customersWaitedPercent.toFixed(1)}%)`;

  $('simAvgInterArrVal').textContent = data.avgInterArrivalTime.toFixed(2);
  $('simAvgSvcVal').textContent = data.avgServiceTime.toFixed(2);
  const totalIdle = data.serverStats.reduce((acc, s) => acc + s.idleTime, 0);
  $('simIdleTotalVal').textContent = totalIdle.toFixed(2);
  $('simThroughputCard').textContent = data.throughput.toFixed(4);

  // Multi-Replication Summary
  renderReplicationSection(data);

  // Priority List
  const prioList = $('simPriorityList');
  if (data.priorityStats && data.priorityStats.length > 0) {
    prioList.innerHTML = data.priorityStats.map((p) => `
      <div class="prio-stat-item">
        <span class="prio-badge prio-${p.priority}">${p.priorityName} (P${p.priority})</span>
        <span>Count: <strong>${p.count}</strong></span>
        <span>Avg Wait: <strong>${p.avgWaitQueue.toFixed(2)} ${data.timeUnit.slice(0, -1)}</strong></span>
        <span>Avg Turnaround: <strong>${p.avgTimeSystem.toFixed(2)} ${data.timeUnit.slice(0, -1)}</strong></span>
      </div>
    `).join('');
  } else {
    prioList.innerHTML = '<p class="sim-hint">FCFS discipline active: All customers served in arrival order.</p>';
  }

  // Simulation Trace Table
  renderTraceTable(data.rows, data.timeUnit);

  // 5 Compulsory Visualizations
  renderGanttChart(data.rows, data.servers, data.totalSimulationTime, data.priorityMode.includes('Priority'), data.timeUnit);
  renderWaitingTimeGraph(data.rows, data.timeUnit);
  renderInterArrivalGraph(data.rows, data.timeUnit);
  renderTurnaroundGraph(data.rows, data.timeUnit);
  renderQueueStepGraph(data.queueStepHistory, data.totalSimulationTime, data.avgQueueLength, data.timeUnit);

  panel.scrollIntoView({ behavior: 'smooth', block: 'start' });
}

function renderReplicationSection(data) {
  const sec = $('simRepSection');
  const body = $('repTableBody');
  const summary = $('simRepSummaryText');
  if (!sec || !body) return;

  if (!data.replicationResults || data.replicationResults.length <= 1 || !data.replicationStats) {
    sec.hidden = true;
    return;
  }

  const rs = data.replicationStats;
  sec.hidden = false;
  summary.textContent = `${rs.count} replications | Mean d̂ = ${rs.meanDelayQueue.toFixed(4)} ± ${rs.ciHalfDelayQueue.toFixed(4)} (95% CI, SD = ${rs.sdDelayQueue.toFixed(4)}) | Mean q̂ = ${rs.meanQueueLength.toFixed(4)} | Mean û = ${(rs.meanUtilization * 100).toFixed(1)}%`;

  body.innerHTML = data.replicationResults.map((r) => `
    <tr>
      <td><strong>Rep ${r.replication}</strong></td>
      <td>${r.customersDelayed}</td>
      <td>${r.totalTime.toFixed(2)}</td>
      <td><strong>${r.avgDelayQueue.toFixed(4)}</strong></td>
      <td>${r.avgQueueLength.toFixed(4)}</td>
      <td>${r.avgTimeSystem.toFixed(4)}</td>
      <td>${(r.utilization * 100).toFixed(1)}%</td>
    </tr>
  `).join('');
}

function renderTheoryComparison(data) {
  const box = $('simTheoryAlert');
  if (!box) return;

  if (data.theoreticalRho === null || data.theoreticalRho === undefined) {
    box.innerHTML = `<span class="theory-title">ℹ️ Discrete Simulation Completed:</span> ${data.customerCount} vehicles simulated across ${data.servers} server(s).`;
    box.className = 'sim-theory-alert';
    return;
  }

  const theoRho = data.theoreticalRho;
  const simUtil = data.simulatedUtilization;

  const prioNote = data.priorityMode.includes('Priority')
    ? `<p style="margin:6px 0 0;font-size:0.78rem;opacity:0.85;">Note: Theoretical values represent FCFS/FIFO steady state; non-preemptive priority reduces High-priority delays while shifting waiting time to Lower-priority vehicles.</p>`
    : '';

  if (!data.isTheoreticalStable || theoRho >= 1.0) {
    box.className = 'sim-theory-alert alert-unstable';
    box.innerHTML = `
      <div class="theory-title">⚠️ Theoretical Overload Alert (ρ = ${theoRho.toFixed(4)} ≥ 1.0)</div>
      <p>In steady-state theory, arrival rate exceeds total server capacity. The theoretical queue grows indefinitely (Lq → ∞). In this finite-horizon run (T = ${data.totalSimulationTime.toFixed(2)}), simulated utilization was ${(simUtil * 100).toFixed(1)}% and max queue reached ${data.maxQueueLength} vehicles.</p>
    `;
  } else {
    box.className = 'sim-theory-alert alert-stable';
    const dMean = data.replicationStats ? data.replicationStats.meanDelayQueue : data.avgWaitQueue;
    const qMean = data.replicationStats ? data.replicationStats.meanQueueLength : data.avgQueueLength;
    const wMean = data.replicationStats ? data.replicationStats.meanTimeSystem : data.avgTimeSystem;
    const repLabel = data.replications > 1 ? ` (${data.replications}-Rep Mean for Lq/Wq/W)` : ' (Rep 1)';
    box.innerHTML = `
      <div class="theory-title">⚖️ Theory (Steady-State) vs Simulation${repLabel} (ρ_theo = ${theoRho.toFixed(4)})</div>
      <div class="theory-grid">
        <span>Theoretical Lq: <strong>${data.theoreticalLq ? data.theoreticalLq.toFixed(3) : '—'}</strong> vs Simulated q̂: <strong>${qMean.toFixed(3)}</strong></span>
        <span>Theoretical Wq: <strong>${data.theoreticalWq ? data.theoreticalWq.toFixed(3) : '—'}</strong> vs Simulated d̂: <strong>${dMean.toFixed(3)}</strong></span>
        <span>Theoretical L: <strong>${data.theoreticalL ? data.theoreticalL.toFixed(3) : '—'}</strong> vs Simulated ℓ̂ (Rep 1): <strong>${data.avgNumberSystem.toFixed(3)}</strong></span>
        <span>Theoretical W: <strong>${data.theoreticalW ? data.theoreticalW.toFixed(3) : '—'}</strong> vs Simulated ŵ: <strong>${wMean.toFixed(3)}</strong></span>
      </div>
      ${prioNote}
    `;
  }
}

function renderTraceTable(rows, timeUnit) {
  const tbody = $('traceTableBody');
  if (!tbody) return;

  const displayRows = rows.length > 150 ? rows.slice(0, 150) : rows;
  const html = displayRows.map((r) => {
    const pBadge = `<span class="prio-badge prio-${r.priority}">${r.priorityName}</span>`;
    const rArr = r.randomArrival !== null && r.randomArrival !== undefined ? r.randomArrival.toFixed(4) : '—';
    const rSvc = r.randomService !== null && r.randomService !== undefined ? r.randomService.toFixed(4) : '—';
    const srvCell = r.assignedServer > 0 ? `<span class="server-tag">Pump ${r.assignedServer}</span>` : `<span class="server-tag">—</span>`;
    const statusCls = r.status === 'Completed' ? 'status-done' : (r.status === 'In Service' ? 'status-active' : 'status-wait');

    return `
      <tr>
        <td><strong>${r.customerId}</strong></td>
        <td>${rArr}</td>
        <td>${r.interArrivalTime.toFixed(2)}</td>
        <td><strong>${r.arrivalTime.toFixed(2)}</strong></td>
        <td>${rSvc}</td>
        <td>${r.serviceTime > 0 ? r.serviceTime.toFixed(2) : '—'}</td>
        <td>${pBadge}</td>
        <td>${srvCell}</td>
        <td>${r.status === 'In Queue' ? '—' : r.serviceStartTime.toFixed(2)}</td>
        <td><strong>${r.status === 'In Queue' ? '—' : r.serviceEndTime.toFixed(2)}</strong></td>
        <td>${r.timeInSystem.toFixed(2)}</td>
        <td><strong style="color: ${r.waitInQueue > 0 ? '#fbbf24' : '#10b981'}">${r.waitInQueue.toFixed(2)}</strong></td>
        <td>${r.serverIdleTime.toFixed(2)}</td>
        <td><span class="trace-status ${statusCls}">${escapeHtml(r.status)}</span></td>
      </tr>
    `;
  }).join('');

  tbody.innerHTML = html;
  const truncNote = rows.length > 150 ? ` — showing first 150 of ${rows.length} rows` : '';
  $('traceSubTitle').textContent = `(${rows.length} vehicles, times in ${timeUnit}${truncNote})`;
}

function copyTraceTable() {
  const table = $('traceTable');
  if (!table) return;

  let text = '';
  for (let row of table.rows) {
    let rowText = [];
    for (let cell of row.cells) {
      rowText.push(cell.innerText.trim());
    }
    text += rowText.join('\t') + '\n';
  }

  navigator.clipboard.writeText(text).then(() => {
    alert('✓ Simulation Trace Table copied to clipboard!');
  }).catch(() => {
    alert('Unable to copy table automatically.');
  });
}

async function loadPresetSimulator() {
  try {
    const res = await fetch('/api/petrol-data');
    const preset = await res.json();
    simState.model = 'GG1';
    document.querySelectorAll('.model-toggle-btn').forEach((b) => {
      b.classList.toggle('active', b.dataset.simModel === 'GG1');
    });

    $('simServers').value = '1';
    if ($('simStoppingRule')) $('simStoppingRule').value = 'CustomersCompleted';
    $('simCustomerCount').value = '15';
    if ($('simFirstArrival')) $('simFirstArrival').value = 'AfterFirstInterArrival';
    if ($('simServerRule')) $('simServerRule').value = 'LowestId';
    if ($('simReplications')) $('simReplications').value = '1';
    if ($('simDelayThreshold')) $('simDelayThreshold').value = '60';
    updateStoppingRuleInputs();

    simState.timeUnit = 'seconds';
    $('simTimeUnitGroup').querySelectorAll('.btn-toggle').forEach((b) => {
      b.classList.toggle('active', b.dataset.unit === 'seconds');
    });

    $('simArrDist').value = 'Empirical';
    $('simArrValue').value = preset.interArrival.meanSec.toFixed(2);
    $('simArrParamB').value = preset.interArrival.sdSec.toFixed(2);

    $('simSvcDist').value = 'Empirical';
    $('simSvcValue').value = preset.service.meanSec.toFixed(2);
    $('simSvcParamB').value = preset.service.sdSec.toFixed(2);

    updateDistExtraFields();
    updateSimLabels();
    await handleRunSimulation();
  } catch (err) {
    alert('Failed to load empirical simulator preset: ' + err.message);
  }
}

async function loadLawPresetSimulator() {
  try {
    simState.model = 'MM1';
    document.querySelectorAll('.model-toggle-btn').forEach((b) => {
      b.classList.toggle('active', b.dataset.simModel === 'MM1');
    });

    $('simServers').value = '1';
    if ($('simStoppingRule')) $('simStoppingRule').value = 'DelaysCompleted';
    $('simCustomerCount').value = '1000';
    if ($('simFirstArrival')) $('simFirstArrival').value = 'AfterFirstInterArrival';
    if ($('simServerRule')) $('simServerRule').value = 'LowestId';
    if ($('simReplications')) $('simReplications').value = '10';
    if ($('simDelayThreshold')) $('simDelayThreshold').value = '1';
    if ($('simSeed')) $('simSeed').value = '42';
    updateStoppingRuleInputs();

    simState.timeUnit = 'minutes';
    $('simTimeUnitGroup').querySelectorAll('.btn-toggle').forEach((b) => {
      b.classList.toggle('active', b.dataset.unit === 'minutes');
    });

    $('simArrDist').value = 'Exponential';
    $('simArrValue').value = '1';
    $('simSvcDist').value = 'Exponential';
    $('simSvcValue').value = '0.5';

    updateDistExtraFields();
    updateSimLabels();
    await handleRunSimulation();
  } catch (err) {
    alert('Failed to load Law textbook preset: ' + err.message);
  }
}

function clearSimulator() {
  $('simArrValue').value = '';
  $('simSvcValue').value = '';
  $('simSeed').value = '';
  $('simResultPanel').hidden = true;
}

// ----------------------------------------------------------------------------
// MANDATORY 5 VISUALIZATIONS (Gantt Chart & 4 Graphs)
// ----------------------------------------------------------------------------

// 1. Dynamic Gantt Chart (Lanes 1..c, priority color-coding, idle intervals)
function renderGanttChart(rows, servers, totalSimTime, isPriority, timeUnit) {
  const container = $('ganttChart');
  if (!container) return;

  if (totalSimTime <= 0) totalSimTime = 1;
  const uAbbr = (timeUnit || 'seconds').slice(0, 1);
  const serviceRows = rows.filter((r) => r.assignedServer > 0);
  const capped = serviceRows.length > 150;
  const visibleRows = capped ? serviceRows.slice(0, 150) : serviceRows;
  const maxShownTime = capped && visibleRows.length > 0
    ? Math.max(...visibleRows.map((r) => Math.min(totalSimTime, r.serviceEndTime)), 1)
    : totalSimTime;

  let html = '<div class="gantt-lanes">';
  for (let s = 1; s <= servers; s++) {
    const sRows = visibleRows.filter((r) => r.assignedServer === s).sort((a, b) => a.serviceStartTime - b.serviceStartTime);
    html += `
      <div class="gantt-lane">
        <div class="gantt-lane-label">Pump ${s}</div>
        <div class="gantt-track">
    `;

    let lastEnd = 0.0;
    for (let r of sRows) {
      const effectiveEnd = Math.min(maxShownTime, r.serviceEndTime);
      if (effectiveEnd <= r.serviceStartTime) continue;

      if (r.serviceStartTime > lastEnd + 0.01) {
        const idleStart = lastEnd;
        const idleEnd = r.serviceStartTime;
        const leftPct = (idleStart / maxShownTime) * 100;
        const widthPct = Math.max(0.5, ((idleEnd - idleStart) / maxShownTime) * 100);
        html += `<div class="gantt-idle-bar" style="left: ${leftPct.toFixed(2)}%; width: ${widthPct.toFixed(2)}%;" title="Pump ${s} Idle: ${(idleEnd - idleStart).toFixed(1)}${uAbbr} [${idleStart.toFixed(1)} - ${idleEnd.toFixed(1)}]">idle</div>`;
      }

      const leftPct = (r.serviceStartTime / maxShownTime) * 100;
      const widthPct = Math.max(1.2, ((effectiveEnd - r.serviceStartTime) / maxShownTime) * 100);
      const prioClass = isPriority ? `bar-prio-${r.priority}` : (s % 2 === 1 ? 'bar-p1' : 'bar-p2');

      html += `
        <div class="gantt-bar ${prioClass}" style="left: ${leftPct.toFixed(2)}%; width: ${widthPct.toFixed(2)}%;" title="C${r.customerId} (${r.priorityName}, ${r.status}): Start ${r.serviceStartTime.toFixed(2)}, End ${effectiveEnd.toFixed(2)}, Wait ${r.waitInQueue.toFixed(2)}">
          <span class="bar-label">C${r.customerId} (${(effectiveEnd - r.serviceStartTime).toFixed(1)}${uAbbr})</span>
        </div>
      `;
      lastEnd = effectiveEnd;
    }

    html += `
        </div>
      </div>
    `;
  }
  html += '</div>';

  // Dynamic Time Scale
  const ticks = [0, 0.25, 0.5, 0.75, 1.0].map((f) => (maxShownTime * f).toFixed(1) + uAbbr);
  html += `
    <div class="gantt-scale">
      <div class="gantt-lane-label" style="opacity: 0;">Time</div>
      <div class="gantt-ticks">
        ${ticks.map((t) => `<span>${t}</span>`).join('')}
      </div>
    </div>
  `;
  if (capped) {
    html += `<p class="sim-hint" style="margin:6px 0 0;">Showing first 150 vehicles on Gantt timeline (up to ${maxShownTime.toFixed(1)}${uAbbr}); summary metrics cover full horizon T = ${totalSimTime.toFixed(2)}${uAbbr}.</p>`;
  }

  container.innerHTML = html;
}

// 2. Waiting Time Graph (X: Arrival Clock, Y: Waiting Time)
function renderWaitingTimeGraph(rows, timeUnit) {
  const points = rows.map((r) => ({
    x: r.arrivalTime,
    y: r.waitInQueue,
    label: `C${r.customerId}: Arr ${r.arrivalTime.toFixed(2)}, Wait ${r.waitInQueue.toFixed(2)}`
  }));
  renderSvgGraph('waitGraphContainer', points, 'Arrival Clock (' + timeUnit + ')', 'Delay in Queue (' + timeUnit + ')', '#fbbf24', false);
}

// 3. Inter-arrival Graph (X: Arrival Clock, Y: Inter-arrival Duration)
function renderInterArrivalGraph(rows, timeUnit) {
  const points = rows.map((r) => ({
    x: r.arrivalTime,
    y: r.interArrivalTime,
    label: `C${r.customerId}: Arr ${r.arrivalTime.toFixed(2)}, IA ${r.interArrivalTime.toFixed(2)}`
  }));
  renderSvgGraph('iaGraphContainer', points, 'Arrival Clock (' + timeUnit + ')', 'Inter-Arrival Time (' + timeUnit + ')', '#38bdf8', false);
}

// 4. Turnaround Time Graph (X: Arrival Clock, Y: Turnaround Time)
function renderTurnaroundGraph(rows, timeUnit) {
  const points = rows.map((r) => ({
    x: r.arrivalTime,
    y: r.timeInSystem,
    label: `C${r.customerId}: Arr ${r.arrivalTime.toFixed(2)}, System Time ${r.timeInSystem.toFixed(2)}`
  }));
  renderSvgGraph('turnaroundGraphContainer', points, 'Arrival Clock (' + timeUnit + ')', 'Time in System (' + timeUnit + ')', '#a78bfa', false);
}

// 5. Queue Length Step Graph (X: Sim Clock, Y: Waiting Customers Q(t) excluding in-service)
function renderQueueStepGraph(steps, totalSimTime, avgLq, timeUnit) {
  const uAbbr = (timeUnit || 'seconds').slice(0, 1);
  const points = steps.map((s) => ({
    x: s.time,
    y: s.queueLength,
    label: `Clock: ${s.time.toFixed(2)}${uAbbr}, Queue: ${s.queueLength} veh`
  }));
  renderSvgGraph('queueStepGraphContainer', points, 'Simulation Clock (' + timeUnit + ')', 'Waiting Customers Q(t)', '#ef4444', true, avgLq);
}

// General High-DPI SVG Chart Renderer
function renderSvgGraph(containerId, points, xLabel, yLabel, strokeColor, isStep, benchmarkValue) {
  const container = $(containerId);
  if (!container) return;

  const width = 540;
  const height = 210;
  const padLeft = 52;
  const padRight = 24;
  const padTop = 24;
  const padBottom = 42;

  const plotW = width - padLeft - padRight;
  const plotH = height - padTop - padBottom;

  const maxX = Math.max(1, Math.max(...points.map((p) => p.x)));
  const maxY = Math.max(1, Math.max(...points.map((p) => p.y)));

  const scaleX = (x) => padLeft + (x / maxX) * plotW;
  const scaleY = (y) => padTop + plotH - (y / maxY) * plotH;

  // Gridlines and Y ticks
  let yTicks = [0, maxY * 0.5, maxY];
  let xTicks = [0, maxX * 0.5, maxX];

  let svg = `<svg class="chart-svg" viewBox="0 0 ${width} ${height}" xmlns="http://www.w3.org/2000/svg">`;

  // Background Grid Lines
  for (let yt of yTicks) {
    const yPos = scaleY(yt);
    svg += `<line x1="${padLeft}" y1="${yPos}" x2="${width - padRight}" y2="${yPos}" stroke="rgba(255,255,255,0.08)" stroke-dasharray="3,3" />`;
    svg += `<text x="${padLeft - 8}" y="${yPos + 4}" fill="#8493af" font-size="10" text-anchor="end">${yt.toFixed(1)}</text>`;
  }

  for (let xt of xTicks) {
    const xPos = scaleX(xt);
    svg += `<line x1="${xPos}" y1="${padTop}" x2="${xPos}" y2="${padTop + plotH}" stroke="rgba(255,255,255,0.06)" />`;
    svg += `<text x="${xPos}" y="${height - padBottom + 16}" fill="#8493af" font-size="10" text-anchor="middle">${xt.toFixed(1)}</text>`;
  }

  // Axes lines
  svg += `<line x1="${padLeft}" y1="${padTop + plotH}" x2="${width - padRight}" y2="${padTop + plotH}" stroke="rgba(255,255,255,0.3)" stroke-width="1.5" />`;
  svg += `<line x1="${padLeft}" y1="${padTop}" x2="${padLeft}" y2="${padTop + plotH}" stroke="rgba(255,255,255,0.3)" stroke-width="1.5" />`;

  // Axis Labels
  svg += `<text x="${padLeft + plotW / 2}" y="${height - 8}" fill="#cbd5e1" font-size="11" font-weight="600" text-anchor="middle">${escapeHtml(xLabel)}</text>`;
  svg += `<text transform="rotate(-90)" x="${-(padTop + plotH / 2)}" y="16" fill="#cbd5e1" font-size="11" font-weight="600" text-anchor="middle">${escapeHtml(yLabel)}</text>`;

  // Draw Path & Area
  let pathD = '';
  let areaD = '';

  if (isStep && points.length > 0) {
    // Step Chart Geometry: L(x_i, y_{i-1}) -> L(x_i, y_i)
    pathD = `M ${scaleX(points[0].x)} ${scaleY(points[0].y)}`;
    areaD = `M ${scaleX(points[0].x)} ${padTop + plotH} L ${scaleX(points[0].x)} ${scaleY(points[0].y)}`;

    for (let i = 1; i < points.length; i++) {
      const prevX = scaleX(points[i - 1].x);
      const currX = scaleX(points[i].x);
      const prevY = scaleY(points[i - 1].y);
      const currY = scaleY(points[i].y);

      pathD += ` H ${currX} V ${currY}`;
      areaD += ` H ${currX} V ${currY}`;
    }
    const lastX = scaleX(points[points.length - 1].x);
    areaD += ` L ${lastX} ${padTop + plotH} Z`;
  } else if (points.length > 0) {
    // Smooth connected line
    pathD = `M ${scaleX(points[0].x)} ${scaleY(points[0].y)}`;
    areaD = `M ${scaleX(points[0].x)} ${padTop + plotH} L ${scaleX(points[0].x)} ${scaleY(points[0].y)}`;
    for (let i = 1; i < points.length; i++) {
      const px = scaleX(points[i].x);
      const py = scaleY(points[i].y);
      pathD += ` L ${px} ${py}`;
      areaD += ` L ${px} ${py}`;
    }
    const lastX = scaleX(points[points.length - 1].x);
    areaD += ` L ${lastX} ${padTop + plotH} Z`;
  }

  // Area Shading
  if (areaD) {
    svg += `<path d="${areaD}" fill="${strokeColor}" fill-opacity="0.12" />`;
  }

  // Stroke Line
  if (pathD) {
    svg += `<path d="${pathD}" fill="none" stroke="${strokeColor}" stroke-width="2.2" stroke-linejoin="round" />`;
  }

  // Data Dots (skip individual markers if > 150 points for responsive rendering)
  if (points.length <= 150) {
    for (let pt of points) {
      const cx = scaleX(pt.x);
      const cy = scaleY(pt.y);
      svg += `
        <circle cx="${cx}" cy="${cy}" r="3.5" fill="${strokeColor}" stroke="#0b1120" stroke-width="1.5">
          <title>${escapeHtml(pt.label)}</title>
        </circle>
      `;
    }
  }

  // Benchmark line for Time-Weighted Average Queue Length (Lq)
  if (benchmarkValue !== undefined && benchmarkValue !== null) {
    const bY = scaleY(benchmarkValue);
    svg += `
      <line x1="${padLeft}" y1="${bY}" x2="${width - padRight}" y2="${bY}" stroke="#ffd500" stroke-width="1.8" stroke-dasharray="5,4" />
      <text x="${width - padRight - 6}" y="${bY - 6}" fill="#ffd500" font-size="10" font-weight="700" text-anchor="end">Avg Lq = ${benchmarkValue.toFixed(3)}</text>
    `;
  }

  svg += '</svg>';
  container.innerHTML = svg;
}

function escapeHtml(str) {
  if (!str) return '';
  return String(str)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#039;');
}
