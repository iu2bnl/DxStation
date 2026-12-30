import { h, select, uiZoom } from './core.js';

// Altezze in pixel: spettro, scala delle frequenze, waterfall
const SP = 58, AX = 20, TOP = SP + AX, MIN = 100, MAX = 800;
export const MAX_HZ = 3500;
const ROWS = 1024;

// Tavolozze: [posizione 0..1, rosso, verde, blu]
const PALETTES = {
  notte: ['Notte', [[0, 6, 10, 22], [.18, 13, 30, 66], [.38, 18, 86, 140], [.56, 34, 190, 200], [.72, 250, 204, 80], [.87, 255, 130, 50], [1, 255, 250, 235]]],
  aurora: ['Aurora', [[0, 8, 6, 22], [.2, 46, 20, 92], [.4, 38, 84, 150], [.6, 30, 160, 135], [.8, 130, 215, 85], [1, 253, 243, 130]]],
  fuoco: ['Fuoco', [[0, 5, 4, 12], [.22, 50, 12, 80], [.45, 150, 35, 100], [.65, 230, 80, 55], [.84, 252, 170, 50], [1, 252, 250, 190]]],
  classico: ['Classico', [[0, 0, 0, 40], [.25, 0, 30, 150], [.45, 0, 170, 220], [.62, 60, 220, 90], [.8, 250, 230, 30], [1, 255, 40, 20]]],
  grigio: ['Grigio', [[0, 8, 10, 14], [1, 250, 252, 255]]],
};
const KEY = 'dxstation.waterfall';
const opt = Object.assign({ pal: 'notte', bright: 0, contrast: 0, names: true, height: 0 }, (() => { try { return JSON.parse(localStorage.getItem(KEY)) || {}; } catch { return {}; } })());
if (!PALETTES[opt.pal]) opt.pal = 'notte';
const keep = () => { try { localStorage.setItem(KEY, JSON.stringify(opt)); } catch { } };

function colours() {
  const stops = PALETTES[opt.pal][1], lut = new Uint32Array(256);
  const black = 38 - opt.bright * 30, range = 135 * Math.pow(2, -opt.contrast);
  for (let v = 0; v < 256; v++) {
    const x = Math.pow(Math.max(0, Math.min(1, (v - black) / range)), .9), k = Math.max(1, stops.findIndex(s => s[0] >= x)), a = stops[k - 1], b = stops[k], f = (x - a[0]) / (b[0] - a[0]);
    const c = n => Math.round(a[n] + (b[n] - a[n]) * f);
    lut[v] = (0xff000000 | c(3) << 16 | c(2) << 8 | c(1)) >>> 0;
  }
  return lut;
}

