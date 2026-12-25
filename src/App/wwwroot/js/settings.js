import { S, call, on, h, t, toast, openModal, closeModal, field, select, refreshInit, confirmDialog, num } from './core.js';
import { dxTab } from './dxsettings.js';
import { generalSections, radioTab, audioTab, reportingSections } from './station.js';

// Legge / scrive un valore annidato, es. "out.port"
const get = (o, path) => path.split('.').reduce((a, k) => (a == null ? a : a[k]), o);
function set(o, path, v) { const p = path.split('.'); const last = p.pop(); let a = o; for (const k of p) a = a[k] = a[k] || {}; a[last] = v; }

function buildForm() {
  const inputs = [], secrets = [];
  const txt = (path, attrs = {}) => { const el = h('input', { value: get(S.settings, path) ?? '', ...attrs }); inputs.push([path, el, 'text']); return el; };
  const numI = (path, attrs = {}) => { const el = h('input', { class: 'mono', type: 'number', value: get(S.settings, path) ?? '', ...attrs }); inputs.push([path, el, 'num']); return el; };
  const area = (path, attrs = {}) => { const el = h('textarea', { rows: 3, class: 'mono', value: get(S.settings, path) ?? '', ...attrs }); inputs.push([path, el, 'text']); return el; };
  const chk = (path, label) => { const el = h('input', { type: 'checkbox' }); el.checked = !!get(S.settings, path); inputs.push([path, el, 'bool']); return h('label', { class: 'chk' }, el, label); };
  const sel = (path, options) => { const el = select(options, get(S.settings, path) ?? ''); inputs.push([path, el, 'text']); return el; };
  const sec = (name) => { const el = h('input', { type: 'password', autocomplete: 'new-password', placeholder: S.secrets[name] ? '•••••••• (salvata)' : 'non impostata' }); secrets.push([name, el]); return el; };
  const collect = () => {
    const settings = JSON.parse(JSON.stringify(S.settings)), sc = {};
    for (const [path, el, kind] of inputs) set(settings, path, kind === 'bool' ? el.checked : kind === 'num' ? Number(el.value) || 0 : el.value.trim());
    // questi valori si cambiano nella pagina FT8-FT4-FT2: qui non vanno riportati a quelli letti all'avvio
    delete settings.tx; delete settings.cw; for (const k of ['mode', 'dial', 'device', 'channel']) if (settings.rx) delete settings.rx[k];
    for (const [path, el, kind] of inputs) if (path.startsWith('tx.')) set(settings, path, kind === 'bool' ? el.checked : kind === 'num' ? Number(el.value) || 0 : el.value);
    settings.callsign = (settings.callsign || '').toUpperCase();
    for (const [name, el] of secrets) if (el.value) sc[name] = el.value;
    return { settings, secrets: sc };
  };
  return { area, txt, numI, chk, sel, sec, collect };
}

// Campi che appartengono al profilo di stazione
const PROFILE_FIELDS = ['callsign', 'grid', 'operator', 'power', 'antenna', 'rigName', 'myName', 'myStreet', 'myPostal', 'myCity', 'myCnty', 'myState'];
function syncProfile(s) {
  const p = (s.profiles || []).find(x => x.name === s.profile);
  if (p) for (const k of PROFILE_FIELDS) p[k] = s[k] || '';
}

/** Salva alcuni dati di stazione (per esempio quelli trovati in un file importato), anche nel profilo attivo. */
export async function saveStation(values) {
  const s = { ...values }, profiles = S.settings.profiles || [];
  if (S.settings.profile) s.profiles = profiles.map(p => p.name === S.settings.profile ? { ...p, ...values } : p);
  await call('settings.save', { settings: s }); await refreshInit();
}

