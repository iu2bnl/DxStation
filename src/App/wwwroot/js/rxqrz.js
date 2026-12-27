import { S, on, h } from './core.js';
import { loadQrzCard } from './qrzcard.js';

/** Riquadro della pagina FT8-FT4-FT2: la scheda QRZ.com (o HamQTH) della stazione che si sta chiamando o collegando. */
export function rxQrz() {
  const title = h('span', null, 'QRZ'), body = h('div', { class: 'rxqrzbody' });
  const el = h('section', { class: 'rxcol rxqrz' }, h('header', null, title), body);
  let shown = null, seq = 0, tm = 0, closed = false;

  function update() {
    tm = 0; if (closed) return;
    const c = String((S.tx && S.tx.dx) || '').trim().toUpperCase();
    if (c === shown) return; // la scheda si chiede una volta per stazione
    shown = c; const my = ++seq;
    title.textContent = c ? 'QRZ · ' + c : 'QRZ';
    if (!c) { body.replaceChildren(h('div', { class: 'empty' }, h('b', null, 'Nessuna stazione scelta'), 'Fai doppio clic su una stazione: qui compare la sua scheda di QRZ.com')); return; }
    loadQrzCard(body, c, () => my === seq && !closed);
  }
  const later = () => { if (!tm) tm = setTimeout(update, 300); };
  const offs = [on('tx', later)]; document.addEventListener('tx-changed', later);
  update();
  return { el, close() { closed = true; clearTimeout(tm); offs.forEach(f => f()); document.removeEventListener('tx-changed', later); } };
}
