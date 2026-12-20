import { S, call, h, nav } from './core.js';

const qrzLink = c => h('a', { href: 'https://www.qrz.com/db/' + encodeURIComponent(c), target: '_blank', rel: 'noopener' }, 'Apri la pagina su QRZ.com');

/** Scheda con i dati di QRZ.com (o HamQTH) di un nominativo. info: risultato di "lookup", null se non trovato, {error} se fallito. */
export function qrzCard(info, c) {
  const box = h('div', { class: 'qrzcard' });
  if (S.settings.lookup.provider === 'none') {
    box.append(h('h2', null, 'Dati da QRZ.com'),
      h('div', { class: 'hint' }, 'Per vedere qui nome, indirizzo, locatore e foto attiva la ricerca nominativi (QRZ.com o HamQTH) nelle Impostazioni.'),
      h('div', { class: 'row', style: 'margin-top:10px' }, h('button', { class: 'small', onclick: () => nav('settings', { tab: 'online' }) }, 'Apri le Impostazioni'), qrzLink(c)));
    return box;
  }
  if (!info || info.error) {
    box.append(h('h2', null, 'Dati online'),
      h('div', { class: 'muted' }, info && info.error ? info.error : `Nessuna scheda trovata per ${c}`),
      h('div', { style: 'margin-top:8px' }, qrzLink(c)));
    return box;
  }
  const yn = (v, label) => v === '1' ? h('span', { class: 'badge ok' }, label) : v === '0' ? h('span', { class: 'badge' }, 'no ' + label) : null;
  const row = (k, v) => v ? [h('dt', null, k), h('dd', null, v)] : null;
  const place = [info.zip, info.qth, info.state].filter(Boolean).join(' ');
  box.append(
    h('h2', null, 'Dati da ' + info.source),
    h('div', { class: 'qrzhead' },
      info.image ? h('img', { src: info.image, alt: 'Foto di ' + c, loading: 'lazy', referrerpolicy: 'no-referrer', onerror: e => e.target.remove() }) : null,
      h('div', null,
        h('div', { class: 'qrzname' }, info.name || c),
        info.nickname && info.nickname !== info.name ? h('div', { class: 'muted' }, `“${info.nickname}”`) : null,
        info.address ? h('div', null, info.address) : null,
        place ? h('div', null, place) : null,
        info.country ? h('div', null, info.country) : null)),
    h('dl', { class: 'kv', style: 'margin-top:10px' },
      row('Locatore', info.gridsquare), row('Zona CQ / ITU', info.cqz || info.ituz ? `${info.cqz || '—'} / ${info.ituz || '—'}` : ''),
      row('IOTA', info.iota), row('Email', info.email), row('Classe', info.class), row('Nato nel', info.born),
      row('Altri nominativi', info.aliases), row('QSL via', info.qslmgr)),
    h('div', { class: 'row', style: 'margin-top:10px' }, yn(info.lotw, 'LoTW'), yn(info.eqsl, 'eQSL'), yn(info.mqsl, 'QSL cartacea')),
    h('div', { style: 'margin-top:10px' }, qrzLink(c)));
  return box;
}

/** Carica la scheda dentro un contenitore; restituisce i dati (o null). seqOk() dice se la richiesta è ancora attuale. */
export async function loadQrzCard(container, c, seqOk = () => true) {
  if (S.settings.lookup.provider === 'none') { container.replaceChildren(qrzCard(null, c)); return null; }
  container.replaceChildren(h('div', { class: 'qrzcard muted' }, 'Ricerca dei dati online…'));
  let info;
  try { info = await call('lookup', { call: c }); } catch (e) { info = { error: e.message }; }
  if (!seqOk()) return null;
  container.replaceChildren(qrzCard(info, c));
  return info && !info.error ? info : null;
}