async function saveAll(F, extra = {}, mutate = null) {
  const data = F.collect();
  Object.assign(data.settings, extra);
  syncProfile(data.settings);          // le modifiche ai campi valgono per il profilo attivo
  if (mutate) mutate(data.settings);
  const langChanged = data.settings.lang !== S.settings.lang;
  await call('settings.save', data);
  if (langChanged) { location.reload(); return; }
  await refreshInit();
  document.dispatchEvent(new CustomEvent('settings-changed'));
}

function profileBar(F) {
  const profiles = S.settings.profiles || [];
  const run = async (mutate, msg) => { try { await saveAll(F, {}, mutate); toast(msg, 'ok'); } catch (e) { toast(e.message, 'error'); } };
  const sel = select(profiles.length ? profiles.map(p => p.name) : [['', '(profilo unico)']], S.settings.profile || '', {
    disabled: !profiles.length,
    onchange: () => run(s => {
      const p = s.profiles.find(x => x.name === sel.value);
      s.profile = sel.value;
      for (const k of PROFILE_FIELDS) s[k] = p[k] || '';
    }, `Profilo attivo: ${sel.value}`),
  });
  const add = () => {
    const name = h('input', { placeholder: 'es. Casa, Portatile, Contest' });
    const ok = () => {
      const n = name.value.trim();
      if (!n) { name.focus(); return; }
      if (profiles.some(p => p.name.toLowerCase() === n.toLowerCase())) { toast('Esiste già un profilo con questo nome', 'warn'); return; }
      closeModal();
      run(s => {
        s.profiles = s.profiles || [];
        // il primo profilo creato conserva i dati attuali; i successivi partono da una copia da modificare
        const p = { name: n }; for (const k of PROFILE_FIELDS) p[k] = s[k] || '';
        s.profiles.push(p); s.profile = n;
      }, `Profilo «${n}» creato: ora puoi modificarne i dati`);
    };
    openModal(h('div', { class: 'dialog narrow' }, h('header', null, 'Nuovo profilo di stazione'),
      h('div', { class: 'body', onkeydown: e => { if (e.key === 'Enter') ok(); } }, field('Nome del profilo', name),
        h('div', { class: 'hint', style: 'margin-top:10px' }, 'Il nuovo profilo parte dai dati attuali (nominativo, locatore, potenza, antenna, radio): modificali e salva.')),
      h('footer', null, h('button', { onclick: closeModal }, t('Annulla')), h('button', { class: 'primary', onclick: ok }, 'Crea profilo'))));
  };
  const del = () => run(s => {
    s.profiles = s.profiles.filter(x => x.name !== s.profile);
    const p = s.profiles[0];
    s.profile = p ? p.name : '';
    if (p) for (const k of PROFILE_FIELDS) s[k] = p[k] || '';
  }, 'Profilo eliminato');
  return h('div', { class: 'row', style: 'margin-bottom:14px' }, h('span', { class: 'muted' }, 'Profilo:'), sel,
    h('button', { class: 'small', onclick: add }, 'Nuovo profilo'),
    profiles.length ? h('button', { class: 'small ghost danger', onclick: del }, 'Elimina profilo') : null,
    h('span', { class: 'hint' }, 'Ogni profilo ha nominativo, locatore, potenza, antenna e radio propri. I nuovi QSO usano il profilo attivo.'));
}

// Schede della pagina
const TABS = [['station', 'Stazione'], ['radio', 'Radio'], ['audio', 'Audio'], ['ft8', 'FT8-FT4-FT2'], ['log', 'Log'], ['online', 'Servizi online'], ['dx', 'DX e avvisi'], ['apps', 'Altri programmi'], ['look', 'Aspetto'], ['data', 'Programma e copie']];
let tab = 'station';