/** Spettro e waterfall. onPick(hz, rx): clic su una frequenza. */
export function waterfall(onPick) {
  const cv = h('canvas', { class: 'wf' }), g = cv.getContext('2d');
  const cur = h('div', { class: 'wfcur hidden' }, h('span'));
  const pal = select(Object.entries(PALETTES).map(([k, v]) => [k, v[0]]), opt.pal, { title: 'Colori del waterfall', onchange: () => { opt.pal = pal.value; recolour(); } });
  const slider = (key, title) => h('input', { type: 'range', min: '-1', max: '1', step: '0.05', value: opt[key], title, oninput: e => { opt[key] = +e.target.value; recolour(); }, ondblclick: e => { opt[key] = e.target.value = 0; recolour(); } });
  const names = h('input', { type: 'checkbox', onchange: () => { opt.names = names.checked; keep(); draw(); } }); names.checked = opt.names;
  const tools = h('div', { class: 'wftools' }, pal, h('label', { title: 'Luminosità' }, '☀', slider('bright', 'Luminosità (doppio clic: normale)')), h('label', { title: 'Contrasto' }, '◐', slider('contrast', 'Contrasto (doppio clic: normale)')),
    h('label', { class: 'chk', title: 'Scrive i nominativi sopra i segnali' }, names, 'Nomi'));
  // altezza: scelta trascinando il bordo, altrimenti in proporzione alla finestra
  let full = 0; // altezza imposta quando la finestra è a tutta pagina
  const height = () => full ? Math.max(MIN, Math.min(ROWS, full - TOP)) : Math.round(Math.max(MIN, Math.min(MAX, opt.height || Math.min(260, innerHeight * .25 - 70))));
  let WF = height(), ALL = TOP + WF;
  const grip = h('div', { class: 'wfgrip', title: 'Trascina per cambiare l\'altezza, doppio clic per quella automatica' });
  const el = h('div', { class: 'wfbox', style: `height:${ALL}px` }, cv, cur, tools, grip);

  let W = 0, dpr = 1, bins = 2048, maxHz = 4000, n = 1792, slot = 15, seq = 0, raf = 0, lut = colours();
  let raw = new Uint8Array(n * ROWS), off = document.createElement('canvas'), og = off.getContext('2d'), spec = new Float32Array(n), peak = new Float32Array(n), prev = new Float32Array(n);
  let marks = { tx: 1500, rx: 1500, bw: 50, on: false }, events = [], labels = [], lastSlot = 0;
  const txRows = new Uint8Array(ROWS);
  const row = s => ((ROWS - 1 - s % ROWS) + ROWS) % ROWS; // le righe nuove stanno sopra le vecchie

  function reset() {
    n = Math.round(bins * MAX_HZ / maxHz); raw = new Uint8Array(n * ROWS); spec = new Float32Array(n); peak = new Float32Array(n); prev = new Float32Array(n);
    off.width = n; off.height = ROWS; og.fillStyle = '#060a16'; og.fillRect(0, 0, n, ROWS); events = []; labels = []; txRows.fill(0);
  }
  function paintRow(r, img, px) { const o = r * n; for (let i = 0; i < n; i++) px[i] = lut[raw[o + i]]; og.putImageData(img, 0, r); }
  function recolour() {
    lut = colours(); keep(); const img = og.createImageData(n, 1), px = new Uint32Array(img.data.buffer);
    for (let k = 0; k < Math.min(seq, ROWS); k++) paintRow(row(seq - 1 - k), img, px);
    draw();
  }
  function push(bytes, t) {
    const r = row(seq), o = r * n;
    for (let i = 0; i < n; i++) {
      const v = bytes[i]; prev[i] = prev[i] * .35 + v * .65; raw[o + i] = prev[i]; // un po' di media nel tempo toglie la grana
      spec[i] += (v - spec[i]) * .25; peak[i] = Math.max(peak[i] - .5, spec[i]);
    }
    const img = og.createImageData(n, 1); paintRow(r, img, new Uint32Array(img.data.buffer)); txRows[r] = marks.on ? 1 : 0;
    const s = Math.floor(t / 1000 / slot);
    if (s !== lastSlot) { if (lastSlot) events.push({ seq, text: new Date(s * slot * 1000).toISOString().slice(11, 19) }); lastSlot = s; }
    seq++; events = events.filter(e => seq - e.seq < WF); labels = labels.filter(e => seq - e.seq < WF + 30); later();
  }
  const later = () => { if (!raf) raf = requestAnimationFrame(() => { raf = 0; draw(); }); };
  const X = hz => hz / MAX_HZ * W;

  function draw() {
    if (!W) return;
    g.setTransform(dpr, 0, 0, dpr, 0, 0); g.imageSmoothingEnabled = true; g.imageSmoothingQuality = 'high';
    // waterfall: memoria circolare, quindi al massimo due pezzi
    const head = row(seq - 1 + ROWS), a = Math.min(WF, ROWS - head);
    g.drawImage(off, 0, head, n, a, 0, TOP, W, a); if (a < WF) g.drawImage(off, 0, 0, n, WF - a, 0, TOP + a, W, WF - a);

    // spettro
    const bg = g.createLinearGradient(0, 0, 0, SP); bg.addColorStop(0, '#0b1326'); bg.addColorStop(1, '#070b17'); g.fillStyle = bg; g.fillRect(0, 0, W, SP);
    g.fillStyle = 'rgba(148,170,210,.10)'; for (let f = 500; f < MAX_HZ; f += 500) g.fillRect(Math.round(X(f)), 0, 1, SP);
    const y = v => SP - 2 - Math.max(0, Math.min(1, (v - 22) / 170)) * (SP - 8), per = n / W;
    const line = src => { g.beginPath(); for (let x = 0; x <= W; x++) { let m = 0; const p = Math.floor(x * per), q = Math.max(p + 1, Math.floor((x + 1) * per)); for (let k = p; k < q; k++) m = Math.max(m, src[k] || 0); x ? g.lineTo(x, y(m)) : g.moveTo(x, y(m)); } };
    line(peak); g.strokeStyle = 'rgba(245,166,35,.45)'; g.lineWidth = 1; g.stroke();
    line(spec); g.strokeStyle = '#5eead4'; g.lineWidth = 1.3; g.stroke(); g.lineTo(W, SP); g.lineTo(0, SP); g.closePath();
    const fl = g.createLinearGradient(0, 0, 0, SP); fl.addColorStop(0, 'rgba(94,234,212,.55)'); fl.addColorStop(1, 'rgba(37,99,235,.10)'); g.fillStyle = fl; g.fill();

    // scala
    g.fillStyle = '#0f182c'; g.fillRect(0, SP, W, AX); g.font = '11px Consolas, monospace'; g.textAlign = 'center'; g.textBaseline = 'middle';
    for (let f = 100; f < MAX_HZ; f += 100) { const x = Math.round(X(f)), big = f % 500 === 0; g.fillStyle = big ? '#9fb2d4' : '#40527a'; g.fillRect(x, TOP - (big ? 5 : 3), 1, big ? 5 : 3); if (big) g.fillText(f, x, SP + 8); }

    // inizio di ogni intervallo, con l'ora, e strisce rosse dove si trasmetteva
    g.textAlign = 'left';
    for (const e of events) {
      const ye = TOP + seq - e.seq; g.fillStyle = 'rgba(255,255,255,.22)'; g.fillRect(0, ye, W, 1);
      if (ye + 14 < ALL) { g.fillStyle = 'rgba(6,10,22,.62)'; g.fillRect(4, ye + 2, 56, 13); g.fillStyle = '#c9d6ee'; g.fillText(e.text, 8, ye + 9); }
    }
    g.fillStyle = '#f87171'; for (let k = 0; k < WF && k < seq; k++) if (txRows[row(seq - 1 - k)]) g.fillRect(0, TOP + k, 3, 1);

    // frequenze RX (verde) e TX (rosso)
    const bw = Math.max(4, X(marks.bw)), mark = (hz, c, txt, on) => {
      const x = X(hz); g.fillStyle = c + (on ? '55' : '1c'); g.fillRect(x, 0, bw, SP); g.fillRect(x, TOP, bw, WF); g.fillStyle = c + 'cc'; g.fillRect(x, 0, 1.5, SP); g.fillRect(x, TOP, 1, WF); g.fillRect(x + bw - 1, TOP, 1, WF);
      g.fillStyle = c; g.fillRect(x, TOP - 3, bw, 3); g.font = 'bold 10px Segoe UI, sans-serif'; g.fillText(txt, x + 3, txt === 'TX' ? 8 : 19);
    };
    mark(marks.rx, '#34d399', 'RX'); mark(marks.tx, '#f87171', 'TX', marks.on);

    if (opt.names) {
      g.font = 'bold 11px Consolas, monospace'; g.save(); g.beginPath(); g.rect(0, TOP, W, WF); g.clip();
      for (const l of labels) {
        const ly = TOP + seq - l.seq + l.lane * 15 + 2; if (ly > ALL) continue;
        g.fillStyle = 'rgba(6,10,22,.78)'; g.beginPath(); g.roundRect(l.x, ly, l.w, 14, 3); g.fill(); g.fillStyle = l.color; g.fillRect(l.x, ly, 2, 14); g.fillText(l.text, l.x + 5, ly + 7.5);
      }
      g.restore();
    }
  }

  /** Nominativo sopra il suo segnale; se il posto è occupato scende di una riga. */
  function label(d) {
    if (!W) size(); // finestra appena aperta
    if (!d.call || !W) return;
    g.font = 'bold 11px Consolas, monospace'; const w = g.measureText(d.call).width + 9, x = Math.max(0, Math.min(X(d.df), W - w - 2)); if (d.df > MAX_HZ) return;
    if (labels.some(l => l.text === d.call && l.time === d.time)) return;
    const near = labels.filter(l => l.x < x + w + 2 && l.x + l.w + 2 > x); let lane = 0;
    while (lane < 12 && near.some(l => Math.abs((seq - l.seq + l.lane * 15) - lane * 15) < 15)) lane++;
    labels.push({ seq, x, w, lane, text: d.call, time: d.time, color: d.newDxcc ? '#f9a8d4' : d.cq ? '#fbbf24' : '#dbe6fa' }); later();
  }

  function size() {
    const w = Math.max(200, Math.floor(el.clientWidth)), r = devicePixelRatio || 1, k = height(); if (w === W && r === dpr && k === WF) return;
    WF = k; ALL = TOP + WF; el.style.height = ALL + 'px';
    for (const l of labels) l.x *= w / (W || w);
    W = w; dpr = r; cv.width = w * r; cv.height = ALL * r; cv.style.width = w + 'px'; cv.style.height = ALL + 'px'; draw();
  }
  // posizione nel waterfall in punti CSS, giusta anche con lo zoom dell'interfaccia
  const xOf = e => { const r = cv.getBoundingClientRect(); return (e.clientX - r.left) / r.width * W; }, at = e => Math.round(xOf(e) / W * MAX_HZ);
  cv.title = 'Clic: frequenza TX · Ctrl+clic: frequenza RX';
  cv.addEventListener('click', e => onPick(at(e), e.ctrlKey));
  cv.addEventListener('mousemove', e => { cur.classList.remove('hidden'); cur.style.left = xOf(e) + 'px'; cur.firstChild.textContent = at(e) + ' Hz'; cur.classList.toggle('flip', xOf(e) > W - 70); });
  cv.addEventListener('mouseleave', () => cur.classList.add('hidden'));
  grip.addEventListener('pointerdown', e => {
    const y0 = e.clientY, h0 = WF; grip.setPointerCapture(e.pointerId);
    grip.onpointermove = m => { opt.height = Math.max(MIN, Math.min(MAX, h0 + (m.clientY - y0) / uiZoom())); size(); };
    grip.onpointerup = grip.onpointercancel = () => { grip.onpointermove = grip.onpointerup = grip.onpointercancel = null; keep(); };
  });
  grip.addEventListener('dblclick', () => { opt.height = 0; keep(); size(); });
  const ro = new ResizeObserver(size); ro.observe(el); addEventListener('resize', size);
  reset();
  return {
    el, push, label, size, fill(px) { full = px; size(); },
    format(b, m) { if (b !== bins || m !== maxHz) { bins = b; maxHz = m; reset(); } },
    marks(m) { marks = m; later(); }, slot(s) { if (s !== slot) { slot = s; lastSlot = 0; } },
    close() { ro.disconnect(); removeEventListener('resize', size); if (raf) cancelAnimationFrame(raf); },
  };
}
