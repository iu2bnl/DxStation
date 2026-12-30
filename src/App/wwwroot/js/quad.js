import { h } from './core.js';

const KEY = 'dxstation.quad';
const clamp = (x, a, b) => Math.max(a, Math.min(b, x));

/**
 * Quattro riquadri in due colonne. Il bordo verticale cambia la larghezza delle colonne, quelli orizzontali l'altezza
 * dei riquadri di ciascuna colonna; trascinando ⠿ un riquadro si scambia di posto con un altro. Doppio clic su un
 * bordo: misura di partenza. Tutto resta salvato.
 * parts: { id: { el, head, title } } — head è l'intestazione a cui si aggiunge la maniglia.
 * def: ordine di partenza [alto sinistra, basso sinistra, alto destra, basso destra].
 */
// di partenza il display (in alto a sinistra) è un po' più alto: spettro e waterfall si vedono anche sugli schermi bassi
export function quad(parts, def) {
  let st; try { st = JSON.parse(localStorage.getItem(KEY)) || {}; } catch { st = {}; }
  const ids = Object.keys(parts), ok = o => Array.isArray(o) && o.length === 4 && ids.every(i => o.includes(i));
  let order = ok(st.order) ? st.order.slice() : def.slice();
  const keep = () => { try { localStorage.setItem(KEY, JSON.stringify({ order, w: st.w, h: st.h })); } catch { } };
  st.h = Array.isArray(st.h) && st.h.length === 2 ? st.h : [null, null];

  const cells = {};
  for (const id of ids) {
    const p = parts[id], grip = h('button', { class: 'qgrip', title: 'Trascina su un altro riquadro per scambiarli di posto' }, '⠿');
    // si trascina con il mouse: il riquadro sotto il puntatore si illumina e, al rilascio, i due si scambiano
    grip.addEventListener('pointerdown', e => {
      if (e.button) return; e.preventDefault(); grip.setPointerCapture(e.pointerId); cells[id].classList.add('qdrag'); let over = null;
      const at = m => { const c = document.elementFromPoint(m.clientX, m.clientY)?.closest('.qcell'); return c && c !== cells[id] && root.contains(c) ? c : null; };
      grip.onpointermove = m => { const c = at(m); if (c !== over) { over?.classList.remove('qover'); over = c; over?.classList.add('qover'); } };
      grip.onpointerup = grip.onpointercancel = m => {
        grip.onpointermove = grip.onpointerup = grip.onpointercancel = null; cells[id].classList.remove('qdrag'); over?.classList.remove('qover');
        const to = m.type === 'pointerup' && at(m); if (!to) return;
        const a = order.indexOf(id), b = order.indexOf(to.dataset.q); [order[a], order[b]] = [order[b], order[a]]; keep(); place();
      };
    });
    p.head.append(grip);
    cells[id] = h('div', { class: 'qcell', 'data-q': id }, p.el);
  }

  const colL = h('div', { class: 'qcol' }), colR = h('div', { class: 'qcol' });
  const root = h('div', { class: 'squad' });
  // bordo fra le due colonne
  const vs = h('div', { class: 'psplit v', title: 'Trascina per cambiare la larghezza, doppio clic per quella di partenza' });
  drag(vs, (e0, r) => { const box = root.getBoundingClientRect(); return m => { st.w = clamp((m.clientX - box.left) / box.width, .2, .8); size(); }; });
  vs.addEventListener('dblclick', () => { st.w = null; keep(); size(); });
  // bordo fra i due riquadri di ciascuna colonna
  const hs = [0, 1].map(i => {
    const s = h('div', { class: 'psplit o', title: 'Trascina per cambiare l\'altezza, doppio clic per quella di partenza' });
    drag(s, () => { const box = (i ? colR : colL).getBoundingClientRect(); return m => { st.h[i] = clamp((m.clientY - box.top) / box.height, .12, .88); size(); }; });
    s.addEventListener('dblclick', () => { st.h[i] = null; keep(); size(); });
    return s;
  });
  function drag(el, start) {
    el.addEventListener('pointerdown', e => {
      if (e.button) return; e.preventDefault(); el.setPointerCapture(e.pointerId); el.classList.add('on'); const move = start(e);
      el.onpointermove = move; el.onpointerup = el.onpointercancel = () => { el.onpointermove = el.onpointerup = el.onpointercancel = null; el.classList.remove('on'); keep(); };
    });
  }
  function size() {
    root.style.setProperty('--qw', ((st.w ?? .5) * 100).toFixed(2) + '%');
    [colL, colR].forEach((c, i) => c.style.setProperty('--qh', ((st.h[i] ?? (i ? .5 : .58)) * 100).toFixed(2) + '%'));
  }
  function place() {
    colL.replaceChildren(cells[order[0]], hs[0], cells[order[1]]); colR.replaceChildren(cells[order[2]], hs[1], cells[order[3]]);
    for (const [i, id] of order.entries()) cells[id].dataset.pos = ['tl', 'bl', 'tr', 'br'][i];
  }
  root.append(colL, vs, colR); size(); place();
  return { el: root, order: () => order.slice(), reset() { order = def.slice(); st.w = null; st.h = [null, null]; keep(); size(); place(); } };
}
