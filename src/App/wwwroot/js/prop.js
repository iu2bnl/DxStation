// Propagazione: per ogni banda, le ore migliori verso un paese, dalle stazioni ricevute, da PSK Reporter e dagli spot del cluster.
import { call, h, toast, select, num } from './core.js';

const p2 = n => String(n).padStart(2, '0');
let last = { target: '', days: '30' };

// dati solari di N0NBH (hamqsl.com): valori, condizioni HF di giorno e di notte, VHF
const COND = { Good: ['Buona', 'ok'], Fair: ['Discreta', 'warn'], Poor: ['Scarsa', 'err'], 'Band Closed': ['Chiusa', 'err'], 'Band Open': ['Aperta', 'ok'] };
const VHF = { 'vhf-aurora|northern_hemi': 'Aurora VHF (emisfero nord)', 'E-Skip|europe': 'E sporadico Europa 2 m', 'E-Skip|north_america': 'E sporadico Nord America 2 m', 'E-Skip|europe_6m': 'E sporadico Europa 6 m', 'E-Skip|europe_4m': 'E sporadico Europa 4 m' };
const VALS = [
  ['solarflux', 'Flusso solare (SFI)', ''], ['sunspots', 'Macchie solari', ''], ['aindex', 'Indice A', ''], ['kindex', 'Indice K', ''],
  ['xray', 'Raggi X', ''], ['solarwind', 'Vento solare', ' km/s'], ['magneticfield', 'Campo magnetico Bz', ' nT'], ['protonflux', 'Flusso di protoni', ''],
  ['electonflux', 'Flusso di elettroni', ''], ['heliumline', 'Riga dell\'elio (304 Å)', ''], ['aurora', 'Aurora', ''], ['latdegree', 'Latitudine aurora', '°'],
  ['geomagfield', 'Campo geomagnetico', ''], ['signalnoise', 'Rumore', ''], ['muf', 'MUF', ''], ['fof2', 'foF2', ' MHz'],
];
const GEO = { 'VR QUIET': 'molto calmo', QUIET: 'calmo', INACTIVE: 'tranquillo', UNSETTLD: 'instabile', ACTIVE: 'attivo', 'MIN STORM': 'tempesta minore', 'MAJ STORM': 'tempesta forte', 'SEV STORM': 'tempesta grave' };
const cond = c => { const [t, k] = COND[c] || [c || '—', '']; return h('span', { class: 'badge ' + k }, t); };

function solarCard(s) {
  if (!s) return h('div', { class: 'card hint' }, 'Dati solari di hamqsl.com non disponibili: serve la connessione a Internet.');
  const v = s.values || {}, shown = VALS.filter(([k]) => v[k] && !/^(NoRpt|No Report)$/i.test(v[k]));
  const val = (k, x) => k === 'geomagfield' ? (GEO[x.toUpperCase()] || x.toLowerCase()) : x;
  return h('div', { class: 'card' },
    h('div', { class: 'row', style: 'margin-bottom:10px' }, h('b', { style: 'font-size:16px' }, 'Sole e propagazione'),
      h('span', { class: 'muted' }, s.updated ? 'aggiornati ' + new Date(s.updated).toLocaleString('it-IT', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }) : ''),
      h('a', { class: 'right muted', href: 'https://www.hamqsl.com/solar.html', target: '_blank', title: 'Dati solari di Paul Herrman, N0NBH' }, 'Dati: hamqsl.com (N0NBH)')),
    h('div', { style: 'display:flex;gap:28px;flex-wrap:wrap;align-items:flex-start' },
      h('dl', { class: 'kv', style: 'min-width:260px' }, shown.map(([k, label, unit]) => [h('dt', null, label), h('dd', null, val(k, v[k]) + unit)])),
      h('div', null,
        h('table', { class: 'simple' }, h('thead', null, h('tr', null, h('th', null, 'Bande HF'), h('th', null, 'Giorno'), h('th', null, 'Notte'))),
          h('tbody', null, (s.bands || []).map(b => h('tr', null, h('td', { class: 'mono' }, b.band), h('td', null, cond(b.day)), h('td', null, cond(b.night)))))),
        (s.vhf || []).length ? h('table', { class: 'simple', style: 'margin-top:12px' }, h('thead', null, h('tr', null, h('th', null, 'VHF'), h('th', null, ''))),
          h('tbody', null, s.vhf.map(x => h('tr', null, h('td', null, VHF[x.name + '|' + x.where] || `${x.name} ${x.where}`), h('td', null, cond(x.cond)))))) : null)));
}

