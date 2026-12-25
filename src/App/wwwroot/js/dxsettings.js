// Impostazioni: scheda "DX e avvisi" e avvio del programma.
import { S, call, h, t, toast, field, refreshInit, BANDS } from './core.js';

/** Scelte multiple salvate in un testo separato da virgole. */
function chips(input, options) {
  const set = () => new Set(input.value.split(',').filter(Boolean)); input.type = 'hidden';
  return h('div', { class: 'row' }, input, options.map(o => { const b = h('button', { class: 'small chip' + (set().has(o) ? ' active' : ''), onclick: () => { const s = set(); s.has(o) ? s.delete(o) : s.add(o); input.value = options.filter(x => s.has(x)).join(','); b.classList.toggle('active', s.has(o)); } }, o); return b; }));
}

export function dxTab(F, section, save) {
  const file = F.txt('alert.file', { class: 'mono', placeholder: 'nessun file' }), kind = F.sel('alert.kind', [['0', 'DX in telegrafia'], ['1', 'Tre note'], ['2', 'Suono di Windows'], ['3', 'Un mio file WAV']]);
  const pick = h('button', { onclick: async () => { const r = await call('alert.pickWav'); if (r.file) { file.value = r.file; kind.value = '3'; } } }, 'Scegli…');
  const win = h('div', { class: 'row' }), imp = h('div'), upd = h('span', { class: 'hint' });
  call('update.status').then(u => { upd.textContent = u.text; }).catch(() => { });
  call('win.get').then(w => {
    if (w.shell) { const c = h('input', { type: 'checkbox', onchange: async () => { try { const r = await call('win.autostart', { on: c.checked }); c.checked = r.autostart; } catch (e) { toast(e.message, 'error'); c.checked = !c.checked; } } }); c.checked = w.autostart; win.append(h('label', { class: 'chk' }, c, 'Avvia DxStation con Windows, ridotto vicino all\'orologio')); }
    if (w.dxallert) imp.append(h('div', { class: 'card settings-section' }, h('h2', null, 'Impostazioni di DXAllert'), h('div', { class: 'row' }, h('button', { onclick: async e => {
      e.target.disabled = true; try { await save(); const r = await call('dx.importDxAllert'); toast(r.got.length ? 'Ripresi da DXAllert: ' + r.got.join(', ') : 'Niente di nuovo da riprendere', 'ok', 7000); await refreshInit(); document.dispatchEvent(new CustomEvent('settings-changed')); } catch (x) { toast(x.message, 'error'); e.target.disabled = false; }
    } }, 'Riprendi da DXAllert'), h('span', { class: 'hint' }, 'Nodi del cluster, preferiti, avvisi e accesso a QRZ.com, se qui mancano. DXAllert non viene modificato.'))));
  }).catch(() => { });
  return { dx: [
    section('DX Cluster', h('div', { class: 'form' }, field('Nodo (host)', F.txt('cluster.host', { class: 'mono' }), 'c6'), field('Porta', F.numI('cluster.port'), 'c3'),
      field('Altri nodi, uno per riga (host:porta)', F.area('cluster.extra', { placeholder: 'cluster.esempio.org:7300' }), 'c6'),
      h('div', { class: 'c12 row' }, F.chk('cluster.autoConnect', 'Collegati all\'avvio e ricollegati da solo'), F.chk('cluster.web', 'Se nessun nodo risponde usa gli spot di DXSummit')),
      h('div', { class: 'c12 hint' }, 'Al nodo viene inviato solo il tuo nominativo, per l\'accesso.'))),
    section('DXpedition', h('div', { class: 'row', style: 'margin-bottom:12px' }, F.chk('dx.enabled', 'Scarica gli elenchi delle DXpedition e dei contest'), F.chk('dx.special', 'Mostra anche i nominativi speciali')),
      h('div', { class: 'form' }, field('Preferite: nominativi, paesi o prefissi, uno per riga', F.area('dx.favorites', { placeholder: '3Y0K' }), 'c6'), h('div', { class: 'c6 hint', style: 'align-self:end' }, 'Fonti: DXZone, 425 DX News, NG3K, DX-World e WA7BNM Contest Calendar. Gli elenchi si rileggono ogni 30 minuti.'))),
    section('Avvisi', h('div', { class: 'row', style: 'margin-bottom:12px' }, F.chk('alert.on', 'Avvisami quando una DXpedition va in aria'), F.chk('alert.favOnly', 'Solo per le preferite'), F.chk('alert.sound', 'Con un suono')),
      h('div', { class: 'form' }, field('Suono', kind, 'c3'), field('File WAV', file, 'c6'), h('div', { class: 'c3 row', style: 'align-self:end' }, pick, h('button', { onclick: () => call('alert.test', { kind: kind.value, file: file.value }).catch(e => toast(e.message, 'error')) }, 'Prova')),
        h('div', { class: 'c12' }, h('div', { class: 'hint', style: 'margin-bottom:5px' }, 'Bande'), chips(F.txt('alert.bands'), BANDS.map(b => b[0]).slice(0, 11))), h('div', { class: 'c12' }, h('div', { class: 'hint', style: 'margin-bottom:5px' }, 'Modi'), chips(F.txt('alert.modes'), ['CW', 'SSB', 'FT8', 'FT4', 'RTTY'])))),
    imp],
  app: section('Avvio e aggiornamenti', h('div', { class: 'grid' }, win, h('div', { class: 'row' }, F.chk('win.tray', 'Chiudendo la finestra resta attivo vicino all\'orologio (per continuare a ricevere gli avvisi)')),
      h('div', { class: 'row' }, F.chk('upd.check', 'Controlla ogni giorno se c\'è una versione nuova'), h('button', { class: 'small', onclick: async e => { e.target.disabled = true; try { upd.textContent = (await call('update.check')).text; } catch (x) { upd.textContent = x.message; } e.target.disabled = false; } }, 'Controlla ora'), upd))) };
}
