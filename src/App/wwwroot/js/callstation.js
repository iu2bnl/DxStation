import { call, toast } from './core.js';

/** Chiama la stazione di una decodifica e dice com'è andata. */
let busy = false;
export async function callStation(args) {
  if (busy) return;
  busy = true;
  try { const r = await call('tx.call', args); toast(r.wait > 0.5 ? `${r.call}: trasmetto fra ${Math.ceil(r.wait)} s, al prossimo turno` : `Chiamo ${r.call} adesso`, 'ok', 6000); }
  catch (e) { toast(e.message, 'warn', 6000); }
  finally { busy = false; }
}