export default function (view, params) {
  if (params && params.tab) { tab = params.tab; delete params.tab; }
  const F = buildForm();
  const section = (title, ...kids) => h('div', { class: 'card settings-section' }, h('h2', null, title), ...kids);
  const pages = {}, page = (name, ...kids) => pages[name] = h('div', null, ...kids);
  const radio = radioTab(F, section, () => saveAll(F)), rep = reportingSections(F, section), gen = generalSections(F, section), dx = dxTab(F, section, () => saveAll(F));
  const bar = h('div', { class: 'tabs', style: 'margin:0' }, TABS.map(([id, name]) => h('button', { 'data-tab': id, onclick: () => { tab = id; showTab(); view.scrollTop = 0; } }, name)));
  const showTab = () => { for (const k in pages) pages[k].classList.toggle('hidden', k !== tab); for (const b of bar.children) b.classList.toggle('active', b.dataset.tab === tab); };
  const test = (service, label = 'Prova connessione') => h('button', { class: 'small', onclick: async e => {
    e.target.disabled = true;
    try { await saveAll(F); const r = await call('sync.test', { service }); toast(r.message, r.ok ? 'ok' : 'error', 7000); }
    catch (err) { toast(err.message, 'error'); }
    e.target.disabled = false;
  } }, label);
  const svc = (id, name, ...fields) => section(name,
    h('div', { class: 'row', style: 'margin-bottom:12px' }, F.chk(id + '.enabled', 'Attiva'), F.chk(id + '.realtime', 'Carica ogni QSO in tempo reale')),
    h('div', { class: 'form' }, ...fields));

  view.append(
    h('div', { class: 'row', style: 'margin-bottom:10px;position:sticky;top:0;background:var(--bg);padding:2px 0 8px;z-index:5' },
      h('button', { class: 'primary', onclick: async () => { try { await saveAll(F); toast('Impostazioni salvate', 'ok'); } catch (e) { toast(e.message, 'error'); } } }, 'Salva impostazioni'),
      h('span', { class: 'hint' }, 'Password e chiavi vengono cifrate con Windows (DPAPI) e non sono mai mostrate.'), h('div', { style: 'flex-basis:100%' }, bar)),

    page('radio', ...radio.els, gen.region), page('audio', ...audioTab(F, section)), page('ft8', gen.rx, gen.tx, gen.dec, rep.save, gen.files), page('apps', rep.udp, rep.out),

    page('station', section(t('Stazione'), profileBar(F), h('div', { class: 'form' },
      field(t('Nominativo'), F.txt('callsign', { class: 'mono', style: 'text-transform:uppercase' }), 'c3'), field(t('Locatore'), F.txt('grid', { class: 'mono' }), 'c3'),
      field('Operatore (nome)', F.txt('operator'), 'c3'), field(t('Potenza (W)'), F.txt('power', { class: 'mono' }), 'c3'),
      field('Antenna', F.txt('antenna'), 'c6'), field('Radio', F.txt('rigName'), 'c6'),
      field('Nome e cognome', F.txt('myName'), 'c6'), field('Via', F.txt('myStreet'), 'c6'), field('CAP', F.txt('myPostal', { class: 'mono' }), 'c2'), field('Città', F.txt('myCity'), 'c4'), field('Provincia o stato (sigla)', F.txt('myState', { class: 'mono' }), 'c3'), field('Contea', F.txt('myCnty'), 'c3'),
      h('div', { class: 'c12 hint' }, 'Nome, indirizzo e città vengono scritti in ogni nuovo QSO, nei campi ADIF MY_… Restano nel log e nei file che esporti: non vengono inviati ai servizi online.')))),

    page('log', section('Nuovi QSO', F.chk('solar', 'Aggiungi ai nuovi QSO flusso solare e indici A e K (dal bollettino pubblico del NOAA)')),
    gen.worked),

    page('online', section('Ricerca nominativi (lookup)', h('div', { class: 'form' },
      field('Servizio', F.sel('lookup.provider', [['none', 'Nessuno (solo paese dal prefisso)'], ['hamqth', 'HamQTH (gratuito)'], ['qrz', 'QRZ.com XML (abbonamento)']]), 'c4'),
      field('Utente QRZ.com', F.txt('lookup.qrzUser'), 'c4'), field('Password QRZ.com', F.sec('lookup.qrzPassword'), 'c4'),
      h('div', { class: 'c4' }, test('lookup')), field('Utente HamQTH', F.txt('lookup.hamqthUser'), 'c4'), field('Password HamQTH', F.sec('lookup.hamqthPassword'), 'c4'))),

    svc('lotw', 'LoTW (ARRL)',
      field('Station Location di TQSL (nome esatto)', F.txt('lotw.location'), 'c4'), field('Utente LoTW (per le conferme)', F.txt('lotw.user'), 'c4'), field('Password LoTW', F.sec('lotw.password'), 'c4'),
      field('Percorso di tqsl.exe (vuoto = automatico)', F.txt('lotw.tqslPath', { class: 'mono' }), 'c8'), h('div', { class: 'c4', style: 'align-self:end' }, test('lotw', 'Cerca TQSL'))),
    svc('qrz', 'QRZ.com Logbook', field('Chiave API del logbook', F.sec('qrz.apiKey'), 'c8'), h('div', { class: 'c4', style: 'align-self:end' }, test('qrz')),
      h('div', { class: 'c12 hint' }, 'La chiave è nel tuo logbook su qrz.com, in Settings > API. Con la chiave si caricano i QSO e, dalla pagina Sincronizzazione, si scarica il logbook: i QSO che mancano vengono aggiunti al log e le conferme QRZ vengono segnate. Serve l\'abbonamento XML Logbook Data di QRZ.')),
    svc('clublog', 'Club Log',
      field('Token API (inizia con cl_)', F.sec('clublog.token'), 'c8'), field('Nominativo (vuoto = il tuo)', F.txt('clublog.callsign', { class: 'mono' }), 'c4'), h('div', { class: 'c4' }, test('clublog')),
      h('div', { class: 'c8 hint' }, 'Crea il token su clublog.org, in Settings → API → «Create token», e incollalo qui: Club Log lo mostra una volta sola. Email, password e app password non servono più. Il nominativo deve essere un log del tuo account Club Log.')),
    svc('eqsl', 'eQSL.cc', field('Utente (nominativo)', F.txt('eqsl.user'), 'c4'), field('Password', F.sec('eqsl.password'), 'c4'), field('QTH Nickname', F.txt('eqsl.qthNickname'), 'c4'),
      h('div', { class: 'c12 hint' }, 'Utente, password e QTH Nickname devono essere scritti esattamente come su eQSL.cc, con le stesse maiuscole. Il QTH Nickname è in My Profile > QTH Profiles: serve se hai più profili, e le date del profilo devono comprendere i QSO.')),
    svc('hrdlog', 'HRDLog.net', field('Nominativo (vuoto = il tuo)', F.txt('hrdlog.callsign', { class: 'mono' }), 'c4'), field('Codice di upload', F.sec('hrdlog.code'), 'c4'),
      h('div', { class: 'c12 hint' }, 'Il codice di upload è quello che HRDLog.net ti manda per email (si trova anche nel tuo profilo su hrdlog.net).')),
    rep.psk),

    page('dx', ...dx.dx),
    page('look', section(t('Aspetto'), h('div', { class: 'form' },
      field(t('Tema'), F.sel('theme', [['dark', t('Scuro')], ['light', t('Chiaro')]]), 'c3'), field(t('Lingua'), F.sel('lang', [['it', 'Italiano'], ['en', 'English']]), 'c3'), ...gen.look))),
    page('data', dx.app, section('Dati',
      h('dl', { class: 'kv', style: 'margin-bottom:12px' },
        h('dt', null, 'Cartella dei dati'), h('dd', null, S.dataDir), h('dt', null, 'File dei paesi (cty)'), h('dd', null, `${S.cty.version || '—'} · ${S.cty.entities} entità`),
        h('dt', null, 'Versione'), h('dd', null, S.version)),
      h('div', { class: 'row' },
        h('button', { onclick: async e => { e.target.disabled = true; try { const r = await call('cty.update'); toast(`File dei paesi aggiornato: ${r.version} (${r.entities} entità)`, 'ok'); await refreshInit(); } catch (err) { toast('Aggiornamento non riuscito: ' + err.message, 'error'); } e.target.disabled = false; } }, 'Aggiorna il file dei paesi'),
        h('button', { onclick: async () => { try { const r = await call('backup.now'); toast('Copia di sicurezza salvata in ' + r.file, 'ok', 8000); } catch (err) { toast(err.message, 'error'); } } }, 'Crea copia di sicurezza (ADIF)'),
        h('span', { class: 'hint' }, 'Una copia ADIF viene creata automaticamente ogni giorno (ultime 14).'))),
    section('Copia di sicurezza completa e ripristino', backupBox())));
  showTab();
  const offs = [on('rig', radio.onRig), on('psk', rep.onPsk)];
  return () => offs.forEach(f => f());
}

