import { h, select } from './core.js';

const NS = 'http://www.w3.org/2000/svg';
const s = (tag, a, ...kids) => { const e = document.createElementNS(NS, tag); for (const k in a) e.setAttribute(k, a[k]); e.append(...kids); return e; };

/** Strumento ad ago: S sopra, ROS sotto, come sullo schermo della FT-710. */
export function needle() {
  const X = p => 26 + p * 204, YS = p => 31 - 9 * Math.sin(p * Math.PI * .92 + .1), YR = p => 58 - 8 * Math.sin(p * Math.PI * .92 + .1);
  const path = (f, a, b) => { let d = ''; for (let i = 0; i <= 30; i++) { const p = a + (b - a) * i / 30; d += (i ? 'L' : 'M') + X(p).toFixed(1) + ' ' + f(p).toFixed(1); } return d; };
  const txt = (f, p, t, c, dy, size = 14) => s('text', { x: X(p), y: f(p) + dy, 'text-anchor': 'middle', fill: c, 'font-size': size }, t), tick = (f, p, c, l = 5) => s('path', { d: `M${X(p)} ${f(p)}v${-l}`, stroke: c, 'stroke-width': 1.5 });
  const S = [['1', .06], ['3', .17], ['5', .28], ['7', .39], ['9', .5]], P = [['+20', .665], ['+40', .83], ['+60', .97]], R = [['1.0', .06], ['1.5', .2], ['2', .31], ['3', .43], ['5', .56], ['∞', .88]];
  const hand = s('path', { d: '', stroke: '#ff2a2a', 'stroke-width': 3, 'stroke-linecap': 'round' });
  const el = s('svg', { viewBox: '0 0 244 74', class: 'needle' }, s('text', { x: 2, y: 24, fill: '#fff', 'font-size': 19 }, 'S'), s('text', { x: 1, y: 70, fill: '#fff', 'font-size': 11 }, 'SWR'),
    s('path', { d: path(YS, 0, .5), stroke: '#fff', 'stroke-width': 2.5, fill: 'none' }), s('path', { d: path(YS, .5, 1), stroke: '#7676ff', 'stroke-width': 2.5, fill: 'none' }), s('path', { d: path(YR, .02, .92), stroke: '#fff', 'stroke-width': 2, fill: 'none' }),
    ...S.flatMap(([t, p]) => [tick(YS, p, '#fff'), txt(YS, p, t, '#fff', -7)]), ...P.flatMap(([t, p]) => [tick(YS, p, '#7676ff'), txt(YS, p, t, '#8a8aff', -7, 12)]), ...R.flatMap(([t, p]) => [tick(YR, p, '#fff', 4), txt(YR, p, t, '#fff', -6, t === '∞' ? 17 : 11)]), hand);
  let at = 0, want = 0, raf = 0;
  const step = () => { at += (want - at) * .22; if (Math.abs(want - at) < .002) { at = want; raf = 0; } else raf = requestAnimationFrame(step); hand.setAttribute('d', `M${X(at).toFixed(1)} 6L${(X(at) - 4).toFixed(1)} 66`); };
  const go = p => { want = Math.max(0, Math.min(1, p)); if (!raf) raf = requestAnimationFrame(step); }; step();
  return {
    el, close: () => cancelAnimationFrame(raf),
    /** db rispetto a S9 (6 dB per unità S) */
    s(db) { go(db == null ? 0 : db < 0 ? Math.max(0, (db + 54) / 54 * .5) : .5 + db / 60 * .47); },
    swr(v) { const t = [[1, .06], [1.5, .2], [2, .31], [3, .43], [5, .56], [10, .8]]; let i = 1; while (i < t.length - 1 && v > t[i][0]) i++; const [a, b] = [t[i - 1], t[i]]; go(a[1] + (Math.min(v, 12) - a[0]) / (b[0] - a[0]) * (b[1] - a[1])); },
  };
}

