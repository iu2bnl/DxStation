import { S, call, h, t, rigMode, toast, field, select, openModal, closeModal, confirmDialog } from './core.js';
import { configureTx, setTx } from './tx.js';

// Impostazioni: radio, audio, FT8-FT4-FT2, log e invio ad altri programmi.
const mono = { class: 'mono' };
const opts = (...a) => a;
const FONTS = [['', 'Predefinito'], 'Segoe UI', 'Arial', 'Calibri', 'Tahoma', 'Verdana'];
const DECFONTS = [['', 'Predefinito'], 'Consolas', 'Cascadia Mono', 'Courier New', 'Lucida Console'];

/** Sezioni che stanno in schede diverse: ognuna va nella scheda del suo argomento. */
export function generalSections(F, section) {
  return {
    region: section('Limiti di banda', h('div', { class: 'form' },
      field('Regione IARU (limiti di banda in trasmissione)', F.sel('ui.region', [['0', 'Tutte'], ['1', 'Regione 1: Europa, Africa'], ['2', 'Regione 2: Americhe'], ['3', 'Regione 3: Asia, Oceania']]), 'c6'),
      h('div', { class: 'c12 hint' }, 'I limiti della regione sono indicativi: valgono comunque quelli della tua licenza.'))),
    look: [field('Zoom dell\'interfaccia', F.sel('ui.zoom', [['auto', 'Automatico (rimpicciolisce sugli schermi piccoli)'], ['1', '100%'], ['0.9', '90%'], ['0.85', '85%'], ['0.8', '80%'], ['0.75', '75%']]), 'c4'),
      field('Carattere del programma', F.sel('ui.font', FONTS), 'c4'), field('Dimensione', F.numI('ui.fontSize', { min: 10, max: 20 }), 'c2'),
      h('div', { class: 'c12' }, F.chk('ui.miles', 'Distanze in miglia'))],
    dec: section('Elenco delle decodifiche', h('div', { class: 'form' },
      field('Carattere delle decodifiche', F.sel('ui.decFont', DECFONTS), 'c4'), field('Dimensione', F.numI('ui.decSize', { min: 10, max: 22 }), 'c2'),
      field('Paese nelle decodifiche', F.sel('ui.country', [['name', 'Nome'], ['prefix', 'Solo prefisso'], ['none', 'Non mostrarlo']]), 'c4'),
      h('div', { class: 'c6' }, F.chk('ui.sep', 'Riga di separazione fra un intervallo e l\'altro')), h('div', { class: 'c6' }, F.chk('ui.newestBottom', 'Messaggi nuovi in basso')),
      h('div', { class: 'c6' }, F.chk('ui.txToQso', 'Mostra i messaggi trasmessi nel riquadro del QSO')), h('div', { class: 'c6' }, F.chk('ui.hidePartial', 'Nascondi i messaggi trasmessi solo in parte')))),
    tx: section('Trasmissione', h('div', { class: 'form' },
      h('div', { class: 'c6' }, F.chk('tx.qsyTx', 'Permetti di cambiare la frequenza TX mentre trasmetti')), h('div', { class: 'c6' }, F.chk('tx.cwid', 'Nominativo in CW dopo il 73')),
      field('Nominativo in CW ogni (minuti, 0 = mai)', F.numI('tx.cwidEvery', { min: 0, max: 60 }), 'c4'), field('Durata dell\'accordo (secondi)', F.numI('tx.tuneSecs', { min: 3, max: 60 }), 'c4'), field('Fermati dopo minuti senza risposta', F.numI('tx.watchdog', { min: 1, max: 30 }), 'c4'))),
    rx: section('Ricezione', h('div', { class: 'form' },
      h('div', { class: 'c6' }, F.chk('rx.autoStart', 'Avvia la ricezione insieme a DxStation')), h('div', { class: 'c6' }, F.chk('rx.restoreDial', 'All\'avvio riporta la radio all\'ultima frequenza usata')),
      field('Decodifica da (Hz)', F.numI('rx.fmin'), 'c3'), field('Decodifica fino a (Hz)', F.numI('rx.fmax'), 'c3'))),
    files: section('Registrazioni e file di testo', h('div', { class: 'form' },
      field('Salva l\'audio ricevuto (WAV)', F.sel('rx.saveWav', [['none', 'Mai'], ['decoded', 'Solo con decodifiche'], ['all', 'Sempre']]), 'c4'), field('Cartella dei WAV (vuota = cartella dei dati)', F.txt('rx.wavDir', mono), 'c8'),
      field('ALL.TXT', F.sel('rx.allTxt', [['none', 'Non scriverlo'], ['decoded', 'Messaggi decodificati'], ['debug', 'Decodificati e diagnostica']]), 'c4'),
      h('div', { class: 'c8 hint', style: 'align-self:end' }, 'In FT8 l\'audio occupa circa 2 GB al giorno e non viene cancellato da solo. ALL.TXT sta nella cartella dei dati.'))),
    worked: section('Già collegati: quali QSO contano', h('div', { class: 'form' },
      h('div', { class: 'c6' }, F.chk('log.myCall', 'Solo quelli fatti con il nominativo attuale')), h('div', { class: 'c6' }, F.chk('log.myGrid', 'Solo quelli fatti dal locatore attuale')),
      h('div', { class: 'c4', style: 'align-self:end' }, F.chk('log.sinceOn', 'Solo da questa data in poi')), field('Data e ora UTC (AAAAMMGGhhmmss)', F.txt('log.since', { ...mono, placeholder: '20260101000000', maxlength: '14' }), 'c4'),
      h('div', { class: 'c12 hint' }, 'Vale per i colori delle decodifiche, della mappa e degli spot (paese nuovo, banda nuova, già collegato). Il log non cambia.'))),
  };
}

