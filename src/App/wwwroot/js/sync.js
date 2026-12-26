import { call, on, h, toast, confirmDialog, num, nav } from './core.js';

const INFO = {
  lotw: 'Firma e invio tramite TQSL installato sul PC. Le conferme si scaricano con utente e password LoTW.',
  qrz: 'Caricamento dei QSO e scarico del logbook con la chiave API di QRZ.com: i QSO che mancano vengono aggiunti al log e le conferme QRZ segnate.',
  clublog: 'Caricamento con il token API personale di Club Log, fino a 100 QSO per volta. Lo scarico segna i QSO già presenti su Club Log, le conferme LoTW e gli abbinamenti con il log dell\'altra stazione.',
  eqsl: 'Caricamento dei QSO e scarico delle conferme ricevute (inbox).',
  hrdlog: 'Caricamento in tempo reale con nominativo e codice di upload. HRDLog.net non permette di scaricare né il log né le conferme.',
};

const DL = {
  lotw: 'Scarica da LoTW le conferme arrivate dall\'ultimo scarico',
  qrz: 'Scarica il logbook QRZ: aggiunge al log i QSO che mancano, segna quelli già su QRZ e le conferme QRZ',
  eqsl: 'Scarica dall\'inbox di eQSL le conferme ricevute',
  clublog: 'Segna i QSO già presenti su Club Log, le conferme LoTW e gli abbinamenti con il log dell\'altra stazione',
};
const DONE = {
  lotw: r => `LoTW: ${num(r.total)} conferme ricevute, ${num(r.matched)} abbinate al log`,
  eqsl: r => `eQSL: ${num(r.total)} conferme ricevute, ${num(r.matched)} abbinate al log`,
  qrz: r => `QRZ.com: ${num(r.total)} QSO letti, ${num(r.matched)} già nel log, ${num(r.added)} aggiunti, ${num(r.confirmed)} confermati`,
  clublog: r => `Club Log: ${num(r.total)} QSO sul servizio, ${num(r.matched)} trovati nel log (${num(r.uploaded)} segnati come caricati), ${num(r.lotw)} conferme LoTW nuove, ${num(r.matches)} abbinamenti nuovi` + (r.unmatched ? `. ${num(r.unmatched)} QSO di Club Log non sono nel log.` : ''),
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
          s.id === 'eqsl' ? [h('dt', null, 'Ultimo scarico'), h('dd', null, st.eqslLastSync || 'mai')] : null,
          s.id === 'qrz' ? [h('dt', null, 'Ultimo scarico'), h('dd', null, st.qrzLastSync || 'mai')] : null,
          s.id === 'clublog' ? [h('dt', null, 'Ultimo scarico'), h('dd', null, st.clublogLastSync || 'mai')] : null,
          s.rejected ? [h('dt', null, 'Rifiutati dal servizio'), h('dd', null, num(s.rejected))] : null),
        s.lastError ? h('div', { class: 'note', style: 'margin-top:10px;border-color:var(--err)' }, 'Ultimo errore: ' + s.lastError,
          s.rejected ? h('div', { class: 'hint', style: 'margin-top:4px' }, `${num(s.rejected)} QSO sono stati rifiutati da ${s.name} (per esempio per il modo o le date): correggili nel log e premi «Riprova la coda adesso», oppure svuota la coda.`) : null) : null,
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
          s.id === 'hrdlog' ? h('button', { disabled: true, title: 'HRDLog.net non offre lo scarico del log o delle conferme' }, 'Scarica conferme') : h('button', { disabled: !s.enabled, title: DL[s.id], onclick: async e => {
            e.target.disabled = true; toast(`Scarico da ${s.name}…`);
            try { const r = await call('sync.download', { service: s.id }); toast(DONE[s.id](r), 'ok', 12000); }
            catch (err) { toast(`${s.name}: ${err.message}`, 'error', 10000); }
            load();
          } }, 'Scarica conferme'),
          s.id === 'clublog' && s.notSent ? h('button', { class: 'ghost', title: 'Per un arretrato grande: salva un file ADIF da caricare a mano su clublog.org (Upload)', onclick: async () => {
            try { const r = await call('sync.export', { service: 'clublog' }); toast(`${num(r.count)} QSO salvati in ${r.file}. Caricalo su clublog.org (Upload), poi premi «Segna come già inviati».`, 'ok', 15000); }
            catch (err) { toast(err.message, 'error'); }
          } }, 'Esporta ADIF') : null,
          s.queued ? h('button', { class: 'ghost danger', onclick: async () => { load(await call('sync.clearQueue', { service: s.id })); } }, 'Svuota coda') : null)))),
      h('div', { class: 'note', style: 'margin-top:14px' },
        'Con il caricamento in tempo reale ogni nuovo QSO viene inviato subito ai servizi attivi. Se manca la rete resta in coda e viene ritentato ogni 5 minuti. ',
        'Un errore di credenziali ferma il servizio finché non correggi le impostazioni, per evitare blocchi dell\'account.'));
  }
  const off = on('sync', st => load(st));
  load();
  return () => { disposed = true; off(); };
}
