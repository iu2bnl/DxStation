// Contest in fonia e CW dalla pagina SSB-CW: numero progressivo, controllo dei doppi e scambio per i tasti F.
import { S, call, on, h, toast, field, openModal, closeModal, t } from './core.js';

/** Numero da inviare: tre cifre, e in CW, se scelto, le cifre tagliate (0 = T, 9 = N). */
export const nrText = (n, cw, cut) => { const s = String(n).padStart(3, '0'); return cw && cut ? s.replace(/0/g, 'T').replace(/9/g, 'N') : s; };

export function contestBar(qso) {
  let st = { on: false, next: 1, dupe: false, count: 0, settings: S.settings.contest || {} }, seq = 0, dead = false;
  const rcv = h('input', { class: 'mono crcv', placeholder: 'es. 001 o MI', maxlength: '20', spellcheck: 'false', autocomplete: 'off',
    onkeydown: e => { if (e.key === 'Enter') { e.preventDefault(); qso.save(); } if (e.key === 'Escape') { rcv.value = ''; } } });
  const name = h('b'), nr = h('b', { class: 'mono cnr' }), count = h('span', { class: 'muted' }), dupe = h('span', { class: 'badge err hidden' }, 'DOPPIO');
  const bar = h('div', { class: 'cbar hidden' }, h('span', { class: 'lab' }, 'Contest'), name, h('span', { class: 'lab' }, 'Inviato'), nr, h('span', { class: 'lab' }, 'Ricevuto'), rcv, dupe, count);
  const btn = h('button', { class: 'small', title: 'Contest: numero progressivo, doppi e scambio', onclick: setup }, 'Contest');

  function draw() {
    const s = st.settings || {}; bar.classList.toggle('hidden', !st.on); btn.classList.toggle('on', !!st.on);
    name.textContent = s.name || ''; nr.textContent = (s.exch ? s.exch + ' · ' : '') + String(st.next).padStart(3, '0');
    count.textContent = st.count === 1 ? '1 QSO nel contest' : `${st.count} QSO nel contest`; dupe.classList.toggle('hidden', !st.dupe);
    dupe.title = st.dupe ? 'Questo nominativo è già a log nel contest, su questa banda e in questo modo' : '';
  }
  async function refresh() {
    const v = qso.values(), my = ++seq;
    try { const r = await call('contest.state', { call: v.call, band: v.band, mode: v.mode }); if (my === seq && !dead) { st = r; S.settings.contest = r.settings; draw(); } } catch { }
  }
  function setup() {
    const s = st.settings || {}; const onBox = h('input', { type: 'checkbox' }); onBox.checked = !!s.on;
    const nm = h('input', { value: s.name || '', placeholder: 'es. CQ-WW-SSB', maxlength: '40' }), start = h('input', { type: 'number', class: 'mono', min: '1', value: s.start || 1 });
    const exch = h('input', { class: 'mono', value: s.exch || '', placeholder: 'vuoto = solo il numero', maxlength: '20' }), cut = h('input', { type: 'checkbox' }); cut.checked = !!s.cut;
    const ok = async () => {
      const n = nm.value.trim(); if (onBox.checked && !n) { toast('Scrivi il nome del contest', 'warn'); nm.focus(); return; }
      try { st = await call('contest.set', { on: onBox.checked, name: n, start: Math.max(1, Math.round(+start.value) || 1), exch: exch.value.trim().toUpperCase(), cut: cut.checked, ...qso.values() }); S.settings.contest = st.settings; draw(); closeModal(); }
      catch (e) { toast(e.message, 'error'); }
    };
    openModal(h('div', { class: 'dialog' }, h('header', null, 'Contest'), h('div', { class: 'body' }, h('div', { style: 'grid-column:1/-1;flex:1;min-width:0' },
      h('label', { class: 'chk', style: 'margin-bottom:10px' }, onBox, 'Sto facendo un contest'),
      h('div', { class: 'form' }, field('Nome del contest (ADIF CONTEST_ID)', nm, 'c6'), field('Primo numero', start, 'c2'), field('Scambio fisso da inviare', exch, 'c4')),
      h('label', { class: 'chk', style: 'margin-top:10px' }, cut, 'In CW manda le cifre tagliate (0 = T, 9 = N)'),
      h('div', { class: 'hint', style: 'margin-top:10px' }, 'Il numero progressivo riparte dall\'ultimo salvato con questo nome di contest. Ogni QSO salvato riceve CONTEST_ID, il numero inviato (STX) e quanto hai scritto in «Ricevuto» (SRX o SRX_STRING). Nei testi CW e nei tasti F usa {NR} per il numero e {EXCH} per lo scambio fisso.'))),
      h('footer', null, h('button', { onclick: closeModal }, t('Annulla')), h('button', { class: 'primary', onclick: ok }, t('Salva')))));
  }

  const offs = [on('contest', refresh), on('qso.added', refresh), on('log.changed', refresh)];
  refresh();
  return {
    el: bar, btn, refresh, get: () => st,
    /** Campi del contest da aggiungere al QSO che si salva. */
    fill(q) {
      if (!st.on) return; const s = st.settings || {}, r = rcv.value.trim().toUpperCase();
      q.contest_id = s.name; q.stx = String(st.next); if (s.exch) q.stx_string = s.exch;
      if (r) { if (/^\d+$/.test(r)) q.srx = String(+r); else q.srx_string = r; }
    },
    saved() { rcv.value = ''; refresh(); },
    vars: cw => ({ NR: nrText(st.next, cw, st.settings && st.settings.cut), EXCH: (st.settings && st.settings.exch) || '' }),
    close() { dead = true; offs.forEach(f => f()); },
  };
}