const meterText = r => [r.s != null ? `S ${r.s >= 0 ? '9' + (r.s > 0 ? '+' + Math.round(r.s) : '') : Math.max(0, Math.round(9 + r.s / 6))}` : '', r.watt != null ? `${Math.round(r.watt)} W` : '', r.swr != null ? `ROS ${r.swr.toFixed(1)}` : '', r.powerSet != null ? `potenza impostata ${r.powerSet} W` : ''].filter(Boolean).join(' · ');

export function radioTab(F, section, save) {
  const type = F.sel('rig.type', [['yaesu', 'Yaesu via USB (FT-710, FTDX10, FTDX101, FT-991A, FT-891)'], ['rigctld', 'Hamlib rigctld (rete)'], ['omnirig', 'OmniRig']]);
  const serial = F.sel('rig.serial', [['', 'Scegli…'], ...(S.settings.rig.serial ? [S.settings.rig.serial] : [])]);
  const enabled = F.chk('rig.enabled', 'Collega la radio'), mode = F.sel('rig.mode', [['data', 'DATA-U (consigliato)'], ['usb', 'USB (SSB)'], ['none', 'Non cambiarlo']]);
  const split = F.sel('rig.split', [['none', 'Nessuno'], ['rig', 'Con il VFO B'], ['fake', 'Fake It (sposta il dial)']]);
  const state = h('div', { class: 'note', style: 'margin-top:12px' });
  const show = r => { state.textContent = !r.enabled ? 'Radio non attivata' : r.connected ? `Collegata: ${r.model}${r.baud ? ' a ' + r.baud + ' baud' : ''} · ${r.freq.toFixed(6)} MHz · ${rigMode(r.mode)}${r.split ? ' · split' : ''}${meterText(r) ? ' · ' + meterText(r) : ''}` : `Non collegata: ${r.error || 'in attesa di risposta'}`; state.style.borderColor = r.connected ? 'var(--ok)' : r.enabled ? 'var(--warn)' : ''; };
  show(S.rig);
  const ports = async () => { const cur = serial.value, p = await call('rig.ports').catch(() => []); const all = [...new Set([...p, cur].filter(Boolean))]; serial.replaceChildren(h('option', { value: '' }, all.length ? 'Scegli…' : 'Nessuna porta COM'), ...all.map(x => h('option', { value: x }, x))); serial.value = cur; };
  ports();
  const busy = (label, fn, cls = '') => h('button', { class: cls, onclick: async e => { e.preventDefault(); const b = e.currentTarget; b.disabled = true; try { await fn(); } catch (err) { toast(err.message, 'error', 8000); } b.disabled = false; } }, label);
  const yaesu = h('div', { class: 'form c12' }, field('Porta COM', serial, 'c3'),
    field('Velocità', F.sel('rig.baud', [['0', 'Automatica'], '4800', '9600', '19200', '38400', '115200']), 'c3'),
    field('Bit di dati', F.sel('rig.dataBits', ['8', '7']), 'c2'), field('Bit di stop', F.sel('rig.stopBits', ['1', '2']), 'c2'),
    h('div', { class: 'c2', style: 'align-self:end' }, h('button', { class: 'small', onclick: e => { e.preventDefault(); ports(); } }, 'Aggiorna')),
    field('Controllo di flusso', F.sel('rig.handshake', [['none', 'Nessuno'], ['xon', 'XON/XOFF'], ['rts', 'RTS/CTS']]), 'c4'),
    field('Forza DTR', F.sel('rig.dtr', [['', 'No'], ['high', 'Alto'], ['low', 'Basso']]), 'c4'), field('Forza RTS', F.sel('rig.rts', [['', 'No'], ['high', 'Alto'], ['low', 'Basso']]), 'c4'),
    h('div', { class: 'c12 hint' }, 'Con un solo cavo USB la FT-710 crea due porte: il CAT è sulla «Enhanced COM Port». Forzare RTS o DTR sulla porta Standard può mandare la radio in trasmissione.'));
  const net = h('div', { class: 'form c12' }, field('Host rigctld', F.txt('rig.host', mono), 'c4'), field('Porta rigctld', F.numI('rig.port'), 'c3'),
    field('Audio di trasmissione', F.sel('tx.audioSrc', [['', 'Come impostato nella radio'], ['data', 'Posteriore / dati'], ['mic', 'Anteriore / microfono']]), 'c4'));
  const omni = h('div', { class: 'form c12' }, field('Radio di OmniRig', F.sel('rig.omniRig', [['1', 'Rig 1'], ['2', 'Rig 2']]), 'c4'), h('div', { class: 'c8 hint', style: 'align-self:end' }, 'La radio si configura nel programma OmniRig.'));
  const draw = () => { yaesu.classList.toggle('hidden', type.value !== 'yaesu'); net.classList.toggle('hidden', type.value !== 'rigctld'); omni.classList.toggle('hidden', type.value !== 'omnirig'); };
  type.addEventListener('change', draw); draw();

  const find = async () => {
    await save(); const r = await call('rig.find');
    if (!r.found.length) { toast(r.ports.length ? `Nessuna radio Yaesu risponde su ${r.ports.join(', ')}: controlla che sia accesa e che nessun altro programma usi la porta` : 'Nessuna porta COM: collega la radio e installa il driver USB Yaesu', 'error', 9000); return; }
    const f = r.found[0]; enabled.querySelector('input').checked = true; type.value = 'yaesu'; await ports(); serial.value = f.port; draw(); await save();
    toast(`Trovata ${f.model} su ${f.port} a ${f.baud} baud`, 'ok', 7000);
  };
  const preset = async () => { enabled.querySelector('input').checked = true; type.value = 'yaesu'; mode.value = 'data'; split.value = 'fake'; draw(); await setTx({ ptt: 'cat' }); await find(); };
  return { onRig: show, els: [
    section('Collegamento', h('div', { class: 'row', style: 'margin-bottom:12px' }, busy('Configura per FT-710', preset, 'primary'), h('span', { class: 'hint' }, 'Cerca la radio sulle porte COM e imposta modo dati, split «Fake It» e PTT via CAT.')),
      h('div', { class: 'form' }, h('div', { class: 'c4', style: 'align-self:end' }, enabled), field('Radio', type, 'c6'), field('Lettura ogni (s)', F.numI('rig.poll', { min: 0.5, max: 99, step: 0.5 }), 'c2'), yaesu, net, omni), state,
      h('div', { class: 'row', style: 'margin-top:12px' },
        busy('Trova la radio', find), busy('Prova CAT', async () => { await save(); const r = await call('rig.test'); toast(`${r.model}: ${r.freq.toFixed(6)} MHz, ${rigMode(r.mode)}`, 'ok', 6000); }),
        busy('Prova PTT', async () => { if (await confirmDialog('Prova PTT', 'La radio va in trasmissione per tre secondi, senza audio. Antenna o carico fittizio collegati?', 'Trasmetti')) { S.tx = await call('rig.ptt'); } }),
        busy('Accendi la radio', async () => { await call('rig.power', { on: true }); toast('Comando di accensione inviato: servono alcuni secondi', 'ok', 5000); }),
        busy('Spegni la radio', async () => { if (await confirmDialog('Spegni la radio', 'Spegnere la radio collegata?', 'Spegni')) await call('rig.power', { on: false }); }))),
    section('Modo e split', h('div', { class: 'form' },
      field('Modo della radio', mode, 'c4'), field('Split', split, 'c4'),
      h('div', { class: 'c12 hint' }, 'Con lo split la nota trasmessa resta fra 1500 e 2000 Hz, così le armoniche dell\'audio non escono dalla radio. «Fake It» sposta il dial solo mentre trasmetti.'))),
    section('PTT', h('div', { class: 'row' }, busy('Configura la trasmissione…', async () => configureTx()), h('span', { class: 'hint' }, 'CAT, RTS, DTR o VOX, e anticipo sull\'audio. RTS e DTR possono usare la stessa porta del CAT.')),
      h('div', { class: 'hint', style: 'margin-top:10px' }, 'Nella FT-710 la sorgente audio dei dati (DATA MOD SOURCE) va su USB dal menu della radio: DxStation non modifica i menu.')),
  ] };
}

