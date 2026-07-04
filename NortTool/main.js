(function () {
  'use strict';

  const LANE_COUNT = 3;
  let CELL_W = 80;
  const CELL_H = 32;
  const ROW_HEADER_W = 90;

  function recalcCellWidth() {
    const available = container.clientWidth - ROW_HEADER_W;
    CELL_W = Math.max(60, Math.floor(available / LANE_COUNT));
  }
  const NOTE_NAMES = ['空', 'ノーツ', '壁', 'NGノーツ', 'ホールド開始', 'ホールド中継', 'ホールド終了'];
  const TOOL_NAMES = ['消しゴム', 'ノーツ', '壁', 'NGノーツ', 'ホールド'];

  const NOTE_COLORS = {
    0: null,
    1: '#3b82f6',
    2: '#6b7280',
    3: '#ef4444',
    4: '#22c55e',
    5: '#16a34a',
    6: '#15803d',
  };

  const state = {
    bpm: 128,
    resolution: 4,
    offset: 0.0,
    lanes: LANE_COUNT,
    rows: 256,
    grid: [],
    selectedTool: 1,
    holdDraft: null,
    audioCtx: null,
    audioBuffer: null,
    audioSource: null,
    audioStartedAt: 0,
    audioPausedAt: 0,
    isPlaying: false,
    animFrameId: null,
    autoScroll: true,
  };

  function initGrid(rows) {
    state.grid = [];
    for (let r = 0; r < rows; r++) {
      state.grid.push([0, 0, 0]);
    }
    state.rows = rows;
  }

  function resizeGrid(newRows) {
    while (state.grid.length < newRows) {
      state.grid.push([0, 0, 0]);
    }
    if (state.grid.length > newRows) {
      state.grid.length = newRows;
    }
    state.rows = newRows;
  }

  function secondsPerRow() {
    return (60 / state.bpm) / state.resolution;
  }

  function rowToTime(r) {
    return r * secondsPerRow() + state.offset;
  }

  // --- Canvas rendering ---
  const canvas = document.getElementById('grid-canvas');
  const ctx = canvas.getContext('2d');
  const container = document.getElementById('grid-container');

  function totalCanvasWidth() {
    return ROW_HEADER_W + LANE_COUNT * CELL_W;
  }

  // Spacer div drives the scrollbar; canvas stays viewport-sized
  const spacer = document.createElement('div');
  spacer.style.width = '0';
  spacer.style.pointerEvents = 'none';
  spacer.style.visibility = 'hidden';
  container.appendChild(spacer);

  function updateSpacer() {
    spacer.style.height = (state.rows * CELL_H) + 'px';
  }

  function resizeCanvas() {
    const dpr = window.devicePixelRatio || 1;
    const w = totalCanvasWidth();
    const h = container.clientHeight;
    canvas.width = w * dpr;
    canvas.height = h * dpr;
    canvas.style.width = w + 'px';
    canvas.style.height = h + 'px';
    canvas.style.position = 'sticky';
    canvas.style.top = '0';
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    updateSpacer();
  }

  function drawGrid() {
    const w = totalCanvasWidth();
    const viewH = container.clientHeight;
    ctx.clearRect(0, 0, w, viewH);

    const scrollTop = container.scrollTop;
    const firstRow = Math.max(0, Math.floor(scrollTop / CELL_H));
    const lastRow = Math.min(state.rows - 1, Math.ceil((scrollTop + viewH) / CELL_H));

    for (let r = firstRow; r <= lastRow; r++) {
      const y = r * CELL_H - scrollTop;
      const isBeatLine = r % state.resolution === 0;

      ctx.fillStyle = r % 2 === 0 ? '#1e1e3a' : '#1a1a30';
      ctx.fillRect(0, y, w, CELL_H);

      if (isBeatLine) {
        ctx.fillStyle = '#2a2a50';
        ctx.fillRect(0, y, w, CELL_H);
      }

      ctx.fillStyle = '#888';
      ctx.font = '11px monospace';
      const timeSec = rowToTime(r);
      ctx.fillText(String(r).padStart(4, ' '), 4, y + 14);
      ctx.fillText(timeSec.toFixed(2) + 's', 4, y + 26);

      for (let l = 0; l < LANE_COUNT; l++) {
        const x = ROW_HEADER_W + l * CELL_W;
        const val = state.grid[r][l];

        ctx.strokeStyle = isBeatLine ? '#444470' : '#2a2a45';
        ctx.lineWidth = isBeatLine ? 1.5 : 0.5;
        ctx.strokeRect(x, y, CELL_W, CELL_H);

        if (val !== 0) {
          drawNote(x, y, val, l);
        }
      }
    }

    // Hold draft preview
    if (state.holdDraft) {
      const { lane, startRow } = state.holdDraft;
      const x = ROW_HEADER_W + lane * CELL_W;
      const y = startRow * CELL_H - scrollTop;
      ctx.strokeStyle = '#22c55e';
      ctx.lineWidth = 3;
      ctx.setLineDash([4, 4]);
      ctx.strokeRect(x + 2, y + 2, CELL_W - 4, CELL_H - 4);
      ctx.setLineDash([]);
    }

    // Playhead
    if (state.isPlaying || state.audioPausedAt > 0) {
      const currentTime = getCurrentTime();
      const playheadRow = (currentTime - state.offset) / secondsPerRow();
      const py = playheadRow * CELL_H - scrollTop;
      if (py >= -5 && py <= viewH + 5) {
        ctx.strokeStyle = '#ff6b35';
        ctx.lineWidth = 3;
        ctx.beginPath();
        ctx.moveTo(ROW_HEADER_W, py);
        ctx.lineTo(w, py);
        ctx.stroke();

        ctx.fillStyle = '#ff6b35';
        ctx.beginPath();
        ctx.moveTo(ROW_HEADER_W - 8, py - 6);
        ctx.lineTo(ROW_HEADER_W, py);
        ctx.lineTo(ROW_HEADER_W - 8, py + 6);
        ctx.fill();
      }
    }

    // Lane headers (always at top of viewport)
    const laneLabels = ['L', 'C', 'R'];
    ctx.fillStyle = 'rgba(22, 33, 62, 0.95)';
    ctx.fillRect(ROW_HEADER_W, 0, LANE_COUNT * CELL_W, 24);
    ctx.fillStyle = '#ccc';
    ctx.font = 'bold 13px sans-serif';
    for (let l = 0; l < LANE_COUNT; l++) {
      const lx = ROW_HEADER_W + l * CELL_W + CELL_W / 2;
      ctx.textAlign = 'center';
      ctx.fillText(laneLabels[l], lx, 16);
    }
    ctx.textAlign = 'start';
  }

  function drawNote(x, y, val, lane) {
    const color = NOTE_COLORS[val];
    if (!color) return;

    const pad = 3;
    if (val === 1) {
      // Normal note - rounded rect
      ctx.fillStyle = color;
      roundRect(ctx, x + pad, y + pad, CELL_W - pad * 2, CELL_H - pad * 2, 6);
      ctx.fill();
      ctx.fillStyle = '#fff';
      ctx.font = 'bold 14px sans-serif';
      ctx.textAlign = 'center';
      ctx.fillText('♪', x + CELL_W / 2, y + CELL_H / 2 + 5);
      ctx.textAlign = 'start';
    } else if (val === 2) {
      // Wall - hatched
      ctx.fillStyle = color;
      ctx.fillRect(x + pad, y + pad, CELL_W - pad * 2, CELL_H - pad * 2);
      ctx.strokeStyle = '#999';
      ctx.lineWidth = 1;
      for (let i = -CELL_W; i < CELL_W + CELL_H; i += 8) {
        ctx.beginPath();
        ctx.moveTo(x + pad + i, y + pad);
        ctx.lineTo(x + pad + i + CELL_H, y + CELL_H - pad);
        ctx.stroke();
      }
    } else if (val === 3) {
      // NG note
      ctx.fillStyle = color;
      roundRect(ctx, x + pad, y + pad, CELL_W - pad * 2, CELL_H - pad * 2, 6);
      ctx.fill();
      ctx.strokeStyle = '#fff';
      ctx.lineWidth = 2;
      const cx = x + CELL_W / 2, cy = y + CELL_H / 2;
      ctx.beginPath();
      ctx.moveTo(cx - 8, cy - 8); ctx.lineTo(cx + 8, cy + 8);
      ctx.moveTo(cx + 8, cy - 8); ctx.lineTo(cx - 8, cy + 8);
      ctx.stroke();
    } else if (val === 4) {
      // Hold start
      ctx.fillStyle = color;
      roundRect(ctx, x + pad, y + pad, CELL_W - pad * 2, CELL_H - pad * 2, 6);
      ctx.fill();
      ctx.fillStyle = '#fff';
      ctx.font = 'bold 11px sans-serif';
      ctx.textAlign = 'center';
      ctx.fillText('H▼', x + CELL_W / 2, y + CELL_H / 2 + 4);
      ctx.textAlign = 'start';
    } else if (val === 5) {
      // Hold middle
      ctx.fillStyle = color;
      const barW = 30;
      ctx.fillRect(x + (CELL_W - barW) / 2, y, barW, CELL_H);
    } else if (val === 6) {
      // Hold end
      ctx.fillStyle = color;
      roundRect(ctx, x + pad, y + pad, CELL_W - pad * 2, CELL_H - pad * 2, 6);
      ctx.fill();
      ctx.fillStyle = '#fff';
      ctx.font = 'bold 11px sans-serif';
      ctx.textAlign = 'center';
      ctx.fillText('H▲', x + CELL_W / 2, y + CELL_H / 2 + 4);
      ctx.textAlign = 'start';
    }
  }

  function roundRect(ctx, x, y, w, h, r) {
    ctx.beginPath();
    ctx.moveTo(x + r, y);
    ctx.lineTo(x + w - r, y);
    ctx.quadraticCurveTo(x + w, y, x + w, y + r);
    ctx.lineTo(x + w, y + h - r);
    ctx.quadraticCurveTo(x + w, y + h, x + w - r, y + h);
    ctx.lineTo(x + r, y + h);
    ctx.quadraticCurveTo(x, y + h, x, y + h - r);
    ctx.lineTo(x, y + r);
    ctx.quadraticCurveTo(x, y, x + r, y);
    ctx.closePath();
  }

  // --- Audio ---
  function initAudioContext() {
    if (!state.audioCtx) {
      state.audioCtx = new (window.AudioContext || window.webkitAudioContext)();
    }
  }

  function loadAudioFile(file) {
    initAudioContext();
    const reader = new FileReader();
    reader.onload = function (e) {
      state.audioCtx.decodeAudioData(e.target.result, function (buffer) {
        state.audioBuffer = buffer;
        document.getElementById('audio-file-label').textContent = file.name;
        showToast('音声ファイルを読み込みました');

        const duration = buffer.duration;
        const neededRows = Math.ceil((duration - state.offset) / secondsPerRow()) + 16;
        if (neededRows > state.rows) {
          resizeGrid(neededRows);
          document.getElementById('row-count-input').value = state.rows;
          updateSpacer();
          drawGrid();
        }
      }, function () {
        showToast('音声ファイルのデコードに失敗しました');
      });
    };
    reader.readAsArrayBuffer(file);
  }

  function playAudio() {
    if (!state.audioBuffer) {
      showToast('音声ファイルを読み込んでください');
      return;
    }
    initAudioContext();
    if (state.audioCtx.state === 'suspended') {
      state.audioCtx.resume();
    }
    stopAudioSource();

    const source = state.audioCtx.createBufferSource();
    source.buffer = state.audioBuffer;
    source.connect(state.audioCtx.destination);

    const offset = state.audioPausedAt;
    source.start(0, offset);
    state.audioSource = source;
    state.audioStartedAt = state.audioCtx.currentTime - offset;
    state.isPlaying = true;

    source.onended = function () {
      if (state.isPlaying) {
        state.isPlaying = false;
        state.audioPausedAt = 0;
        cancelAnimationFrame(state.animFrameId);
        drawGrid();
      }
    };

    startPlayheadAnimation();
  }

  function pauseAudio() {
    if (!state.isPlaying) return;
    state.audioPausedAt = getCurrentTime();
    stopAudioSource();
    state.isPlaying = false;
    cancelAnimationFrame(state.animFrameId);
    drawGrid();
  }

  function stopAudio() {
    stopAudioSource();
    state.isPlaying = false;
    state.audioPausedAt = 0;
    cancelAnimationFrame(state.animFrameId);
    drawGrid();
  }

  function stopAudioSource() {
    if (state.audioSource) {
      try { state.audioSource.stop(); } catch (e) { /* ignore */ }
      state.audioSource = null;
    }
  }

  function getCurrentTime() {
    if (state.isPlaying && state.audioCtx) {
      return state.audioCtx.currentTime - state.audioStartedAt;
    }
    return state.audioPausedAt;
  }

  function startPlayheadAnimation() {
    function tick() {
      if (!state.isPlaying) return;
      drawGrid();

      if (state.autoScroll) {
        const currentTime = getCurrentTime();
        const playheadRow = (currentTime - state.offset) / secondsPerRow();
        const py = playheadRow * CELL_H;
        const viewH = container.clientHeight;
        const scrollTop = container.scrollTop;
        if (py < scrollTop || py > scrollTop + viewH - 60) {
          container.scrollTop = py - viewH / 3;
        }
      }

      updateStatus();
      state.animFrameId = requestAnimationFrame(tick);
    }
    state.animFrameId = requestAnimationFrame(tick);
  }

  // --- Editing ---
  function hitTest(clientX, clientY) {
    const rect = canvas.getBoundingClientRect();
    const x = clientX - rect.left;
    const y = clientY - rect.top + container.scrollTop;

    if (x < ROW_HEADER_W) return null;
    const lane = Math.floor((x - ROW_HEADER_W) / CELL_W);
    const row = Math.floor(y / CELL_H);
    if (lane < 0 || lane >= LANE_COUNT || row < 0 || row >= state.rows) return null;
    return { row, lane };
  }

  function placeNote(row, lane) {
    const tool = state.selectedTool;

    if (tool === 4) {
      // Hold tool
      if (!state.holdDraft) {
        state.holdDraft = { lane, startRow: row };
        updateStatus();
        drawGrid();
        return;
      }

      const draft = state.holdDraft;
      state.holdDraft = null;

      if (draft.lane !== lane) {
        showToast('ホールドは同一レーン内で配置してください');
        drawGrid();
        return;
      }

      let startRow = draft.startRow;
      let endRow = row;
      if (startRow === endRow) {
        showToast('始点と終点は異なる行にしてください');
        drawGrid();
        return;
      }
      if (startRow > endRow) {
        [startRow, endRow] = [endRow, startRow];
      }

      // Place hold
      state.grid[startRow][lane] = 4;
      for (let r = startRow + 1; r < endRow; r++) {
        state.grid[r][lane] = 5;
      }
      state.grid[endRow][lane] = 6;
      drawGrid();
      return;
    }

    // Check if clicking on a hold segment -> delete entire hold
    const currentVal = state.grid[row][lane];
    if (currentVal >= 4 && currentVal <= 6) {
      deleteHold(row, lane);
      drawGrid();
      return;
    }

    if (tool === 0) {
      state.grid[row][lane] = 0;
    } else {
      // Toggle
      if (state.grid[row][lane] === tool) {
        state.grid[row][lane] = 0;
      } else {
        state.grid[row][lane] = tool;
      }
    }
    drawGrid();
  }

  function deleteHold(row, lane) {
    // Find the full hold range
    let start = row;
    while (start > 0 && (state.grid[start - 1][lane] === 4 || state.grid[start - 1][lane] === 5)) {
      start--;
    }
    let end = row;
    while (end < state.rows - 1 && (state.grid[end + 1][lane] === 5 || state.grid[end + 1][lane] === 6)) {
      end++;
    }
    for (let r = start; r <= end; r++) {
      if (state.grid[r][lane] >= 4 && state.grid[r][lane] <= 6) {
        state.grid[r][lane] = 0;
      }
    }
  }

  // --- CSV Export/Import ---
  function exportCSV() {
    let lastNonEmpty = -1;
    for (let r = state.grid.length - 1; r >= 0; r--) {
      if (state.grid[r].some(v => v !== 0)) {
        lastNonEmpty = r;
        break;
      }
    }

    let csv = '';
    csv += '# bpm=' + state.bpm + '\n';
    csv += '# resolution=' + state.resolution + '\n';
    csv += '# offset=' + state.offset + '\n';
    csv += '# lanes=3\n';

    const end = lastNonEmpty + 1;
    for (let r = 0; r < end; r++) {
      csv += state.grid[r].join(',') + '\n';
    }

    const blob = new Blob([csv], { type: 'text/csv' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'chart_bpm' + state.bpm + '.csv';
    a.click();
    URL.revokeObjectURL(url);
    showToast('CSVを書き出しました');
  }

  function importCSV(file) {
    const reader = new FileReader();
    reader.onload = function (e) {
      const text = e.target.result;
      const lines = text.split('\n');
      let newBpm = state.bpm;
      let newRes = state.resolution;
      let newOffset = state.offset;
      const dataRows = [];

      for (const line of lines) {
        const trimmed = line.trim();
        if (!trimmed) continue;
        if (trimmed.startsWith('#')) {
          const match = trimmed.match(/^#\s*(\w+)=([\d.]+)/);
          if (match) {
            const key = match[1];
            const val = parseFloat(match[2]);
            if (key === 'bpm' && val > 0) newBpm = val;
            if (key === 'resolution' && val > 0) newRes = val;
            if (key === 'offset') newOffset = val;
          }
          continue;
        }
        const parts = trimmed.split(',');
        if (parts.length >= 3) {
          const row = parts.slice(0, 3).map(v => {
            const n = parseInt(v, 10);
            return (n >= 0 && n <= 6) ? n : 0;
          });
          dataRows.push(row);
        }
      }

      state.bpm = newBpm;
      state.resolution = newRes;
      state.offset = newOffset;

      document.getElementById('bpm-input').value = newBpm;
      document.getElementById('resolution-select').value = newRes;
      document.getElementById('offset-input').value = newOffset;

      const rowCount = Math.max(dataRows.length + 32, 64);
      initGrid(rowCount);
      for (let r = 0; r < dataRows.length; r++) {
        state.grid[r] = dataRows[r];
      }
      state.rows = rowCount;
      document.getElementById('row-count-input').value = rowCount;

      updateSpacer();
      drawGrid();
      showToast('CSVを読み込みました (' + dataRows.length + '行)');
    };
    reader.readAsText(file);
  }

  // --- Status bar ---
  function updateStatus() {
    const t = getCurrentTime();
    document.getElementById('status-time').textContent = '時刻: ' + t.toFixed(3) + 's';
    const r = Math.floor((t - state.offset) / secondsPerRow());
    document.getElementById('status-row').textContent = '行: ' + Math.max(0, r);
    document.getElementById('status-tool').textContent = 'ツール: ' + TOOL_NAMES[state.selectedTool === 4 ? 4 : state.selectedTool];
    document.getElementById('status-hold').textContent = state.holdDraft
      ? 'ホールド始点: 行' + state.holdDraft.startRow + ' レーン' + state.holdDraft.lane
      : '';
  }

  // --- Toast ---
  function showToast(msg) {
    const el = document.getElementById('toast');
    el.textContent = msg;
    el.classList.add('show');
    setTimeout(() => el.classList.remove('show'), 2000);
  }

  // --- Event bindings ---
  function bindEvents() {
    // BPM
    document.getElementById('bpm-input').addEventListener('change', function () {
      const v = parseFloat(this.value);
      if (v >= 40 && v <= 300) {
        state.bpm = v;
        drawGrid();
      } else {
        this.value = state.bpm;
      }
    });

    // Resolution
    document.getElementById('resolution-select').addEventListener('change', function () {
      state.resolution = parseInt(this.value, 10);
      drawGrid();
    });

    // Offset
    document.getElementById('offset-input').addEventListener('change', function () {
      state.offset = parseFloat(this.value) || 0;
      drawGrid();
    });

    // Row count
    document.getElementById('apply-rows-btn').addEventListener('click', function () {
      const v = parseInt(document.getElementById('row-count-input').value, 10);
      if (v >= 16 && v <= 9999) {
        resizeGrid(v);
        updateSpacer();
        drawGrid();
      }
    });

    // Audio
    document.getElementById('audio-load-btn').addEventListener('click', function () {
      document.getElementById('audio-file-input').click();
    });
    document.getElementById('audio-file-input').addEventListener('change', function () {
      if (this.files[0]) loadAudioFile(this.files[0]);
    });
    document.getElementById('play-btn').addEventListener('click', playAudio);
    document.getElementById('pause-btn').addEventListener('click', pauseAudio);
    document.getElementById('stop-btn').addEventListener('click', stopAudio);

    // Tool palette
    document.querySelectorAll('#tool-palette button').forEach(function (btn) {
      btn.addEventListener('click', function () {
        state.selectedTool = parseInt(this.dataset.tool, 10);
        document.querySelectorAll('#tool-palette button').forEach(b => b.classList.remove('active'));
        this.classList.add('active');
        if (state.selectedTool !== 4) {
          state.holdDraft = null;
        }
        updateStatus();
      });
    });

    // CSV
    document.getElementById('export-btn').addEventListener('click', exportCSV);
    document.getElementById('import-btn').addEventListener('click', function () {
      document.getElementById('csv-file-input').click();
    });
    document.getElementById('csv-file-input').addEventListener('change', function () {
      if (this.files[0]) importCSV(this.files[0]);
      this.value = '';
    });

    // Canvas click handling via pointerdown/pointerup for broad compatibility
    let pointerDownPos = null;
    let isDragging = false;

    canvas.addEventListener('pointerdown', function (e) {
      pointerDownPos = { x: e.clientX, y: e.clientY };
      isDragging = false;
    });

    canvas.addEventListener('pointermove', function (e) {
      if (!pointerDownPos) return;
      const dx = e.clientX - pointerDownPos.x;
      const dy = e.clientY - pointerDownPos.y;
      if (Math.abs(dx) > 3 || Math.abs(dy) > 3) {
        isDragging = true;
      }
      if (isDragging && state.selectedTool !== 4) {
        const hit = hitTest(e.clientX, e.clientY);
        if (hit) {
          const currentVal = state.grid[hit.row][hit.lane];
          if (currentVal >= 4 && currentVal <= 6) return;
          if (state.selectedTool === 0) {
            state.grid[hit.row][hit.lane] = 0;
          } else {
            state.grid[hit.row][hit.lane] = state.selectedTool;
          }
          drawGrid();
        }
      }
    });

    window.addEventListener('pointerup', function (e) {
      if (!pointerDownPos) return;
      const wasDrag = isDragging;
      pointerDownPos = null;
      isDragging = false;
      if (wasDrag) return;

      const hit = hitTest(e.clientX, e.clientY);
      if (!hit) {
        const rect = canvas.getBoundingClientRect();
        const x = e.clientX - rect.left;
        const y = e.clientY - rect.top + container.scrollTop;
        if (x >= 0 && x < rect.width && y >= 0) {
          const row = Math.floor(y / CELL_H);
          if (row >= 0 && row < state.rows) {
            const time = rowToTime(row);
            if (time >= 0) {
              state.audioPausedAt = time;
              if (state.isPlaying) {
                stopAudioSource();
                state.isPlaying = false;
                cancelAnimationFrame(state.animFrameId);
                playAudio();
              } else {
                drawGrid();
              }
              updateStatus();
            }
          }
        }
        return;
      }
      placeNote(hit.row, hit.lane);
      updateStatus();
    });

    // Scroll -> redraw
    container.addEventListener('scroll', function () {
      drawGrid();
    });

    // Keyboard shortcuts
    window.addEventListener('keydown', function (e) {
      if (e.target.tagName === 'INPUT' || e.target.tagName === 'SELECT') return;
      if (e.key === ' ') {
        e.preventDefault();
        if (state.isPlaying) pauseAudio(); else playAudio();
      }
      if (e.key === 'Escape') {
        state.holdDraft = null;
        updateStatus();
        drawGrid();
      }
      if (e.key >= '1' && e.key <= '5') {
        const toolIndex = parseInt(e.key, 10) - 1;
        const toolValues = [0, 1, 2, 3, 4];
        state.selectedTool = toolValues[toolIndex];
        document.querySelectorAll('#tool-palette button').forEach(b => b.classList.remove('active'));
        document.querySelector('#tool-palette button[data-tool="' + state.selectedTool + '"]').classList.add('active');
        if (state.selectedTool !== 4) state.holdDraft = null;
        updateStatus();
      }
    });
  }

  // --- Init ---
  function init() {
    initGrid(state.rows);
    recalcCellWidth();
    resizeCanvas();
    bindEvents();
    drawGrid();
    updateStatus();

    window.addEventListener('resize', function () {
      recalcCellWidth();
      resizeCanvas();
      drawGrid();
    });
  }

  init();
})();
