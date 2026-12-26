import { S, call, on, h, t, esc, toast, openModal, closeModal, confirmDialog, download, field, select,
  BANDS, MODES, bandBadge, fmtDate, fmtTime, modeOf, num, nav } from './core.js';
import { loadQrzCard } from './qrzcard.js';
import { saveStation } from './settings.js';
import { refreshLog } from './logrefresh.js';
import { awardPage, FIELD_GROUPS, columns, colLabel, template, tableWidth, cell, details, input, otherKeys, qrzOk, paperOk, clublogOk } from './fields.js';

const ROW = 32, PAGE = 200;

function qslBadges(q) {
  const b = (on, l, title, extra = '') => `<span class="badge ${on ? 'ok' : ''}" title="${title}"${extra}>${l}</span>`;
  return b(q.lotw_qsl_rcvd === 'Y', 'L', 'LoTW: ' + (q.lotw_qsl_rcvd === 'Y' ? 'confermato' : q.lotw_qsl_sent === 'Y' ? 'inviato' : 'non inviato')) +
    b(q.eqsl_qsl_rcvd === 'Y', 'E', 'eQSL: ' + (q.eqsl_qsl_rcvd === 'Y' ? 'confermato' : q.eqsl_qsl_sent === 'Y' ? 'inviato' : 'non inviato')) +
    b(qrzOk(q), 'Q', 'QRZ.com: ' + (qrzOk(q) ? 'confermato' : q.app_qrzlog_status === 'N' ? 'non confermato' : q.qrzcom_qso_upload_status === 'Y' ? 'inviato, conferma non nota' : 'non inviato')) +
    b(clublogOk(q), 'C', 'Club Log: ' + (clublogOk(q) ? "confermato, c'è anche nel log dell'altra stazione" : q.clublog_qso_upload_status === 'Y' ? "caricato, non ancora nel log dell'altra stazione" : 'non caricato')) +
    b(paperOk(q), 'P', 'QSL cartacea: ' + (paperOk(q) ? 'ricevuta' + (q.qslrdate ? ' il ' + fmtDate(q.qslrdate) : '') : 'non ricevuta') + ' · clic per segnarla', ' data-paper="1" style="cursor:pointer"');
}

/** Segna a mano la QSL cartacea ricevuta (o la toglie). */
function paperDialog(q, onSaved) {
  const today = new Date().toISOString().slice(0, 10).replace(/-/g, ''), had = paperOk(q);
  const via = select([['B', 'Bureau'], ['D', 'Diretta'], ['M', 'Manager']], had ? String(q.qsl_rcvd_via || 'B').toUpperCase() : 'B');
  const date = h('input', { type: 'date', value: (had && q.qslrdate || today).replace(/(\d{4})(\d{2})(\d{2})/, '$1-$2-$3') });
  const save = async on => {
    const out = { ...q };
    if (on) Object.assign(out, { qsl_rcvd: 'Y', qsl_rcvd_via: via.value, qslrdate: (date.value || '').replace(/-/g, '') || today });
    else Object.assign(out, { qsl_rcvd: 'N', qsl_rcvd_via: '', qslrdate: '' });
    try { await call('qso.save', { qso: out }); closeModal(); toast(on ? `QSL cartacea di ${q.call} segnata` : `QSL cartacea di ${q.call} tolta`, 'ok'); onSaved && onSaved(); }
    catch (e) { toast(e.message, 'error'); }
  };
  openModal(h('div', { class: 'dialog narrow' }, h('header', null, `QSL cartacea — ${q.call}`),
    h('div', { class: 'body' }, h('div', { style: 'flex:1;min-width:0' },
      h('div', { class: 'hint', style: 'margin-bottom:10px' }, `${fmtDate(q.qso_date)} ${fmtTime(q.time_on)} UTC · ${q.band} · ${modeOf(q)}`),
      h('div', { class: 'form' }, field('Ricevuta via', via, 'c6'), field('Data di ricezione', date, 'c6')))),
    h('footer', null, had ? h('button', { class: 'danger', onclick: () => save(false) }, 'Non ricevuta') : null,
      h('button', { onclick: closeModal }, t('Annulla')), h('button', { class: 'primary', onclick: () => save(true) }, 'Segna ricevuta'))));
}