export function audioTab(F, section) {
  const inp = h('select'), out = h('select');
  const load = async () => {
    const [r, rx] = await Promise.all([call('rx.devices').catch(e => ({ devices: [], error: e.message })), call('rx.status')]); if (r.error) toast(r.error, 'error');
    const fill = (el, list, first, cur) => { el.replaceChildren(h('option', { value: '' }, first), ...list.map(d => h('option', { value: d.id }, d.name))); if (cur && !list.some(d => d.id === cur)) el.append(h('option', { value: cur }, 'Dispositivo scelto (non collegato)')); el.value = cur; };
    fill(inp, r.devices.filter(d => !d.output || d.id === rx.device), 'Ingresso predefinito di Windows', rx.device); fill(out, r.devices.filter(d => d.output), 'Scegli l\'uscita verso la radio…', S.tx.settings.device); chan.value = rx.channel;
  };
  const rxSet = a => call('rx.set', a).then(() => toast('Ingresso audio aggiornato', 'ok')).catch(e => toast(e.message, 'error', 7000));
  inp.addEventListener('change', () => rxSet({ device: inp.value })); out.addEventListener('change', () => setTx({ device: out.value }));
  const chan = select([['left', 'Mono / sinistro'], ['right', 'Destro'], ['both', 'Entrambi']], 'left', { onchange: () => rxSet({ channel: chan.value }) });
  load();
  return [
    section('Scheda audio', h('div', { class: 'form' },
      field('Ingresso (ricezione)', inp, 'c8'), field('Canale', chan, 'c4'), field('Uscita (trasmissione)', out, 'c8'), field('Canale', F.sel('tx.out', [['both', 'Mono / entrambi'], ['left', 'Sinistro'], ['right', 'Destro']]), 'c4'),
      h('div', { class: 'c12 row' }, h('button', { class: 'small', onclick: load }, 'Aggiorna i dispositivi'), h('span', { class: 'hint' }, 'La FT-710 compare come «USB Audio CODEC», sia in ingresso sia in uscita. Ingresso e uscita valgono subito.')))),
    section('Livello di trasmissione', h('div', { class: 'form' }, h('div', { class: 'c6' }, F.chk('tx.memTx', 'Ricorda il livello per ogni banda e modo')), h('div', { class: 'c6' }, F.chk('tx.memTune', 'Ricorda a parte il livello dell\'accordo')))),
  ];
}

