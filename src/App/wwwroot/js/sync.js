import { call, on, h, toast, confirmDialog, num, nav } from './core.js';

const INFO = {
  lotw: 'Firma e invio tramite TQSL installato sul PC. Le conferme si scaricano con utente e password LoTW.',
  qrz: 'Caricamento con la chiave API del logbook QRZ.com (richiede abbonamento QRZ).',
  clublog: 'Caricamento in tempo reale con email, app password e chiave API.',
  eqsl: 'Caricamento dei QSO e scarico delle conferme ricevute (inbox).',
  hrdlog: 'Caricamento in tempo reale con nominativo e codice di upload.',
};

export default function (view) {
  let disposed = false;
  async function load(st) {
    try { st = st || await call('sync.status'); } catch (e) { toast(e.message, 'error'); return; }
    if (disposed) return;
    view.replaceChildren(
      h('div', { class: 'row', style: 'margin-bottom:14px' },
        h('span', { class: 'dot ' + (st.busy ? 'tx' : 'ok') }), h('span', null, st.busy ? 'Caricamento in corso…' : 'Nessun caricamento in corso'),
        h('button', { class: 'right', onclick: async () => { await call('sync.retry'); toast('Nuovo tentativo avviato'); } }, 'Riprova la coda adesso'),
        h('button', { onclick: () => nav('settings', { tab: 'online' }) }, 'Configura i servizi')),
      h('div', { class: 'grid cols-2' }, st.services.map(s => h('div', { class: 'card' },
        h('div', { class: 'row', style: 'margin-bottom:8px' },
          h('b', { style: 'font-size:16px' }, s.name),
          h('span', { class: 'badge ' + (s.blocked ? 'err' : s.enabled ? 'ok' : '') }, s.blocked ? 'Fermo: da correggere' : s.enabled ? (s.realtime ? 'Attivo · tempo reale' : 'Attivo · manuale') : 'Non attivo')),
        h('div', { class: 'hint', style: 'margin-bottom:10px' }, INFO[s.id]),
        h('dl', { class: 'kv' },
          h('dt', null, 'In coda'), h('dd', null, num(s.queued)), h('dt', null, 'QSO non ancora inviati'), h('dd', null, num(s.notSent)),
          s.id === 'lotw' ? [h('dt', null, 'TQSL'), h('dd', null, st.tqsl || 'non trovato'), h('dt', null, 'Ultimo scarico'), h('dd', null, st.lotwLastSync || 'mai')] : null,
          s.id === 'eqsl' ? [h('dt', null, 'Ultimo scarico'), h('dd', null, st.eqslLastSync || 'mai')] : null),
        s.lastError ? h('div', { class: 'note', style: 'margin-top:10px;border-color:var(--err)' }, 'Ultimo errore: ' + s.lastError) : null,
        h('div', { class: 'row', style: 'margin-top:12px' },
          h('button', { disabled: !s.enabled || !s.notSent, onclick: async () => {
            if (!await confirmDialog(`Caricare su ${s.name}?`, `${num(s.notSent)} QSO non ancora inviati verranno caricati su ${s.name}. L'operazione non si può annullare dal programma.`, 'Carica')) return;
            const r = await call('sync.enqueueAll', { service: s.id }).catch(e => toast(e.message, 'error'));
            if (r) toast(`${num(r.queued)} QSO messi in coda per ${s.name}`, 'ok');
          } }, `Carica i non inviati (${num(s.notSent)})`),
          h('button', { class: 'ghost', disabled: !s.notSent, title: 'Utile dopo aver importato un log già caricato in passato', onclick: async () => {
            if (!await confirmDialog('Segnare come già inviati?', `${num(s.notSent)} QSO verranno segnati come già presenti su ${s.name}, senza caricarli.`, 'Segna')) return;
            await call('sync.markAllSent', { service: s.id }).catch(e => toast(e.message, 'error')); load();
          } }, 'Segna come già inviati'),
          (s.id === 'lotw' || s.id === 'eqsl') ? h('button', { disabled: !s.enabled, onclick: async e => {
            e.target.disabled = true; toast(`Scarico delle conferme da ${s.name}…`);
            try { const r = await call('sync.download', { service: s.id }); toast(`${s.name}: ${num(r.total)} conferme ricevute, ${num(r.matched)} abbinate al log`, 'ok', 8000); }
            catch (err) { toast(err.message, 'error', 8000); }
            load();
          } }, 'Scarica conferme') : null,
          s.queued ? h('button', { class: 'ghost danger', onclick: async () => { load(await call('sync.clearQueue', { service: s.id })); } }, 'Svuota coda') : null)))),
      h('div', { class: 'note', style: 'margin-top:14px' },
        'Con il caricamento in tempo reale ogni nuovo QSO viene inviato subito ai servizi attivi. Se manca la rete resta in coda e viene ritentato ogni 5 minuti. ',
        'Un errore di credenziali ferma il servizio finché non correggi le impostazioni, per evitare blocchi dell\'account.'));
  }
  const off = on('sync', st => load(st));
  load();
  return () => { disposed = true; off(); };
}
