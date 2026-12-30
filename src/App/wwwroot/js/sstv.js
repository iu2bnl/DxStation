import { S, call, on, h, t, toast, openModal, closeModal, select } from './core.js';
import radio from './radio.js';

/** Scheda SSTV: i comandi della radio, le immagini ricevute e, al posto del nuovo QSO, la trasmissione di un'immagine. */
export default (view, params) => radio(view, params, sstvPanel, { mode: 'SSTV', spots: ['SSTV'] });

const b64 = u8 => { let s = ''; for (let i = 0; i < u8.length; i += 0x8000) s += String.fromCharCode.apply(null, u8.subarray(i, i + 0x8000)); return btoa(s); };
const unb64 = s => { const b = atob(s), o = new Uint8Array(b.length); for (let i = 0; i < b.length; i++) o[i] = b.charCodeAt(i); return o; };
const saveUrl = (url, name) => { const a = h('a', { href: url, download: name }); document.body.append(a); a.click(); a.remove(); };

function sstvPanel({ scope, qso, mode }) {
  let light = { on: false, tx: false }, set = S.settings.sstv || {}, modes = [], images = [];
  const own = () => (S.settings.callsign || '').toUpperCase();

  // ---------- ricezione ----------
  const rx = h('canvas', { class: 'sstvc', width: 320, height: 256 }), rxCtx = rx.getContext('2d');
  rxCtx.fillStyle = '#05080f'; rxCtx.fillRect(0, 0, 320, 256);
  const rxCap = h('div', { class: 'sstvcap muted' }, 'In attesa di un\'immagine');
  const info = h('span', { class: 'cwinfo mono' });
  const abort = h('button', { class: 'small hidden', title: 'Ferma la ricezione e tieni la parte arrivata', onclick: () => call('sstv.abort').then(update).catch(e => toast(e.message, 'error')) }, 'Ferma');
  const gallery = h('div', { class: 'sstvgal' });
  function start(s) { rx.width = s.w; rx.height = s.h; rxCtx.fillStyle = '#05080f'; rxCtx.fillRect(0, 0, s.w, s.h); rxCap.textContent = `Ricevo ${s.mode}…`; }
  function rows(r) {
    const px = unb64(r.data), w = rx.width, img = rxCtx.createImageData(w, r.n);
    for (let i = 0, j = 0; i < px.length; i += 3, j += 4) { img.data[j] = px[i]; img.data[j + 1] = px[i + 1]; img.data[j + 2] = px[i + 2]; img.data[j + 3] = 255; }
    rxCtx.putImageData(img, 0, r.y);
  }
  function done(it) {
    if (!it) return; images = [it, ...images.filter(x => x.id !== it.id)].slice(0, 12); drawGallery();
    const im = new Image(); im.onload = () => { rx.width = im.width; rx.height = im.height; rxCtx.drawImage(im, 0, 0); }; im.src = it.url;
    rxCap.textContent = `${it.mode} · ${it.time} UTC` + (it.mhz ? ` · ${it.mhz.toFixed(3)} MHz` : '') + (it.partial ? ' · incompleta' : '');
  }
  function drawGallery() {
    gallery.replaceChildren(...images.map(it => h('button', { class: 'sstvth', title: `${it.mode} · ${it.time} UTC`, onclick: () => view1(it) }, h('img', { src: it.url, alt: it.mode }), h('small', null, it.time.slice(11)))));
    if (!images.length) gallery.append(h('span', { class: 'muted' }, 'Le immagini ricevute compaiono qui e restano nella cartella «sstv» dei dati.'));
  }
  function view1(it) {
    const del = async () => { try { const r = await call('sstv.delete', { id: it.id }); images = r.images; drawGallery(); closeModal(); } catch (e) { toast(e.message, 'error'); } };
    openModal(h('div', { class: 'dialog' }, h('header', null, `${it.mode} · ${it.time} UTC` + (it.mhz ? ` · ${it.mhz.toFixed(3)} MHz` : '')),
      h('div', { class: 'body' }, h('img', { src: it.url, class: 'sstvbig' })),
      h('footer', null, h('button', { onclick: del }, 'Elimina'), h('button', { onclick: () => saveUrl(it.url, it.id) }, 'Salva…'),
        h('button', { title: 'Usala come sfondo dell\'immagine da trasmettere', onclick: () => { useImage(it.url); closeModal(); } }, 'Rispondi con questa'), h('button', { class: 'primary', onclick: closeModal }, t('Chiudi')))));
  }

  // ---------- trasmissione ----------
  const tx = h('canvas', { class: 'sstvc', width: 320, height: 256 }), txCtx = tx.getContext('2d');
  let src = null;
  const modeSel = h('select', { title: 'Modo SSTV da trasmettere', onchange: () => { change({ txMode: modeSel.value }); drawTx(); } });
  const file = h('input', { type: 'file', accept: 'image/*', class: 'hidden', onchange: () => { const f = file.files[0]; if (f) { const r = new FileReader(); r.onload = () => useImage(r.result); r.readAsDataURL(f); } file.value = ''; } });
  const pick = h('button', { class: 'small', onclick: () => file.click() }, 'Immagine…');
  const bars = h('button', { class: 'small', title: 'Barre di colore al posto della foto', onclick: () => { src = null; drawTx(); } }, 'Barre');
  const text1 = h('input', { class: 'mono', maxlength: '40', placeholder: 'Testo in alto', oninput: () => drawTx(), onchange: () => change({ text1: text1.value }) });
  const text2 = h('input', { class: 'mono', maxlength: '40', placeholder: 'Testo in basso', oninput: () => drawTx(), onchange: () => change({ text2: text2.value }) });
  const go = h('button', { class: 'cwgo', onclick: () => light.tx ? halt() : send() });
  const bar = h('div', { class: 'sstvbar' }, h('i'));
  const foot = h('span', { class: 'muted' });
  function useImage(url) { const im = new Image(); im.onload = () => { src = im; drawTx(); }; im.onerror = () => toast('Immagine non leggibile', 'error'); im.src = url; }
  const fill = s => { const q = qso.get() || {}, v = { MYCALL: own(), CALL: (q.call || '').toUpperCase(), RST: q.rst || set.rst || '595', NAME: q.name || '', MYNAME: S.settings.myName || '', MYQTH: S.settings.myCity || '', MYGRID: (S.settings.grid || '').slice(0, 6) }; return (s || '').replace(/\{(\w+)\}/g, (m, k) => v[k.toUpperCase()] ?? m); };
  const cur = () => modes.find(m => m.name === modeSel.value) || { name: 'Scottie 1', w: 320, h: 256, s: 110 };
  function drawTx() {
    const m = cur(); if (tx.width !== m.w || tx.height !== m.h) { tx.width = m.w; tx.height = m.h; }
    const W = m.w, H = m.h, c = txCtx;
    if (src) { const k = Math.max(W / src.width, H / src.height), w = src.width * k, hh = src.height * k; c.drawImage(src, (W - w) / 2, (H - hh) / 2, w, hh); }
    else { const col = ['#fff', '#ff0', '#0ff', '#0f0', '#f0f', '#f00', '#00f', '#000']; col.forEach((x, i) => { c.fillStyle = x; c.fillRect(i * W / 8, 0, W / 8 + 1, H); }); }
    const big = Math.round(H / 7), small = Math.round(H / 11);
    const write = (s, y, size) => { s = fill(s).trim(); if (!s) return; c.font = `bold ${size}px "Segoe UI", Arial, sans-serif`; c.textAlign = 'center'; c.lineJoin = 'round'; c.lineWidth = Math.max(3, size / 7); c.strokeStyle = '#000'; c.fillStyle = '#fff'; let f = size; while (c.measureText(s).width > W - 12 && f > 8) { f--; c.font = `bold ${f}px "Segoe UI", Arial, sans-serif`; } c.strokeText(s, W / 2, y); c.fillText(s, W / 2, y); };
    write(text1.value, big + 4, big); write(text2.value, H - small / 2 - 6, small);
    draw();
  }
  async function send() {
    if (!light.ready) { toast('Configura prima la trasmissione nella scheda FT8-FT4-FT2: uscita audio e PTT', 'warn', 6000); return; }
    drawTx(); const m = cur(), d = txCtx.getImageData(0, 0, m.w, m.h).data, rgb = new Uint8Array(m.w * m.h * 3);
    for (let i = 0, j = 0; i < d.length; i += 4, j += 3) { rgb[j] = d[i]; rgb[j + 1] = d[i + 1]; rgb[j + 2] = d[i + 2]; }
    try { update(await call('sstv.send', { mode: m.name, rgb: b64(rgb) })); } catch (e) { toast(e.message, 'error', 6000); }
  }
  const halt = () => call('sstv.stop').then(update).catch(e => toast(e.message, 'error', 8000));
  const change = async a => { try { const r = await call('sstv.set', a); set = S.settings.sstv = r.settings; } catch (e) { toast(e.message, 'error'); } };
  const keys = e => { if (e.key === 'Escape' && light.tx) { e.preventDefault(); e.stopPropagation(); halt(); } };
  document.addEventListener('keydown', keys, true);

  // ---------- stato ----------
  function update(l) { light = l; draw(); }
  function draw() {
    const l = light, m = cur();
    info.textContent = l.tx ? `TX ${l.txMode} · ${l.txPct}%` : l.rx ? `${l.rx} · riga ${l.row}/${l.rows}` : l.on ? 'In ascolto' : '';
    abort.classList.toggle('hidden', !l.rx);
    go.textContent = l.tx ? 'Ferma' : 'Trasmetti'; go.classList.toggle('on', !!l.tx); txp.classList.toggle('air', !!l.tx);
    bar.firstChild.style.width = (l.tx ? l.txPct : 0) + '%'; bar.classList.toggle('hidden', !l.tx);
    const rm = mode(); const bad = rm && !['USB', 'LSB', 'PKTUSB', 'PKTLSB'].includes(rm);
    foot.textContent = bad ? `La radio è in ${rm}: per l'SSTV usa USB o LSB` : !l.on ? 'Avvia la ricezione per ricevere le immagini' : l.ready ? `${m.name}: ${m.w}×${m.h}, ${Math.round(m.s / 6) / 10} minuti · Esc ferma la trasmissione` : 'Trasmissione da configurare nella scheda FT8-FT4-FT2 (uscita audio e PTT)';
  }
  // due riquadri: la ricezione con le ultime immagini, e la trasmissione al posto del nuovo QSO (per l'SSTV non serve)
  const panel = h('section', { class: 'rpanel cwp sstvp' }, h('header', null, h('b', null, 'SSTV ricevute'), info, abort),
    h('div', { class: 'sstvone' }, rx, rxCap),
    h('div', { class: 'lab', style: 'margin-top:8px' }, 'Ultime ricevute'), gallery,
    h('div', { class: 'cwfoot' }, foot));
  const txp = h('section', { class: 'rpanel cwp sstvp' }, h('header', null, h('b', null, 'SSTV da trasmettere')),
    h('div', { class: 'sstvone' }, tx, bar),
    h('div', { class: 'sstvctl' }, h('label', { class: 'lab' }, 'Modo', modeSel), pick, bars, file, text1, text2, go));
  const off = on('sstv', e => { const x = e.extra; if (x?.start) start(x.start); if (x?.rows) rows(x.rows); if (x?.done) done(x.done); update(e.light); });
  scope.set({ pair: null, tone: 0 });
  call('sstv.on').then(update).catch(() => {});
  call('sstv.status').then(r => {
    modes = r.modes; set = S.settings.sstv = r.settings || set; images = r.images || [];
    modeSel.replaceChildren(...modes.map(m => h('option', { value: m.name }, `${m.name} · ${m.w}×${m.h} · ${m.s < 90 ? m.s + ' s' : Math.round(m.s / 6) / 10 + ' min'}`)));
    modeSel.value = set.txMode || 'Scottie 1'; text1.value = set.text1 ?? '{MYCALL}'; text2.value = set.text2 ?? '';
    drawGallery(); update(r.light); drawTx();
  }).catch(e => toast(e.message, 'error'));
  return { el: panel, side: txp, draw, close() { off(); document.removeEventListener('keydown', keys, true); call('sstv.off').catch(() => {}); if (light.tx) halt(); } };
}