export function reportingSections(F, section) {
  const psk = h('span', { class: 'hint' });
  const show = p => { psk.textContent = !p.on ? 'Invio spento' : p.error ? 'Errore: ' + p.error : `${p.sent} stazioni inviate${p.last ? ', ultimo invio alle ' + p.last + ' UTC' : ''} · ${p.queued} in attesa`; };
  call('psk.status').then(show).catch(() => {});
  return { onPsk: show,
    psk: section('PSK Reporter e spot', h('div', { class: 'form' },
      h('div', { class: 'c6' }, F.chk('psk.send', 'Invia a PSK Reporter le stazioni che ricevo')), h('div', { class: 'c6', style: 'align-self:center' }, psk),
      h('div', { class: 'c12 hint' }, 'Vengono pubblicati il tuo nominativo, il locatore, l\'antenna e le stazioni ricevute con frequenza, modo e segnale. Un invio ogni cinque minuti circa. Senza CAT controlla che la frequenza indicata in FT8-FT4-FT2 sia quella vera.'),
      field('Pulsante «Spot» nelle decodifiche', F.sel('spot.via', [['none', 'Non mostrarlo'], ['dxsummit', 'Invia a DXSummit'], ['cluster', 'Invia al DX cluster collegato']]), 'c6'),
      h('div', { class: 'c6', style: 'align-self:end' }, F.chk('spot.confirmed', 'Non segnalare i nominativi sentiti una sola volta')))),
    save: section('Registrazione dei QSO in FT8, FT4 e FT2', h('div', { class: 'form' },
      field('A fine QSO', F.sel('log.how', [['auto', 'Salva da solo nel log'], ['ask', 'Chiedi conferma prima di salvare']]), 'c6'), h('div', { class: 'c6', style: 'align-self:end' }, F.chk('log.clearDx', 'Dopo il QSO dimentica la stazione chiamata')),
      h('div', { class: 'c6' }, F.chk('log.reports', 'Rapporti in dB nel commento')), h('div', { class: 'c6' }, F.chk('log.distance', 'Distanza nel commento')),
      h('div', { class: 'c12' }, F.chk('log.rtty', 'Registra il modo come RTTY')),
      h('div', { class: 'c12 hint' }, 'Lascia spento RTTY se carichi i QSO su LoTW, QRZ o eQSL: il modo non coinciderebbe con quello del corrispondente.'))),
    out: section('Invio dei QSO ad altri programmi', h('div', { class: 'form' },
      h('div', { class: 'c6', style: 'align-self:end' }, F.chk('out.tcp', 'ADIF a un server TCP (es. DXKeeper)')), field('Indirizzo', F.txt('out.tcpHost', mono), 'c4'), field('Porta', F.numI('out.tcpPort'), 'c2'),
      h('div', { class: 'c6', style: 'align-self:end' }, F.chk('out.udp2', 'ADIF a un server UDP secondario')), field('Indirizzo', F.txt('out.udp2Host', mono), 'c4'), field('Porta', F.numI('out.udp2Port'), 'c2'),
      h('div', { class: 'c12 hint' }, 'Riguarda i QSO fatti in FT8, FT4 e FT2 dalla pagina FT8-FT4-FT2.'))),
    udp: section('Server UDP principale (GridTracker, JTAlert…)', h('div', { class: 'form' },
      h('div', { class: 'c6', style: 'align-self:end' }, F.chk('out.enabled', 'Invia decodifiche, stato e QSO')), field('Indirizzo', F.txt('out.host', mono), 'c4'), field('Porta', F.numI('out.port'), 'c2'),
      h('div', { class: 'c6' }, F.chk('out.adif', 'Invia anche l\'ADIF dei QSO registrati')), h('div', { class: 'c6' }, F.chk('out.accept', 'Accetta richieste (chiama una stazione, ferma TX)')),
      h('div', { class: 'c6' }, F.chk('out.notify', 'Avvisami quando una richiesta viene accettata')), h('div', { class: 'c6' }, F.chk('out.restore', 'Una richiesta accettata riporta la finestra in primo piano')),
      field('Messaggi da inviare', F.sel('out.filter', [['all', 'Tutti'], ['cq', 'Solo CQ'], ['new', 'Solo paesi, bande e locatori nuovi']]), 'c6'), field('Non inviare quelli che contengono', F.txt('out.hide', { ...mono, placeholder: 'es. POTA, TEST' }), 'c6'),
      h('div', { class: 'c12 hint' }, 'Nell\'altro programma imposta questa stessa porta. Accettando le richieste, un altro programma può mandarti in trasmissione.'))),
  };;
}