/** Modifica multipla: applica gli stessi valori a tutti i QSO selezionati. */
function bulkEdit(ids, onSaved) {
  const f = {};
  const inp = (k, cls = '') => (f[k] = h('input', { class: cls }));
  const yn = k => (f[k] = select([['', 'non cambiare'], ['Y', 'Sì'], ['N', 'No']], ''));
  const otherK = h('select', null, h('option', { value: '' }, 'nessuno'), Object.entries(FIELD_GROUPS).map(([g, fs]) => h('optgroup', { label: g }, fs.filter(x => !['call', 'qso_date', 'time_on'].includes(x[0])).map(([k, l]) => h('option', { value: k }, l))))), otherV = h('input');
  openModal(h('div', { class: 'dialog' },
    h('header', null, `Modifica multipla — ${ids.length} QSO`),
    h('div', { class: 'body' },
      h('div', { class: 'note', style: 'margin-bottom:14px' }, 'Compila solo i campi da cambiare: quelli lasciati vuoti restano come sono.'),
      h('div', { class: 'form' },
        field(t('Banda'), (f.band = select([['', 'non cambiare'], ...BANDS.map(b => b[0])], '')), 'c3'), field(t('Modo'), inp('mode', 'mono'), 'c3'),
        field('Submode', inp('submode', 'mono'), 'c3'), field(t('Potenza (W)'), inp('tx_pwr', 'mono'), 'c3'),
        field('Nominativo di stazione', inp('station_callsign', 'mono'), 'c4'), field('Mio locatore', inp('my_gridsquare', 'mono'), 'c4'), field('Contest (CONTEST_ID)', inp('contest_id', 'mono'), 'c4'),
        field('Antenna', inp('my_antenna'), 'c6'), field('Radio', inp('my_rig'), 'c6'),
        field(t('Commento'), inp('comment'), 'c12'),
        field('LoTW ricevuta', yn('lotw_qsl_rcvd'), 'c3'), field('eQSL ricevuta', yn('eqsl_qsl_rcvd'), 'c3'), field('QRZ.com inviata', yn('qrzcom_qso_upload_status'), 'c3'), field('QRZ.com confermata', (f.app_qrzlog_status = select([['', 'non cambiare'], ['C', 'Sì'], ['N', 'No']], '')), 'c3'),
        field('Cartacea inviata', yn('qsl_sent'), 'c3'), field('Cartacea ricevuta', yn('qsl_rcvd'), 'c3'),
        field('Un altro campo', otherK, 'c6'), field('Valore', otherV, 'c6'))),
    h('footer', null,
      h('button', { onclick: closeModal }, t('Annulla')),
      h('button', { class: 'primary', onclick: async () => {
        const fields = {}; if (otherK.value && otherV.value.trim()) fields[otherK.value] = otherV.value.trim();
        for (const [k, el] of Object.entries(f)) if (el.value.trim()) fields[k] = el.value.trim();
        if (!Object.keys(fields).length) { toast('Compila almeno un campo', 'warn'); return; }
        try { const r = await call('qso.bulkUpdate', { ids, fields }); closeModal(); toast(`${r.updated} QSO aggiornati`, 'ok'); onSaved && onSaved(); }
        catch (e) { toast(e.message, 'error'); }
      } }, `Applica a ${ids.length} QSO`))));
}

function rowHtml(q, selected, idx, tpl) {
  return `<div class="trow${selected ? ' sel' : ''}" data-id="${q.id}" data-idx="${idx}" style="grid-template-columns:${tpl}">${columns.get().map(k => `<span${k === 'time_on' ? ' class="utc"' : k === 'freq' ? ' class="freq"' : ''}>${cell(k, q, qslBadges)}</span>`).join('')}</div>`;
}