export default function (view, params) {
  if (params && params.target) last.target = params.target;
  let dead = false, seq = 0;
  const q = h('input', { type: 'search', class: 'mono', style: 'width:320px', placeholder: 'Nominativo o prefisso, es. VK9 o JA1ABC', value: last.target, onkeydown: e => { if (e.key === 'Enter') load(); } });
  const days = select([['7', 'Ultimi 7 giorni'], ['30', 'Ultimi 30 giorni'], ['90', 'Ultimi 90 giorni']], last.days, { onchange: load });
  const out = h('div'), head = h('div', { class: 'muted' });
  const go = h('button', { class: 'primary', onclick: load }, 'Mostra');
  const all = h('button', { onclick: () => { q.value = ''; load(); } }, 'Tutti i paesi');

  function draw(r) {
    const name = r.entity ? `${r.entity.name} (DXCC ${r.entity.dxcc}, ${r.entity.cont})` : 'tutti i paesi';
    const src = r.sources || {}, tot = (src.rx || 0) + (src.psk || 0) + (src.spot || 0);
    head.textContent = tot ? `Verso ${name}: ${num(src.rx || 0)} stazioni ricevute qui, ${num(src.psk || 0)} che hanno ricevuto te (PSK Reporter), ${num(src.spot || 0)} spot di chi ascolta nel tuo continente. Dati raccolti dal ${r.since.slice(6)}/${r.since.slice(4, 6)}/${r.since.slice(0, 4)}.` : '';
    if (!tot) {
      out.replaceChildren(h('div', { class: 'empty' }, h('b', null, `Ancora nessun dato verso ${name}`), 'DxStation raccoglie i dati mentre è aperto: le stazioni FT8-FT4-FT2 che ricevi, chi ti riceve (mappa «Dove mi sentono») e gli spot del cluster di chi ascolta nel tuo continente. Dopo qualche giorno il grafico diventa affidabile.'));
      return;
    }
    const bands = r.bands.filter(b => b.total > 0);
    const cell = (b, i) => { const v = b.cells[i], best = b.best.includes(i); return h('td', { class: 'pcell' + (best ? ' best' : '') + (i === r.hour ? ' now' : ''), style: `--a:${v ? (0.15 + 0.85 * Math.sqrt(v)).toFixed(3) : 0}`, title: `${b.band} · ${p2(i)}:00-${p2(i)}:59 UTC · punteggio ${b.raw[i]}` }); };
    out.replaceChildren(
      h('div', { class: 'card', style: 'overflow:auto' }, h('table', { class: 'prop' },
        h('thead', null, h('tr', null, h('th', null, 'Banda'), Array.from({ length: 24 }, (_, i) => h('th', { class: i === r.hour ? 'now' : '' }, p2(i))), h('th', null, 'Ore migliori (UTC)'))),
        h('tbody', null, bands.map(b => h('tr', null, h('th', null, b.band), Array.from({ length: 24 }, (_, i) => cell(b, i)), h('td', { class: 'mono pbest' }, b.best.map(x => p2(x)).join(' · ') || '—'))))),
        h('div', { class: 'legend', style: 'margin-top:10px' }, h('span', null, h('i', { class: 'pkey' }), 'più è scuro, più stazioni sentite in quell\'ora'), h('span', null, h('i', { class: 'pkey best' }), 'ore migliori della banda'), h('span', null, h('i', { class: 'pkey now' }), 'ora attuale'))),
      h('div', { class: 'hint', style: 'margin-top:10px' }, 'Le stazioni ricevute qui e quelle che ti hanno ricevuto valgono tre volte uno spot del cluster. Il grafico dice dove si è sentito qualcosa, non garantisce il collegamento: conta anche chi era in aria a quell\'ora.'));
  }
  async function load() {
    const my = ++seq; last = { target: q.value.trim().toUpperCase(), days: days.value };
    try { const r = await call('prop.query', { target: last.target, days: +days.value }); if (!dead && my === seq) draw(r); } catch (e) { toast(e.message, 'warn', 6000); }
  }
  const solar = h('div');
  const sun = async () => { const s = await call('rig.solar').catch(() => null); if (!dead) solar.replaceChildren(solarCard(s)); };
  view.append(h('div', { class: 'grid' }, solar, h('div', { class: 'card' }, h('div', { class: 'row' }, q, days, go, all), h('div', { style: 'margin-top:8px' }, head)), out));
  load(); sun(); const tick = setInterval(sun, 15 * 60000); setTimeout(() => q.focus(), 30);
  return () => { dead = true; clearInterval(tick); };
}
