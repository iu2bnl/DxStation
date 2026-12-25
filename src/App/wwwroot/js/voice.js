// Messaggi vocali per la fonia: si registrano dal microfono del PC o si importano da un file WAV, e partono con i tasti F.
import { call, h, toast, select, openModal, closeModal, t } from './core.js';

export const VNAMES = ['CQ', 'CQ CONTEST', 'NOMINATIVO', 'RAPPORTO', 'GRAZIE 73', 'RIPETI', 'QRZ?', 'SCAMBIO', 'MSG 9', 'MSG 10', 'MSG 11', 'MSG 12'];

/** WAV PCM 16 bit mono da campioni float. */
function wav(x, rate) {
  const b = new DataView(new ArrayBuffer(44 + x.length * 2)), w = (o, s) => [...s].forEach((c, i) => b.setUint8(o + i, c.charCodeAt(0)));
  w(0, 'RIFF'); b.setUint32(4, 36 + x.length * 2, true); w(8, 'WAVEfmt '); b.setUint32(16, 16, true); b.setUint16(20, 1, true); b.setUint16(22, 1, true);
  b.setUint32(24, rate, true); b.setUint32(28, rate * 2, true); b.setUint16(32, 2, true); b.setUint16(34, 16, true); w(36, 'data'); b.setUint32(40, x.length * 2, true);
  for (let i = 0; i < x.length; i++) b.setInt16(44 + i * 2, Math.max(-32768, Math.min(32767, Math.round(x[i] * 32767))), true);
  return new Uint8Array(b.buffer);
}
const b64 = u => { let s = ''; for (let i = 0; i < u.length; i += 0x8000) s += String.fromCharCode(...u.subarray(i, i + 0x8000)); return btoa(s); };

export async function voiceSetup(changed) {
  let st; try { st = await call('voice.status'); } catch (e) { toast(e.message, 'error'); return; }
  let rec = null, player = null;
  const names = VNAMES.map((n, i) => h('input', { value: (st.settings.names || [])[i] || n, maxlength: '14' }));
  const level = h('input', { type: 'range', min: '0', max: '100', value: st.settings.level ?? 50 }), levelOut = h('b');
  const mic = h('select', { title: 'Microfono del PC per registrare' }, h('option', { value: '' }, 'Microfono predefinito di Windows'));
  try { for (const d of (await navigator.mediaDevices.enumerateDevices()).filter(d => d.kind === 'audioinput' && d.deviceId !== 'default')) mic.append(h('option', { value: d.deviceId }, d.label || 'Microfono')); } catch { }
  const rows = h('div', { class: 'vrows' });
  const status = sl => sl.has ? `${sl.seconds} s` : 'vuoto';
  const update = v => { st = v; changed(v); draw(); };

  async function startRec(i, btn) {
    if (rec) { stopRec(); return; }
    try {
      const stream = await navigator.mediaDevices.getUserMedia({ audio: { deviceId: mic.value ? { exact: mic.value } : undefined, echoCancellation: false, noiseSuppression: false, autoGainControl: false } });
      const ctx = new AudioContext(), src = ctx.createMediaStreamSource(stream), node = ctx.createScriptProcessor(4096, 1, 1), parts = [];
      node.onaudioprocess = e => parts.push(new Float32Array(e.inputBuffer.getChannelData(0)));
      src.connect(node); node.connect(ctx.destination);
      rec = { i, ctx, stream, parts, btn, timer: setTimeout(stopRec, 90000) }; btn.textContent = '■ Ferma'; btn.classList.add('on');
    } catch (e) { toast(e.name === 'NotFoundError' ? 'Nessun microfono collegato al PC: puoi importare un file WAV' : e.name === 'NotAllowedError' ? 'Windows non permette l\'accesso al microfono: controlla Privacy e sicurezza → Microfono' : e.message, 'error', 7000); }
  }
  async function stopRec() {
    const r = rec; if (!r) return; rec = null; clearTimeout(r.timer); r.stream.getTracks().forEach(x => x.stop()); const rate = r.ctx.sampleRate; await r.ctx.close();
    const n = r.parts.reduce((a, p) => a + p.length, 0), x = new Float32Array(n); let o = 0; for (const p of r.parts) { x.set(p, o); o += p.length; }
    try { update(await call('voice.upload', { slot: r.i + 1, data: b64(wav(x, rate)) })); toast(`Messaggio F${r.i + 1} registrato`, 'ok'); } catch (e) { toast(e.message, 'error', 6000); draw(); }
  }
  async function listen(i) {
    try { if (player) player.pause(); const r = await call('voice.get', { slot: i + 1 }); player = new Audio('data:audio/wav;base64,' + r.data); player.play(); } catch (e) { toast(e.message, 'error'); }
  }
  function draw() {
    rows.replaceChildren(...VNAMES.map((_, i) => {
      const sl = st.slots[i], recBtn = h('button', { class: 'small', title: 'Registra dal microfono del PC (al massimo 90 secondi)', onclick: () => startRec(i, recBtn) }, '● Registra');
      return h('div', { class: 'vrow' }, h('b', { class: 'mono' }, 'F' + (i + 1)), names[i], h('span', { class: 'muted vlen' }, status(sl)), recBtn,
        h('button', { class: 'small', disabled: !sl.has, onclick: () => listen(i) }, '▶ Ascolta'),
        h('button', { class: 'small', title: 'Usa un file WAV già registrato', onclick: async () => { try { update(await call('voice.import', { slot: i + 1 })); } catch (e) { toast(e.message, 'error', 6000); } } }, 'Importa WAV…'),
        h('button', { class: 'small ghost', disabled: !sl.has, title: 'Cancella il messaggio', onclick: async () => update(await call('voice.delete', { slot: i + 1 })) }, '×'));
    }));
    levelOut.textContent = level.value + '%';
  }
  level.oninput = () => { levelOut.textContent = level.value + '%'; };
  const ok = async () => {
    if (rec) await stopRec(); if (player) player.pause();
    try { update(await call('voice.set', { level: +level.value, names: names.map((n, i) => n.value.trim() || VNAMES[i]) })); closeModal(); } catch (e) { toast(e.message, 'error'); }
  };
  draw();
  openModal(h('div', { class: 'dialog wide' }, h('header', null, 'Messaggi vocali'), h('div', { class: 'body' }, h('div', { style: 'grid-column:1/-1;flex:1;min-width:0' },
    h('div', { class: 'row', style: 'margin-bottom:10px' }, mic, h('label', { class: 'lab' }, 'Livello di trasmissione ', levelOut), level),
    rows,
    h('div', { class: 'hint', style: 'margin-top:10px' }, 'In SSB, AM e FM i tasti F1-F12 della pagina SSB-CW trasmettono questi messaggi; un secondo clic o Esc li ferma. Il messaggio esce dall\'uscita audio verso la radio scelta nella scheda FT8-FT4-FT2, con lo stesso PTT. Sulla FT-710, nel menu, la sorgente della modulazione in SSB deve essere l\'ingresso USB (posteriore), non il microfono: altrimenti la radio trasmette ma non si sente il messaggio. Fai la prima prova a bassa potenza e regola il livello guardando l\'ALC.'))),
    h('footer', null, h('button', { onclick: () => { if (rec) stopRec(); if (player) player.pause(); closeModal(); } }, t('Chiudi')), h('button', { class: 'primary', onclick: ok }, t('Salva')))));
}