/** Scelta e ordine delle colonne. */
function columnDialog(onDone) {
  let list = [...columns.get()];
  const chosen = h('div', { class: 'colpick' }), add = h('select', { style: 'width:100%', onchange: () => { if (add.value) { list.push(add.value); draw(); chosen.scrollTop = chosen.scrollHeight; } } });
  const move = (i, d) => { const [k] = list.splice(i, 1); list.splice(i + d, 0, k); draw(); };
  function draw() {
    chosen.replaceChildren(...list.map((k, i) => h('div', null, h('span', null, colLabel(k, true)),
      h('button', { class: 'small ghost', title: 'Sposta prima', disabled: i === 0, onclick: () => move(i, -1) }, '▲'), h('button', { class: 'small ghost', title: 'Sposta dopo', disabled: i === list.length - 1, onclick: () => move(i, 1) }, '▼'),
      h('button', { class: 'small ghost', title: 'Togli', onclick: () => { list.splice(i, 1); draw(); } }, '✕'))));
    add.replaceChildren(h('option', { value: '' }, 'Aggiungi una colonna…'), ...columns.all().map(([g, ks]) => [g, ks.filter(k => !list.includes(k))]).filter(x => x[1].length).map(([g, ks]) => h('optgroup', { label: g }, ks.map(k => h('option', { value: k }, colLabel(k, true))))));
    add.value = '';
  }
  draw();
  openModal(h('div', { class: 'dialog narrow' }, h('header', null, 'Colonne del log'), h('div', { class: 'body' }, add, chosen),
    h('footer', null, h('button', { class: 'ghost', style: 'margin-right:auto', onclick: () => { list = columns.defaults(); draw(); } }, 'Ripristina'), h('button', { onclick: closeModal }, t('Annulla')),
      h('button', { class: 'primary', onclick: () => { columns.set(list); closeModal(); onDone(); } }, t('Salva')))));
}

/** Modifica di un QSO: tutti i campi, divisi in schede. */
export function editQso(q, onSaved) {
  const f = {}, pages = {}; let cur = Object.keys(FIELD_GROUPS)[0];
  const size = k => ['comment', 'notes', 'address', 'qslmsg'].includes(k) ? 'c12' : ['name', 'qth', 'email', 'web', 'country', 'my_street', 'qsl_via', 'my_antenna', 'my_rig'].includes(k) ? 'c6' : 'c3';
  for (const [g, fs] of Object.entries(FIELD_GROUPS)) pages[g] = h('div', { class: 'form' }, fs.map(([k, l]) => field(l, (f[k] = input(k, q)), size(k))));
  // campi che DxStation non conosce: si possono comunque vedere, cambiare e aggiungere
  const extra = h('div', { class: 'extrafields' });
  const addRow = (k = '', v = '') => {
    const name = h('input', { class: 'mono', placeholder: 'NOME_CAMPO', value: k.toUpperCase() }); name.readOnly = !!k;
    extra.append(h('div', null, name, h('input', { placeholder: 'valore', value: v })));
  };
  for (const k of otherKeys(q)) addRow(k, q[k]);
  pages['Altri campi'] = h('div', null, h('div', { class: 'hint', style: 'margin-bottom:10px' }, 'Campi ADIF senza un posto proprio. Svuota il valore per toglierli.'), extra, h('button', { class: 'small', style: 'margin-top:8px', onclick: () => addRow() }, 'Aggiungi un campo'));
  const aw = awardPage(q); pages['Diplomi'] = aw.el;
  const tabs = h('div', { class: 'tabs' }), body = h('div');
  const draw = () => { tabs.replaceChildren(...Object.keys(pages).map(g => h('button', { class: g === cur ? 'active' : '', onclick: () => { cur = g; draw(); } }, g))); body.replaceChildren(pages[cur]); };
  draw();
  openModal(h('div', { class: 'dialog wide' },
    h('header', null, `${t('Modifica')} QSO — ${q.call}`),
    h('div', { class: 'body', style: 'min-height:min(470px,60vh)' }, tabs, body),
    h('footer', null,
      h('button', { onclick: closeModal }, t('Annulla')),
      h('button', { class: 'primary', onclick: async () => {
        const out = { ...q };
        for (const [k, el] of Object.entries(f)) out[k] = el.value.trim();
        for (const row of extra.children) {
          const [k, v] = [...row.children].map(e => e.value.trim()); if (!k && !v) continue;
          if (!/^\w+$/.test(k)) { toast(`Nome di campo non valido: ${k || '(vuoto)'}`, 'warn'); return; }
          if (!row.children[0].readOnly && out[k.toLowerCase()] && v) { toast(`Il campo ${k.toUpperCase()} c'è già`, 'warn'); return; }
          out[k.toLowerCase()] = v;
        }
        const refs = aw.value(); if (refs === null) { toast('Scrivi i riferimenti come DIPLOMA:RIFERIMENTO, separati da punto e virgola', 'warn'); return; }
        out.app_l4ong_qso_award_references = refs;
        try { await call('qso.save', { qso: out }); closeModal(); toast('QSO aggiornato', 'ok'); onSaved && onSaved(); }
        catch (e) { toast(e.message, 'error'); }
      } }, t('Salva')))));
}