/** Copia completa (log, impostazioni, password, registrazioni) in un file ZIP, anche nella cartella del cloud; ripristino. */
function backupBox() {
  const box = h('div'); let st = null;
  const size = n => n > 1048576 ? (n / 1048576).toFixed(1).replace('.', ',') + ' MB' : Math.max(1, Math.round(n / 1024)) + ' kB';
  const when = s => new Date(s * 1000).toLocaleString(undefined, { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
  const set = async a => { try { st = await call('backup.set', a); draw(); } catch (e) { toast(e.message, 'error'); } };
  async function full(btn) {
    btn.disabled = true; btn.textContent = 'Copia in corso…';
    try { const r = await call('backup.full'); toast(r.cloud ? 'Copia completa salvata, anche nel cloud' : r.cloudError ? 'Copia salvata sul PC, ma non nel cloud: ' + r.cloudError : 'Copia completa salvata', r.cloudError ? 'warn' : 'ok', 8000); }
    catch (e) { toast(e.message, 'error', 8000); }
    load();
  }
  async function restore(file, at, qsos) {
    if (!await confirmDialog('Ripristinare questa copia?', `Il log e le impostazioni tornano come erano il ${when(at)} (${qsos} QSO). I dati attuali non si perdono: vengono spostati nella cartella backup. Il programma si riavvia.`, 'Ripristina', true)) return;
    try { const r = await call('backup.restore', { file }); toast(r.restart ? 'Ripristino pronto: DxStation si riavvia' : 'Ripristino pronto: chiudi e riapri DxStation', 'ok', 10000); } catch (e) { toast(e.message, 'error', 8000); }
  }
  function draw() {
    if (!st) return; const b = st.settings || {};
    const auto = h('input', { type: 'checkbox', onchange: () => set({ auto: auto.checked }) }), rec = h('input', { type: 'checkbox', onchange: () => set({ rec: rec.checked }) }); auto.checked = b.auto !== false; rec.checked = b.rec !== false;
    const keep = select([5, 10, 20, 50].map(n => [String(n), `ultime ${n}`]), String(b.keep || 10), { onchange: () => set({ keep: +keep.value }) });
    const cloud = select([['', 'Nessuna: solo sul PC'], ...st.found.map(f => [f.path, `${f.name} · ${f.path}`]), ...(b.cloud && !st.found.some(f => f.path === b.cloud) ? [[b.cloud, b.cloud]] : [])], b.cloud || '', { onchange: () => set({ cloud: cloud.value }) });
    const other = h('button', { class: 'small', onclick: async () => { const r = await call('backup.pickFolder'); if (r.folder) set({ cloud: r.folder }); } }, 'Scegli un\'altra cartella…');
    const go = h('button', { class: 'primary', onclick: () => full(go) }, 'Crea copia completa adesso');
    const pick = h('button', { onclick: async () => { const r = await call('backup.pickFile'); if (!r.file) return; const it = st.items.find(x => x.file === r.file); restore(r.file, it ? it.at : Date.now() / 1000, it ? it.qsos : '?'); } }, 'Ripristina da un file…');
    box.replaceChildren(
      h('div', { class: 'form' }, field('Cartella del cloud (OneDrive, Google Drive, Dropbox)', h('div', { class: 'row' }, cloud, other), 'c8'), field('Copie da tenere', keep, 'c2')),
      h('div', { class: 'row', style: 'margin:10px 0' }, h('label', { class: 'chk' }, auto, 'Copia automatica dopo ogni sessione e alla chiusura'), h('label', { class: 'chk' }, rec, 'Comprendi le registrazioni dei QSO')),
      h('div', { class: 'row' }, go, pick, h('span', { class: 'hint' }, st.last ? 'Ultima copia: ' + when(st.last) : 'Nessuna copia completa finora')),
      h('div', { class: 'hint', style: 'margin:8px 0' }, `La copia contiene log, impostazioni, password (leggibili solo da questo utente di Windows) e registrazioni. Sul PC sta in ${st.dir}${st.cloudDir ? '; nel cloud in ' + st.cloudDir : ''}. Il programma del cloud (OneDrive o Google Drive per desktop) la carica da solo. La copia automatica parte venti minuti dopo l'ultimo QSO, e alla chiusura del programma.`),
      st.items.length ? h('table', { class: 'simple' }, h('thead', null, h('tr', null, ['Data', 'QSO', 'Dove', 'Dimensione', 'Registrazioni', ''].map(x => h('th', null, x)))),
        h('tbody', null, st.items.slice(0, 30).map(x => h('tr', null, h('td', { class: 'mono' }, when(x.at)), h('td', null, num(x.qsos)), h('td', null, x.cloud ? 'Cloud' : 'PC'), h('td', null, size(x.size)), h('td', null, x.rec ? 'sì' : 'no'),
          h('td', null, h('button', { class: 'small', onclick: () => restore(x.file, x.at, x.qsos) }, 'Ripristina')))))) : '');
  }
  const load = () => call('backup.list').then(r => { st = r; draw(); }).catch(e => toast(e.message, 'error'));
  load(); return box;
}

/** Procedura guidata del primo avvio. */
export function wizard() {
  const F = buildForm();
  const callEl = F.txt('callsign', { class: 'call', placeholder: 'IK1ABC' });
  const gridEl = F.txt('grid', { class: 'mono', placeholder: 'JN45ol', maxlength: '8' });
  const dlg = h('div', { class: 'dialog narrow', 'data-locked': true },
    h('header', null, 'Benvenuto in DxStation'),
    h('div', { class: 'body' }, h('div', { style: 'flex:1;min-width:0' },
      h('p', { style: 'margin-top:0' }, 'Bastano due dati per cominciare. Potrai cambiare tutto in seguito dalle Impostazioni.'),
      h('div', { class: 'form' },
        field('Il tuo nominativo', callEl, 'c12'),
        field('Il tuo locatore (Maidenhead)', gridEl, 'c12')),
      h('div', { class: 'note', style: 'margin-top:14px' }, 'Per FT8, FT4 e FT2 non servono altri programmi: collega la radio in Impostazioni → Radio e Audio, poi apri FT8-FT4-FT2.'))),
    h('footer', null, h('button', { class: 'primary', onclick: async () => {
      if (!/^[A-Za-z0-9/]{3,}$/.test(callEl.value.trim())) { toast('Inserisci il tuo nominativo', 'warn'); callEl.focus(); return; }
      if (gridEl.value.trim() && !/^[A-Ra-r]{2}\d{2}([A-Xa-x]{2})?(\d{2})?$/.test(gridEl.value.trim())) { toast('Locatore non valido (es. JN45 o JN45ol)', 'warn'); gridEl.focus(); return; }
      try { await saveAll(F, { setupDone: true }); closeModal(); toast('Tutto pronto. Buoni DX!', 'ok'); }
      catch (e) { toast(e.message, 'error'); }
    } }, 'Comincia')));
  openModal(dlg);
}