// nero, blu, viola chiaro, bianco: i colori dello schermo della radio
const lut = (() => {
  const st = [[0, 0, 0, 0], [.22, 4, 4, 40], [.5, 28, 28, 190], [.75, 150, 150, 255], [1, 255, 255, 255]], l = new Uint32Array(256);
  for (let v = 0; v < 256; v++) { const x = Math.max(0, Math.min(1, (v - 48) / 125)), k = Math.max(1, st.findIndex(q => q[0] >= x)), a = st[k - 1], b = st[k], f = (x - a[0]) / (b[0] - a[0]), c = n => Math.round(a[n] + (b[n] - a[n]) * f); l[v] = (0xff000000 | c(3) << 16 | c(2) << 8 | c(1)) >>> 0; }
  return l;
})();
const MAX_HZ = 3500, ROWS = 200;

/** Spettro e waterfall disegnati come sulla radio, ma dall'audio del ricevitore: via CAT lo scope RF non esce.
 *  Con span (metà larghezza in Hz) la frequenza della radio sta al centro, come nello scope della Yaesu, e l'audio cade al suo posto. */
export function scope() {
  const cv = h('canvas', { class: 'lcdscope' }), g = cv.getContext('2d'), off = document.createElement('canvas'), og = off.getContext('2d'), fcv = h('canvas', { class: 'lcdfilter' }), fg = fcv.getContext('2d');
  let floor = 0, hist = new Uint32Array(256), n = 0, prev = null, spec = null, row = 0, raf = 0, closed = false; const st = { dial: 0, lsb: false, mark: 1500, width: 3000, shift: 0, live: false, base: 0, band: null, tone: 0, hold: false, pair: null, span: 0 };
  // posizione (0-1) di una nota audio sullo schermo, e il contrario
  const P = hz => st.span ? .5 + (hz - st.base) * (st.lsb ? -1 : 1) / (2 * st.span) : st.lsb ? 1 - hz / MAX_HZ : hz / MAX_HZ;
  const HZ = p => st.span ? st.base + (p - .5) * 2 * st.span * (st.lsb ? -1 : 1) : (st.lsb ? 1 - p : p) * MAX_HZ;
  function clear() { og.fillStyle = '#000'; og.fillRect(0, 0, off.width, ROWS); if (spec) { spec.fill(0); prev.fill(0); } row = 0; floor = 0; }
  function format(bins, maxHz) { const k = Math.round(bins * MAX_HZ / maxHz); if (k === n) return; n = k; prev = new Float32Array(n); spec = new Float32Array(n); off.width = n; off.height = ROWS; clear(); }
  function push(b) {
    if (!n) return; const img = og.createImageData(n, 1), px = new Uint32Array(img.data.buffer);
    // il fondo segue il rumore ricevuto: così il waterfall si legge con qualunque livello audio
    hist.fill(0); for (let i = 0; i < n; i++) hist[b[i]]++; const lit = n - hist[0], z = lit > n / 20 ? hist[0] : 0; let q = z, med = 0; while (med < 255 && (q += med || !z ? hist[med] : 0) < z + (n - z) / 2) med++; /* fuori dal filtro stretto (zeri) non conta */ floor = floor ? floor + (med - floor) * .05 : med; const up = 72 - floor;
    for (let i = 0; i < n; i++) { prev[i] = prev[i] * .4 + b[i] * .6; spec[i] += (b[i] - spec[i]) * .35; px[st.lsb ? n - 1 - i : i] = lut[Math.max(0, Math.min(255, prev[i] + up)) | 0]; }
    row = (row + ROWS - 1) % ROWS; og.putImageData(img, 0, row); later();
  }
  const later = () => { if (!raf && !closed) raf = requestAnimationFrame(() => { raf = 0; draw(); }); };
  function fitTo(c, x) { const r = devicePixelRatio || 1, w = c.clientWidth, k = c.clientHeight; if (c.width !== Math.round(w * r) || c.height !== Math.round(k * r)) { c.width = Math.round(w * r); c.height = Math.round(k * r); } x.setTransform(r, 0, 0, r, 0, 0); return [w, k]; }
  function bars(x, w, y0, hh, color) {
    x.fillStyle = color; const per = n / w;
    for (let i = 0; i < w; i++) { let m = 0; for (let k = Math.floor(i * per), e = Math.max(k + 1, Math.floor((i + 1) * per)); k < e; k++) m = Math.max(m, spec[st.lsb ? n - 1 - k : k] || 0); const v = Math.max(0, Math.min(1, (m - floor - 4) / 130)) * hh; if (v > .5) x.fillRect(i, y0 - v, 1, v); }
  }
  // spettro sullo schermo: per ogni pixel le note audio che ci cadono
  function barsAt(w, y0, hh) {
    g.fillStyle = '#c9c9ff';
    for (let i = 0; i < w; i++) { const p = HZ(i / w), r = HZ((i + 1) / w), k0 = Math.max(0, Math.floor(Math.min(p, r) / MAX_HZ * n)), k1 = Math.min(n, Math.max(k0 + 1, Math.floor(Math.max(p, r) / MAX_HZ * n))); if (k0 >= n || Math.max(p, r) < 0) continue; let m = 0; for (let j = k0; j < k1; j++) m = Math.max(m, spec[j]); const v = Math.max(0, Math.min(1, (m - floor - 4) / 130)) * hh; if (v > .5) g.fillRect(i, y0 - v, 1, v); }
  }
  function draw() {
    const [w, k] = fitTo(cv, g); if (!w) return; const top = Math.round((k - 18) * .46), bot = k - 18, X = hz => P(hz) * w;
    // con lo span: righe e scritte ogni passo intorno alla frequenza della radio, come sulla Yaesu (−4k … +4k)
    const s = st.span, step = s <= 2500 ? 500 : s <= 5000 ? 1000 : s <= 10000 ? 2000 : s <= 25000 ? 5000 : s <= 50000 ? 10000 : 20000, XO = o => (.5 + o / (2 * s)) * w;
    g.fillStyle = '#000'; g.fillRect(0, 0, w, k); g.fillStyle = '#3c3c44'; for (let y = 8; y < top; y += 9) g.fillRect(0, y, w, 1);
    if (s) for (let o = -Math.floor(s / step) * step; o <= s; o += step) g.fillRect(Math.round(XO(o)), 0, 1, bot); else for (let f = 500; f < MAX_HZ; f += 500) g.fillRect(Math.round(X(f)), 0, 1, bot);
    if (n && st.live) {
      barsAt(w, top, top - 6); const hh = bot - top - 1, a = ROWS - row, q = hh / ROWS, x0 = Math.min(X(0), X(MAX_HZ)), ww = Math.abs(X(MAX_HZ) - X(0)); // memoria circolare: due pezzi
      g.drawImage(off, 0, row, n, a, x0, top + 1, ww, a * q); if (row) g.drawImage(off, 0, 0, n, row, x0, top + 1 + a * q, ww, row * q);
    }
    g.fillStyle = '#d8d8d8'; g.fillRect(0, top, w, 1); g.fillRect(0, bot, w, 1); g.font = '11px Arial'; g.textBaseline = 'middle';
    const f0 = Math.round(st.dial * 1e6), p3 = x => String(x % 1000).padStart(3, '0'), lab = f0 ? `${Math.floor(f0 / 1e6)}.${p3(Math.floor(f0 / 1000))}.${p3(f0)}` : '';
    if (s) { g.textAlign = 'center'; for (let o = -Math.floor(s / step / 2) * step * 2; o <= s; o += step * 2) { const x = XO(o); if (x > 20 && x < w - 20 || !o) g.fillText(o ? (o > 0 ? '+' : '−') + Math.abs(o) / 1000 + 'k' : lab, x, bot + 10); } }
    else for (let f = 0; f <= 2; f++) { const mid = f || st.base; g.textAlign = mid ? 'center' : st.lsb ? 'right' : 'left'; g.fillText(f ? (st.lsb ? '−' : '+') + f + 'k' : lab, X(st.base + f * 1000) + (mid ? 0 : st.lsb ? -2 : 2), bot + 10); }
    if (st.band) { const [a, b] = st.band.map(X); g.fillStyle = 'rgba(52,170,100,.75)'; g.fillRect(Math.min(a, b), bot - 5, Math.abs(b - a), 5); }
    if (st.tone) { const x = X(st.tone); g.strokeStyle = 'rgba(52,211,153,.55)'; g.lineWidth = 1; g.beginPath(); g.moveTo(x, 18); g.lineTo(x, bot); g.stroke(); g.beginPath(); g.arc(x, 10, 7, 0, 7); g.fillStyle = st.hold ? '#34d399' : '#04140d'; g.fill(); g.strokeStyle = '#34d399'; g.lineWidth = 1.5; g.stroke(); g.fillStyle = st.hold ? '#04140d' : '#34d399'; g.font = 'bold 10px Arial'; g.textAlign = 'center'; g.fillText('1', x, 10.5); }
    if (st.pair) for (const [hz, c] of [[st.pair[0], '#facc15'], [st.pair[1], '#60a5fa']]) { const x = X(hz); g.strokeStyle = c; g.lineWidth = 1.5; g.setLineDash([4, 3]); g.beginPath(); g.moveTo(x, 4); g.lineTo(x, bot); g.stroke(); g.setLineDash([]); g.fillStyle = c; g.font = 'bold 10px Arial'; g.textAlign = 'center'; g.fillText(hz === st.pair[0] ? 'M' : 'S', x, top + 10); }
    if (st.mark != null) { const x = X(st.mark); g.fillStyle = '#ff2a2a'; g.fillRect(x - .5, 0, 1.5, top); g.beginPath(); g.moveTo(x - 6, 2); g.lineTo(x + 6, 2); g.lineTo(x, 12); g.fill(); }
    // forma del filtro
    const [a, b] = fitTo(fcv, fg); if (!a) return; fg.clearRect(0, 0, a, b); const half = Math.max(.1, Math.min(1, st.width / 4000)) * a * .42, c = a / 2 + st.shift / 1200 * a * .2, gr = fg.createLinearGradient(0, 6, 0, b);
    gr.addColorStop(0, '#6a6a6a'); gr.addColorStop(1, '#141414'); fg.beginPath(); fg.moveTo(2, b - 3); fg.lineTo(c - half - 10, b - 3); fg.lineTo(c - half, 14); fg.lineTo(c + half, 14); fg.lineTo(c + half + 10, b - 3); fg.lineTo(a - 2, b - 3); fg.fillStyle = gr; fg.fill(); fg.strokeStyle = '#eee'; fg.lineWidth = 1.5; fg.stroke();
    if (n && st.live) { fg.save(); fg.beginPath(); fg.rect(c - half, 15, half * 2, b - 19); fg.clip(); fg.translate(c - half, 0); bars(fg, Math.round(half * 2), b - 4, b * .5, 'rgba(230,230,230,.75)'); fg.restore(); }
    fg.fillStyle = '#ff8a1e'; fg.fillRect(a / 2 - .75, 12, 1.5, b - 15); fg.fillRect(a / 2 - 6, 0, 12, 12); fg.fillStyle = '#000'; fg.font = 'bold 10px Arial'; fg.textAlign = 'center'; fg.textBaseline = 'middle'; fg.fillText('C', a / 2, 6.5);
  }
  const ro = new ResizeObserver(later); ro.observe(cv); ro.observe(fcv);
  return {
    el: cv, filter: fcv, format, push,
    /** Nota audio sotto un punto dello schermo. */
    hz(x) { const r = cv.getBoundingClientRect(); return HZ((x - r.left) / r.width); },
    set(x) { if ((x.live === false && st.live) || (x.lsb !== undefined && x.lsb !== st.lsb)) clear(); Object.assign(st, x); later(); },
    close() { closed = true; cancelAnimationFrame(raf); ro.disconnect(); },
  };
}