// ---------- QSO da confermare ----------
let open = false;
export function askPending(force = false) {
  const l = S.pending || [];
  if (open || !l.length || (!force && !document.getElementById('modal').classList.contains('hidden'))) return;
  const q = l[0], key = q.call + q.qso_date + q.time_on; open = true;
  const inp = (k, cls = 'mono') => { const el = h('input', { class: cls, value: q[k] || '' }); el.dataset.k = k; return el; };
  const els = { call: inp('call'), gridsquare: inp('gridsquare'), rst_sent: inp('rst_sent'), rst_rcvd: inp('rst_rcvd'), name: inp('name', ''), tx_pwr: inp('tx_pwr'), comment: inp('comment', '') };
  const done = async (cmd, args) => { try { S.pending = await call(cmd, args); open = false; closeModal(); document.dispatchEvent(new CustomEvent('pending-changed')); setTimeout(askPending, 300); } catch (e) { toast(e.message, 'error', 7000); } };
  const ok = () => { const n = { ...q }; for (const k in els) { const v = els[k].value.trim(); if (v) n[k] = v; else delete n[k]; } done('pending.ok', { key, qso: n }); };
  const tm = q.time_on, d = q.qso_date;
  openModal(h('div', { class: 'dialog narrow', 'data-locked': true }, h('header', null, 'Registra il QSO'),
    h('div', { class: 'body', onkeydown: e => { if (e.key === 'Enter') ok(); } }, h('div', { style: 'flex:1;min-width:0' },
      h('div', { class: 'hint', style: 'margin-bottom:10px' }, `${d.slice(6)}/${d.slice(4, 6)}/${d.slice(0, 4)} ${tm.slice(0, 2)}:${tm.slice(2, 4)} UTC · ${q.band} · ${q.submode || q.mode} · ${q.freq} MHz`),
      h('div', { class: 'form' }, field('Nominativo', els.call, 'c6'), field('Locatore', els.gridsquare, 'c6'), field('Rapporto dato', els.rst_sent, 'c4'), field('Rapporto ricevuto', els.rst_rcvd, 'c4'), field('Potenza (W)', els.tx_pwr, 'c4'), field('Nome', els.name, 'c12'), field('Commento', els.comment, 'c12')))),
    h('footer', null, h('button', { class: 'danger', onclick: () => done('pending.drop', { key }) }, 'Scarta'), h('button', { onclick: () => { open = false; closeModal(); } }, 'Più tardi'), h('button', { class: 'primary', onclick: ok }, 'Salva nel log'))));
}

/** Chiede conferma e invia uno spot. */
export function spotDialog(d) {
  const where = S.settings.spot.via === 'cluster' ? 'DX cluster' : 'DXSummit';
  const info = h('input', { value: `${d.mode} ${d.snr > 0 ? '+' : ''}${d.snr} dB`, maxlength: '30' }), khz = h('input', { class: 'mono', value: d.khz });
  const send = async () => { try { const r = await call('spot.send', { call: d.call, khz: khz.value, info: info.value }); closeModal(); toast(r.message, 'ok'); } catch (e) { toast(e.message, 'error', 7000); } };
  openModal(h('div', { class: 'dialog narrow' }, h('header', null, `Spot di ${d.call}`), h('div', { class: 'body' }, h('div', { style: 'flex:1;min-width:0' },
    h('div', { class: 'form' }, field('Frequenza (kHz)', khz, 'c4'), field('Commento', info, 'c8')), h('div', { class: 'hint', style: 'margin-top:10px' }, `Verrà pubblicato su ${where} con il tuo nominativo.`))),
  h('footer', null, h('button', { onclick: closeModal }, t('Annulla')), h('button', { class: 'primary', onclick: send }, 'Invia lo spot'))));
}
