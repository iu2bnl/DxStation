import { call, on, h, t, toast, download, num } from './core.js';

const LEVELS = [['error', 'Solo errori'], ['warn', 'Errori e avvisi'], ['all', 'Tutto']];
const RANK = { error: 0, warn: 1, info: 2 };

/** Registro del programma: errori, avvisi e messaggi, dal più recente. */
export default function (view) {
  let items = [], file = '', level = 'error', text = '', live = true, pending = 0;
  const list = h('div', { class: 'alog mono' }), count = h('span', { class: 'hint' });
  const search = h('input', { type: 'search', placeholder: t('Cerca nel registro, es. Club Log o eQSL'), style: 'width:300px', oninput: () => { text = search.value.trim().toLowerCase(); draw(); } });
  const lv = h('select', { onchange: () => { level = lv.value; draw(); } }, ...LEVELS.map(([v, n]) => h('option', { value: v }, t(n))));
  const shown = () => items.filter(x => (level === 'all' || RANK[x.level] <= RANK[level]) && (!text || x.text.toLowerCase().includes(text)));
  const line = x => h('div', { class: 'aline ' + x.level }, h('span', { class: 'at' }, x.t + 'Z'), h('span', { class: 'al' }, { error: t('ERRORE'), warn: t('AVVISO'), info: 'info' }[x.level]), h('span', { class: 'ax' }, x.text));
  function draw() {
    const l = shown(), e = items.filter(x => x.level === 'error').length;
    count.textContent = `${num(l.length)} righe mostrate · ${num(e)} errori in tutto il registro`;
    list.replaceChildren(...(l.length ? l.slice(0, 1500).map(line) : [h('div', { class: 'empty' }, level === 'error' && !text ? 'Nessun errore registrato.' : 'Nessuna riga corrisponde alla ricerca.')]));
  }
  async function load() {
    try { const r = await call('applog.list', { limit: 5000 }); items = r.items; file = r.file; draw(); } catch (e) { toast(e.message, 'error'); }
  }
  const asText = () => shown().map(x => `${x.t}Z ${x.level.toUpperCase()} ${x.text}`).join('\r\n');
  view.replaceChildren(
    h('div', { class: 'row', style: 'margin-bottom:12px;flex-wrap:wrap;gap:8px' }, lv, search,
      h('button', { onclick: load }, 'Aggiorna'),
      h('button', { onclick: async () => { try { await navigator.clipboard.writeText(asText()); toast('Righe copiate: puoi incollarle in un messaggio', 'ok'); } catch { toast('Copia non riuscita', 'error'); } } }, 'Copia'),
      h('button', { onclick: () => download(`dxstation_registro_${new Date().toISOString().slice(0, 10)}.txt`, asText()) }, 'Salva…'),
      h('button', { class: 'ghost', title: 'Apre la cartella con il file dxstation.log', onclick: () => call('applog.folder').catch(e => toast(e.message, 'error')) }, 'Apri la cartella')),
    h('div', { class: 'row', style: 'margin-bottom:8px' }, count),
    list,
    h('div', { class: 'note', style: 'margin-top:12px' }, 'Qui compaiono gli errori del programma: caricamenti sui servizi online, radio, audio, ricevitore, comandi non riusciti e problemi dell\'interfaccia. Le righe nuove arrivano da sole. Se qualcosa non va, premi «Copia» e incolla le righe nel messaggio con cui chiedi aiuto.'));
  const off = on('applog', x => { if (!live) return; items.unshift(x); if (items.length > 6000) items.length = 5000; pending++; if (pending === 1) setTimeout(() => { pending = 0; draw(); }, 300); });
  load();
  return () => { live = false; off(); };
}