const LANES = 4, OLD = 30 * 60;
/** Nominativi SSB e CW del cluster: una striscia larga intorno alla frequenza, e sopra il waterfall quelli che cadono nei suoi 3,5 kHz. */
export function spotLabels({ span, onSpan, onPick, modes = ['SSB', 'CW'] }) {
  const marks = h('div', { class: 'smarks' }), over = h('div', { class: 'sover' }), note = h('span', { class: 'snote' }); let last = null, key = '';
  const sel = select([2, 5, 10, 25, 50, 100].map(x => [String(x), '± ' + x + ' kHz']), String(span), { title: 'Quanto cluster mostrare intorno alla frequenza', onchange: () => { span = +sel.value; onSpan(span); key = ''; if (last) draw(last); } });
  const strip = h('div', { class: 'sstrip' }, h('div', { class: 'shead' }, h('span', null, modes.includes('RTTY') ? 'Cluster RTTY' : modes.includes('SSTV') ? 'Cluster SSTV' : modes.length > 1 ? 'Cluster SSB e CW' : 'Cluster CW'), note, sel), marks);
  const chip = (s, x, y) => {
    const m = Math.max(0, Math.round((Date.now() / 1000 - s.ts) / 60));
    return h('button', { class: `schip ${s.mode === 'CW' ? 'cw' : 'ssb'}${s.newDxcc ? ' new' : s.newBand ? ' band' : s.worked ? ' old' : ''}`, style: `left:${x.toFixed(2)}%;top:${y}px`, title: `${s.call} · ${s.freq.toFixed(1)} kHz · ${s.mode} · ${s.country} · ${m} min · de ${s.spotter}${s.comment ? ' · ' + s.comment : ''}`, onclick: () => onPick(s) }, s.call);
  };
  // ogni nominativo va nella prima riga libera; i paesi nuovi hanno la precedenza
  function lay(list, at, width, lanes, top) {
    const rows = Array.from({ length: lanes }, () => []), out = []; let lost = 0;
    for (const s of [...list].sort((a, b) => (b.newDxcc - a.newDxcc) || (b.newBand - a.newBand) || b.ts - a.ts)) {
      const w = (s.call.length * 7.4 + 12) / width * 100, x = Math.max(w / 2, Math.min(100 - w / 2, at(s))), k = rows.findIndex(r => r.every(q => Math.abs(q.x - x) > (q.w + w) / 2 + .2));
      if (k < 0) { lost++; continue; } rows[k].push({ x, w }); out.push(chip(s, x, top + k * 17));
    }
    return [out, lost];
  }
  function draw(o) {
    last = o; const f = o.f * 1000, now = Date.now() / 1000, all = f ? o.spots.filter(s => modes.includes(s.mode) && now - s.ts < OLD) : [], near = all.filter(s => Math.abs(s.freq - f) <= span);
    const audio = s => o.base + (o.lsb ? -1 : 1) * (s.freq - f) * 1000, inside = all.filter(s => audio(s) >= -60 && audio(s) <= MAX_HZ), w = strip.clientWidth;
    const k = [f.toFixed(2), span, w, o.lsb, o.base, o.on, Math.floor(now / 60), near.map(s => s.id).join()].join('|'); if (k === key || !w) return; key = k; // niente ridisegno se non cambia nulla: il clic non deve perdersi
    const [chips, lost] = lay(near, s => (s.freq - f + span) / (2 * span) * 100, w, LANES, 0), ticks = []; const step = span <= 2 ? 1 : span <= 5 ? 2 : span <= 10 ? 5 : span <= 25 ? 10 : span <= 50 ? 20 : 50;
    if (f) for (let t = Math.ceil((f - span) / step) * step; t <= f + span; t += step) ticks.push(h('i', { style: `left:${((t - f + span) / (2 * span) * 100).toFixed(2)}%` }, (t / 1000).toFixed(3)));
    marks.replaceChildren(h('u'), ...ticks, ...chips);
    note.textContent = near.length ? lost ? `${near.length} stazioni, ${lost} non entrano: riduci la larghezza` : near.length === 1 ? '1 stazione' : `${near.length} stazioni` : o.on ? 'Nessuna stazione qui intorno' : 'Cluster non collegato';
    over.replaceChildren(...lay(inside, s => (s.freq - f + span) / (2 * span) * 100, w, 3, 0)[0]); // stessa scala della striscia e del waterfall
  }
  return { strip, over, draw, span: () => span };
}
