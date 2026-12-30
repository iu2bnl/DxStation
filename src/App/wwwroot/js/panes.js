import { h, uiZoom } from './core.js';

const KEY = 'dxstation.rxsize';
const size = (() => { try { return JSON.parse(localStorage.getItem(KEY)) || {}; } catch { return {}; } })();
const keep = () => { try { localStorage.setItem(KEY, JSON.stringify(size)); } catch { } };

/** Bordo da trascinare fra due finestre. vertical: quota della prima sul totale (con px: larghezza in pixel della seconda); altrimenti altezza in pixel. Doppio clic: misura automatica. */
export function splitter(key, { vertical, px, before, after, min = 200, minAfter = 200, max = 900, apply }) {
  const el = h('div', { class: 'psplit ' + (vertical ? 'v' : 'o'), title: 'Trascina per cambiare la misura, doppio clic per quella automatica' });
  const show = () => apply(size[key] ?? null);
  el.addEventListener('pointerdown', e => {
    if (e.button) return; e.preventDefault(); el.setPointerCapture(e.pointerId); el.classList.add('on');
    const z = uiZoom(), a = before(), r = a.getBoundingClientRect(), x0 = vertical ? e.clientX : e.clientY, s0 = (vertical ? r.width : r.height) / z, aw = vertical ? after().getBoundingClientRect().width / z : 0, tot = s0 + aw; // in punti CSS
    el.onpointermove = m => {
      const s = s0 + ((vertical ? m.clientX : m.clientY) - x0) / z;
      if (vertical && px) size[key] = Math.round(Math.max(minAfter, Math.min(max, tot - min, tot - s))); // la seconda finestra ha una larghezza fissa
      else if (vertical) { const w = Math.max(min, Math.min(tot - minAfter, s)); size[key] = w / (tot - w); } else size[key] = Math.round(Math.max(min, Math.min(max, s)));
      show();
    };
    el.onpointerup = el.onpointercancel = () => { el.onpointermove = el.onpointerup = el.onpointercancel = null; el.classList.remove('on'); keep(); };
  });
  el.addEventListener('dblclick', () => { delete size[key]; keep(); show(); });
  show(); return el;
}

/** Finestre da portare a tutta pagina: pulsante, doppio clic sul titolo, Esc per tornare. */
export function maximizer(view, topOf, changed) {
  let cur = null; const buttons = new Map();
  function set(el) {
    if (cur) cur.classList.remove('maxpane'); cur = el && el !== cur ? el : null;
    view.classList.toggle('maxed', !!cur); if (cur) { view.scrollTop = 0; cur.classList.add('maxpane'); view.style.setProperty('--maxtop', topOf() + 'px'); }
    for (const [e, b] of buttons) { b.textContent = e === cur ? '🗗' : '⛶'; b.title = e === cur ? 'Riduci (Esc)' : 'Ingrandisci'; }
    changed(cur);
  }
  const key = e => { if (e.key === 'Escape' && cur && document.getElementById('modal').classList.contains('hidden')) { e.stopPropagation(); set(null); } };
  addEventListener('keydown', key, true);
  return {
    button(el) { const b = h('button', { class: 'maxbtn', title: 'Ingrandisci', onclick: e => { e.stopPropagation(); set(el); } }, '⛶'); buttons.set(el, b); return b; },
    drop(el) { if (el === cur) set(null); buttons.delete(el); }, is: el => cur === el, off: () => { if (cur) set(null); }, close() { removeEventListener('keydown', key, true); },
  };
}