export default function (view) {
  view.classList.add('flush');
  let filter = { search: '', band: '', mode: '', confirmed: '' };
  let total = 0, gen = 0, lastSel = null;
  const pages = new Map();
  const sel = new Set();

  const count = h('span', { class: 'muted right' });
  const search = h('input', { type: 'search', placeholder: t('Cerca…'), oninput: debounce(() => { filter.search = search.value; reload(); }, 250) });
  const band = select([['', t('Tutte le bande')], ...BANDS.map(b => b[0])], '', { onchange: () => { filter.band = band.value; reload(); } });
  const mode = select([['', t('Tutti i modi')], ...MODES], '', { onchange: () => { filter.mode = mode.value; reload(); } });
  const conf = select([['', 'QSL: ' + t('Tutti')], ['Y', t('Confermati')], ['N', t('Non confermati')]], '', { onchange: () => { filter.confirmed = conf.value; reload(); } });
  const file = h('input', { type: 'file', accept: '.adi,.adif,.txt', class: 'hidden', onchange: doImport });
  const delBtn = h('button', { class: 'danger', disabled: true, onclick: doDelete }, t('Elimina'));
  const editBtn = h('button', { disabled: true, onclick: () => sel.size > 1 ? bulkEdit([...sel], () => reload(true)) : openEdit([...sel][0]) }, t('Modifica'));
  const exp = select([['', 'Esporta…'], ['adif.export', 'ADIF (.adi)'], ['csv.export', 'CSV'], ['cabrillo', 'Cabrillo (contest)']], '', { onchange: () => {
    const v = exp.value; exp.value = '';
    if (v === 'cabrillo') cabrilloDialog(); else if (v) doExport(v);
  } });
  function updateButtons() {
    delBtn.disabled = sel.size === 0; editBtn.disabled = sel.size === 0;
    delBtn.textContent = sel.size > 1 ? `${t('Elimina')} (${sel.size})` : t('Elimina');
    editBtn.textContent = sel.size > 1 ? `${t('Modifica')} (${sel.size})` : t('Modifica');
  }
  function cabrilloDialog() {
    const contest = h('input', { class: 'mono', placeholder: 'CQ-WW-SSB' });
    const cat = select(['SINGLE-OP', 'MULTI-OP', 'CHECKLOG'], 'SINGLE-OP');
    const from = h('input', { class: 'mono', placeholder: 'AAAAMMGG', maxlength: '8' }), to = h('input', { class: 'mono', placeholder: 'AAAAMMGG', maxlength: '8' });
    openModal(h('div', { class: 'dialog narrow' },
      h('header', null, 'Esporta Cabrillo'),
      h('div', { class: 'body' }, h('div', { class: 'form' },
        field('Nome del contest (come richiesto dal regolamento)', contest, 'c12'), field('Categoria operatore', cat, 'c12'),
        field('Dal giorno', from, 'c6'), field('Al giorno', to, 'c6')),
        h('div', { class: 'hint', style: 'margin-top:12px' }, 'Vengono esportati i QSO che rispettano i filtri del log e le date indicate. Lo scambio usa i campi STX/SRX se presenti, altrimenti la zona CQ: controlla il file prima di inviarlo.')),
      h('footer', null, h('button', { onclick: closeModal }, t('Annulla')),
        h('button', { class: 'primary', onclick: async () => {
          if (!contest.value.trim()) { toast('Indica il nome del contest', 'warn'); contest.focus(); return; }
          try {
            const r = await call('cabrillo.export', { ...filter, from: from.value.trim(), to: to.value.trim(), contest: contest.value.trim(), category: cat.value });
            download(r.name, r.text); closeModal(); toast(`File Cabrillo creato: ${r.name}`, 'ok');
          } catch (e) { toast(e.message, 'error'); }
        } }, 'Esporta'))));
  }

  const preview = h('aside', { class: 'preview hidden' });
  let prevTm = 0, prevFor = '';
  const vs = h('div', { class: 'vscroll', tabindex: '0' });
  const spacer = h('div');
  const rows = h('div', { class: 'rows' });
  const empty = h('div', { class: 'empty hidden' });
  vs.append(spacer, rows, empty);
  const head = h('div', { class: 'thead' }); let tpl = '';
  function setColumns() {
    tpl = template(); const w = tableWidth() + 'px';
    head.style.gridTemplateColumns = tpl; head.replaceChildren(...columns.get().map(k => h('span', { title: colLabel(k, true) }, colLabel(k))));
    head.style.minWidth = rows.style.minWidth = spacer.style.width = w;
  }
  setColumns();

  view.append(
    h('div', { class: 'toolbar' }, search, band, mode, conf,
      h('button', { class: 'primary', onclick: () => nav('entry') }, '+ ' + t('Nuovo QSO')), editBtn, delBtn,
      h('button', { onclick: () => file.click() }, t('Importa ADIF')), exp, h('button', { onclick: () => columnDialog(() => { setColumns(); draw(); }) }, 'Colonne'), h('button', { onclick: refreshLog, title: 'Completa paesi, zone, diplomi e conferme' }, 'Aggiorna i dati'), file, count),
    h('div', { class: 'logbody' },
      h('div', { class: 'logmain' },
        h('div', { class: 'theadbox' }, head), vs),
      preview));

  // Anteprima a destra: dati del QSO selezionato e scheda QRZ.com della stazione
  function showPreview() {
    clearTimeout(prevTm);
    const q = sel.size === 1 ? findRow([...sel][0]) : null;
    if (!q) { prevFor = ''; preview.classList.add('hidden'); preview.replaceChildren(); return; }
    preview.classList.remove('hidden');
    const key = q.id + '|' + q.call;
    if (key === prevFor) return;
    prevFor = key;
    const cardBox = h('div', { style: 'margin-top:14px' }); const recBox = h('div');
    preview.replaceChildren(
      h('div', { class: 'row' }, h('span', { class: 'pcall' }, q.call),
        h('button', { class: 'small ghost right', title: 'Chiudi anteprima', onclick: () => { sel.clear(); for (const el of rows.querySelectorAll('.trow.sel')) el.classList.remove('sel'); updateButtons(); showPreview(); } }, '✕')),
      h('div', { class: 'muted', style: 'margin-bottom:10px' }, q.country || ''),
      h('div', { class: 'row', style: 'margin-bottom:10px' },
        h('button', { class: 'small', onclick: () => openEdit(q.id) }, t('Modifica')),
        h('button', { class: 'small', onclick: () => nav('entry', { call: q.call, band: q.band, mode: modeOf(q), freq: q.freq, grid: q.gridsquare }) }, 'Nuovo QSO con questa stazione')),
      recBox, details(q), cardBox);
    // registrazione dell'audio del QSO, se c'è
    call('rec.has', { ids: [q.id] }).then(r => { if (prevFor !== key || !r.includes(String(q.id))) return; const au = h('audio', { controls: true, preload: 'none', style: 'width:100%' });
      recBox.replaceChildren(h('div', { class: 'row', style: 'margin-bottom:4px' }, h('b', null, 'Registrazione del QSO')), au, h('div', { class: 'row' }, h('button', { class: 'small', onclick: async () => { try { const x = await call('rec.get', { id: q.id }); au.src = 'data:audio/wav;base64,' + x.data; au.play(); } catch (e) { toast(e.message, 'error'); } } }, '▶ Ascolta'),
        h('button', { class: 'small ghost', onclick: async () => { if (await confirmDialog('Cancellare la registrazione?', 'Il QSO resta nel log; si cancella solo il file audio.', 'Cancella', true)) { await call('rec.delete', { id: q.id }); recBox.replaceChildren(); } } }, 'Cancella la registrazione'))); }).catch(() => {});
    prevTm = setTimeout(() => loadQrzCard(cardBox, q.call, () => prevFor === key), 250);
  }

  function debounce(fn, ms) { let tm; return () => { clearTimeout(tm); tm = setTimeout(fn, ms); }; }

  async function loadPage(p) {
    if (pages.has(p)) return;
    pages.set(p, null);
    const g = gen;
    try {
      const r = await call('qso.list', { ...filter, limit: PAGE, offset: p * PAGE });
      if (g !== gen) return;
      pages.set(p, r.rows);
      total = r.total;
      spacer.style.height = total * ROW + 'px';
      count.textContent = `${num(total)} QSO`;
      draw();
    } catch (e) { toast(e.message, 'error'); }
  }

  function draw() {
    const first = Math.max(0, Math.floor(vs.scrollTop / ROW) - 6);
    const n = Math.ceil(vs.clientHeight / ROW) + 14;
    let html = '';
    for (let i = first; i < Math.min(total, first + n); i++) {
      const p = Math.floor(i / PAGE), pg = pages.get(p);
      if (pg === undefined) loadPage(p);
      const q = pg && pg[i - p * PAGE];
      html += q ? rowHtml(q, sel.has(String(q.id)), i, tpl) : `<div class="trow" style="grid-template-columns:${tpl}"><span class="muted">…</span></div>`;
    }
    rows.style.transform = `translateY(${first * ROW}px)`;
    rows.innerHTML = html;
    const filtered = filter.search || filter.band || filter.mode || filter.confirmed;
    empty.classList.toggle('hidden', total > 0 || pages.get(0) == null);
    empty.innerHTML = filtered ? '<b>Nessun QSO corrisponde ai filtri</b>Prova a modificare la ricerca.'
      : `<b>${t('Nessun QSO nel log')}</b>Inserisci un QSO a mano, importa un file ADIF oppure apri FT8-FT4-FT2.`;
    updateButtons();
    if (pages.get(0) != null) showPreview();
  }

  function reload(keepScroll) {
    gen++; pages.clear(); prevFor = '';
    if (!keepScroll) { sel.clear(); lastSel = null; vs.scrollTop = 0; }
    loadPage(0);
  }

  function findRow(id) {
    for (const pg of pages.values()) { const q = pg && pg.find(x => String(x.id) === String(id)); if (q) return q; }
    return null;
  }
  function openEdit(id) { const q = findRow(id); if (q) editQso(q, () => reload(true)); }

  rows.addEventListener('click', e => {
    const r = e.target.closest('.trow'); if (!r || !r.dataset.id) return;
    if (e.target.closest('[data-paper]')) { const q = findRow(r.dataset.id); if (q) paperDialog(q, () => reload(true)); return; }
    const id = r.dataset.id, idx = +r.dataset.idx;
    if (e.shiftKey && lastSel != null) {
      // intervallo dall'ultima riga cliccata a questa (solo le righe già caricate)
      if (!e.ctrlKey) sel.clear();
      for (let i = Math.min(lastSel, idx); i <= Math.max(lastSel, idx); i++) {
        const p = Math.floor(i / PAGE), pg = pages.get(p), q = pg && pg[i - p * PAGE];
        if (q) sel.add(String(q.id));
      }
    } else {
      if (e.ctrlKey) { sel.has(id) ? sel.delete(id) : sel.add(id); }
      else { sel.clear(); sel.add(id); }
      lastSel = idx;
    }
    // aggiorna solo l'evidenziazione: ridisegnare le righe qui annullerebbe il doppio clic
    for (const el of rows.querySelectorAll('.trow')) el.classList.toggle('sel', sel.has(el.dataset.id));
    updateButtons();
    showPreview();
  });
  rows.addEventListener('dblclick', e => { const r = e.target.closest('.trow'); if (r && r.dataset.id) openEdit(r.dataset.id); });
  vs.addEventListener('scroll', () => { head.parentElement.scrollLeft = vs.scrollLeft; requestAnimationFrame(draw); });
  vs.addEventListener('keydown', e => {
    if (e.key === 'Delete' && sel.size) doDelete();
    if (e.key === 'Enter' && sel.size === 1) openEdit([...sel][0]);
  });
  const ro = new ResizeObserver(draw); ro.observe(vs);

  async function doDelete() {
    const ids = [...sel];
    if (!ids.length) return;
    const one = ids.length === 1 && findRow(ids[0]);
    const ok = await confirmDialog('Eliminare?', one ? `Il QSO con ${one.call} del ${fmtDate(one.qso_date)} verrà eliminato dal log. Non si può annullare.`
      : `${ids.length} QSO verranno eliminati dal log. Non si può annullare.`, t('Elimina'));
    if (!ok) return;
    try { await call('qso.delete', { ids }); toast(`${ids.length} QSO eliminati`, 'ok'); } catch (e) { toast(e.message, 'error'); }
  }

  async function doImport() {
    const f = file.files[0]; if (!f) return;
    file.value = '';
    toast(`Importazione di ${f.name} in corso…`);
    try {
      const r = await call('adif.import', { text: await f.text() });
      openModal(h('div', { class: 'dialog narrow' },
        h('header', null, 'Importazione completata'),
        h('div', { class: 'body' },
          h('dl', { class: 'kv' }, h('dt', null, 'QSO aggiunti'), h('dd', null, num(r.added)), h('dt', null, 'Già a log'), h('dd', null, num(r.dupes)), h('dt', null, 'Completati con dati nuovi'), h('dd', null, num(r.updated)),
            h('dt', null, 'Campi ADIF nel file'), h('dd', null, num(r.fieldCount)),
            h('dt', null, 'Record con errori'), h('dd', null, num(r.errorCount))),
          r.errors.length ? h('div', { class: 'note', style: 'margin-top:12px;max-height:160px;overflow:auto' }, r.errors.map(x => h('div', null, x))) : null,
          Object.keys(r.station).length ? h('div', { class: 'note', style: 'margin-top:12px' }, h('div', null, 'Nel file ci sono anche i dati della tua stazione. Vuoi usarli per i prossimi QSO?'), h('div', { class: 'mono', style: 'margin:6px 0 8px' }, Object.values(r.station).join(', ')),
            h('button', { class: 'small', onclick: async e => { const b = e.currentTarget; b.disabled = true; try { await saveStation(r.station); b.textContent = 'Dati salvati'; } catch (x) { b.disabled = false; toast(x.message, 'error'); } } }, 'Usa questi dati')) : null),
        h('footer', null, h('button', { class: 'primary', onclick: closeModal }, t('Chiudi')))));
    } catch (e) { toast('Importazione non riuscita: ' + e.message, 'error'); }
  }

  async function doExport(cmd) {
    try { const r = await call(cmd, filter); download(r.name, r.text); toast(`Esportati ${num(total)} QSO in ${r.name}`, 'ok'); }
    catch (e) { toast(e.message, 'error'); }
  }

  const offs = ['qso.added', 'qso.updated', 'log.changed'].map(ev => on(ev, debounce(() => reload(true), 150)));
  reload();
  return () => { prevFor = ''; clearTimeout(prevTm); offs.forEach(f => f()); ro.disconnect(); };
}
