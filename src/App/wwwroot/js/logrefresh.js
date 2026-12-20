// Finestra "Aggiorna i dati del log".
import { S, call, on, h, num, toast, openModal, closeModal } from './core.js';

export async function refreshLog() {
  const running = await call('log.refreshStatus').catch(() => null);
  const lookup = S.settings.lookup.provider !== 'none', conf = ['lotw', 'eqsl'].some(s => S.settings[s] && S.settings[s].user && S.secrets[s + '.password']);
  const c1 = h('input', { type: 'checkbox', disabled: !lookup }), c2 = h('input', { type: 'checkbox', disabled: !conf }); c2.checked = conf;
  const state = h('div', { style: 'margin-top:14px' }), bar = h('div', { class: 'prog' }, h('i', { style: 'width:0;background:var(--accent)' }));
  const go = h('button', { class: 'primary', onclick: async () => { try { paint({ running: true, step: 'Copia di sicurezza', done: 0, total: 0 }); await call('log.refresh', { online: c1.checked, confirmations: c2.checked }); } catch (e) { toast(e.message, 'error'); go.disabled = false; } } }, 'Aggiorna');
  const stop = h('button', { class: 'hidden', onclick: () => call('log.refreshStop') }, 'Interrompi'), close = h('button', { onclick: () => { closeModal(); } }, 'Chiudi');
  function paint(p) {
    go.disabled = !!p.running; stop.classList.toggle('hidden', !p.running || !p.total);
    if (p.running) { bar.firstChild.style.width = p.total ? 100 * p.done / p.total + '%' : '100%'; state.replaceChildren(h('div', { class: 'row' }, h('b', null, p.step), p.total ? h('span', { class: 'mono' }, `${num(p.done)} / ${num(p.total)}`) : null), bar); return; }
    if (p.error) { state.replaceChildren(h('div', { class: 'note' }, p.error)); return; }
    if (p.cancelled) { state.replaceChildren(h('div', { class: 'note' }, 'Interrotto: i dati già trovati sono stati salvati.')); return; }
    const row = (k, v) => [h('dt', null, k), h('dd', null, num(v))];
    state.replaceChildren(h('dl', { class: 'kv' }, row('QSO completati', p.changed), row('Campi aggiunti', p.fields), row('Riferimenti di diplomi aggiunti', p.refs), c1.checked ? row('QSO completati da internet', p.cards) : null, c2.checked ? row('Conferme abbinate', p.conf) : null), p.file ? h('div', { class: 'hint', style: 'margin-top:8px;overflow-wrap:anywhere' }, h('span', null, 'Copia salvata in'), ': ' + p.file) : '', p.notes && p.notes.length ? h('div', { class: 'note', style: 'margin-top:10px' }, p.notes.map(x => h('div', null, x))) : '');
  }
  const off = on('log.refresh', p => { if (!state.isConnected) { off(); return; } paint(p); });
  openModal(h('div', { class: 'dialog' }, h('header', null, 'Aggiorna i dati del log'), h('div', { class: 'body' },
    h('p', { style: 'margin-top:0' }, 'Completa tutti i QSO con paese, zone, coordinate, distanza, prefisso e riferimenti dei diplomi. Prima viene salvata una copia del log; i valori già presenti non vengono cambiati.'),
    h('div', null, h('label', { class: 'chk' }, c2, 'Scarica anche le conferme da LoTW ed eQSL')), conf ? null : h('div', { class: 'hint' }, 'Servono utente e password di LoTW o eQSL nelle Impostazioni.'),
    h('div', { style: 'margin-top:8px' }, h('label', { class: 'chk' }, c1, 'Cerca nome, città, locatore e contea su QRZ.com o HamQTH')), h('div', { class: 'hint' }, lookup ? 'Una richiesta al secondo: con un log grande può servire molto tempo. Si può interrompere.' : 'Serve la ricerca nominativi attiva nelle Impostazioni.'), state), h('footer', null, stop, close, go)));
  if (running) paint(running);
}
