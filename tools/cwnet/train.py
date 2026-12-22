# Rete neurale per leggere il CW (motore AI di DxStation): addestramento su segnali sintetici.
# Uso: python train.py <uscita> <passi> [unità GRU] [pesi di partenza .pt]. Serve PyTorch con CUDA.
# Il file <uscita>.bin va copiato in src/Core/Digital/cwnet.bin.
# La rete inclusa: 24000 passi da zero, poi 14000 partendo da quei pesi (normalizzazione locale del rumore).
# Ingresso: 9 bande intorno alla nota (ogni 5 ms), uscita: lettere con CTC (50 al secondo).
import math, os, sys, time, struct, random
import numpy as np
import torch, torch.nn as nn, torch.nn.functional as F

TABLE = {'A': ".-", 'B': "-...", 'C': "-.-.", 'D': "-..", 'E': ".", 'F': "..-.", 'G': "--.", 'H': "....", 'I': "..", 'J': ".---", 'K': "-.-", 'L': ".-..", 'M': "--",
         'N': "-.", 'O': "---", 'P': ".--.", 'Q': "--.-", 'R': ".-.", 'S': "...", 'T': "-", 'U': "..-", 'V': "...-", 'W': ".--", 'X': "-..-", 'Y': "-.--", 'Z': "--..",
         '0': "-----", '1': ".----", '2': "..---", '3': "...--", '4': "....-", '5': ".....", '6': "-....", '7': "--...", '8': "---..", '9': "----.",
         '/': "-..-.", '?': "..--..", '.': ".-.-.-", ',': "--..--", '=': "-...-", '+': ".-.-.", '-': "-....-", '@': ".--.-.", '(': "-.--.", ':': "---...", "'": ".----.",
         '*': "...-.-", '&': ".-..."}
VOCAB = ['', ' '] + list(TABLE.keys())  # 0 = vuoto (CTC), 1 = spazio
IDX = {c: i for i, c in enumerate(VOCAB)}
RATE, HOP, WIN, BANDS = 12000, 60, 240, 9
OFFS = [(-4 + i) * 40.0 for i in range(BANDS)]
T_SEC = 8.0
NS = int(T_SEC * RATE)

# ---------------- testo ----------------
LET = "ABCDEFGHIJKLMNOPQRSTUVWXYZ"; DIG = "0123456789"
PFX = ["I", "IK", "IZ", "IW", "IU", "IN", "IR", "DL", "DK", "DJ", "DO", "W", "K", "N", "AA", "KB", "VE", "VA", "JA", "JH", "EA", "EB", "F", "G", "M", "OH", "SP", "SQ", "UA", "RA", "R",
       "OK", "OM", "HA", "YO", "LZ", "S5", "9A", "E7", "YU", "SV", "TA", "4X", "ZS", "VK", "ZL", "PY", "LU", "CE", "XE", "HB9", "OE", "ON", "PA", "LA", "SM", "OZ", "ES", "YL", "LY", "UR", "EW", "UT", "CT", "EI", "GM", "GW", "TF", "VU", "BY", "BV", "HL", "DS", "9V", "YB", "DU", "A6", "A7", "EX", "UN", "4L", "EU", "ER", "Z3", "T7", "9H", "IS0", "IT9"]
WORDS = ("CQ CQ CQ DE K KN TU TNX TKS FER CALL UR RST 5NN 599 579 559 449 339 NAME OP QTH HW HW? BK R FB OM YL ES PSE AGN QSL QRZ QRZ? TEST UP QRS QRQ QRM QRN QSB QSY QRL QRL? "
         "GM GA GE GN DR VY 73 72 88 CUL SK AR AS BT EE GL GD WX TEMP RIG ANT PWR W WATTS DIPOLE YAGI VERT HR HERE IS MY NR SRI LOOP INFO EU DX TOO NICE TO MEET U U ALL AND "
         "MARCO MARIO LUCA PAOLO JOHN BOB HANS PETER TOM JIM ANNA ROME TORINO MILANO BERLIN PARIS LONDON TOKYO NEW YORK MADRID WIEN 100W 5W 1KW 12 14 15 16 20 25 28 FT710 IC7300 K3 "
         "LOC JN45 JN61 JO62 FN42 QTC QSO QRP QRO OK OK? CFM SOLID COPY SOLID CPY ALL OK BUT PSE RPT NAME? QTH? RST? ?").split()

def callsign(r):
    s = r.choice(PFX)
    if not s[-1].isdigit(): s += r.choice(DIG)
    s += "".join(r.choice(LET) for _ in range(r.choice([1, 2, 2, 3, 3, 3])))
    if r.random() < 0.06: s += r.choice(["/P", "/M", "/QRP", "/" + r.choice(DIG)])
    if r.random() < 0.04: s = r.choice(PFX) + r.choice(DIG) + "/" + s
    return s

def sentence(r, n=70):
    out = []
    kind = r.random()
    while sum(len(w) + 1 for w in out) < n:
        if kind < 0.35:  # QSO
            x = r.random()
            out.append(callsign(r) if x < 0.22 else r.choice(WORDS))
        elif kind < 0.55:  # contest e pile-up
            x = r.random()
            out.append(callsign(r) if x < 0.45 else r.choice(["5NN", "TU", "TEST", "CQ", "UP", "E", "EE", "R", "QRZ", "?", "AGN", "599", "NR"] + [str(r.randint(1, 40)), str(r.randint(1, 2000)), "0" + str(r.randint(1, 99))]))
        elif kind < 0.65:  # numeri
            out.append("".join(r.choice(DIG) for _ in range(r.randint(1, 6))))
        else:  # segni a caso, perché la rete non si inventi parole
            al = LET * 3 + DIG + "/?=.,+-*&(@:'" if r.random() < 0.3 else LET * 3 + DIG
            out.append("".join(r.choice(al) for _ in range(r.randint(1, 8))))
    return " ".join(out)

# ---------------- tempi del tasto ----------------
def keying(text, r, t0, wpm):
    """Restituisce elementi (inizio, fine) in secondi e lettere (simbolo, inizio, fine)."""
    dot = 1.2 / wpm
    dash = r.uniform(2.6, 3.7) if r.random() < 0.6 else 3.0 + r.gauss(0, 0.1)
    egap = r.uniform(0.85, 1.15); cgap = 3 * (r.uniform(0.85, 1.25) if r.random() < 0.7 else r.uniform(1.2, 2.2)); wgap = 7 * r.uniform(0.75, 1.5)
    jit = r.choice([0, 0, 0.03, 0.06, 0.1, 0.14, 0.2, 0.25]) * r.random() * 1.4
    bias = r.uniform(-0.15, 0.25) if r.random() < 0.4 else 0  # peso: tasto giù più lungo
    drift = r.uniform(-0.12, 0.12) if r.random() < 0.4 else 0
    bug = r.random() < 0.08  # tasto semiautomatico: punti regolari, linee a mano
    def J(x, s=jit): return x * max(0.35, 1 + s * r.gauss(0, 1))
    t = t0; els = []; chars = []
    for i, c in enumerate(text):
        d = dot * (1 + drift * (t - t0) / T_SEC)
        if c == ' ':
            t += J(d * (wgap - cgap)); chars.append((' ', t, t)); continue
        code = TABLE[c]; start = t
        for k, e in enumerate(code):
            l = d * (1 if e == '.' else (dash * (r.uniform(0.85, 1.3) if bug else 1)))
            l = J(l, jit * (0.3 if bug and e == '.' else 1)) + bias * d
            els.append((t, t + l)); t += l
            if k < len(code) - 1: t += max(0.25 * d, J(d * egap) - bias * d)
        chars.append((c, start, t))
        t += max(0.5 * d, J(d * cgap) - bias * d)
        if t > T_SEC + 2: break
    return els, chars

def envelope(els, rise, n=NS):
    x = np.zeros(n, np.float32)
    for a, b in els:
        i0, i1 = max(0, int(a * RATE)), min(n, int(b * RATE))
        if i1 <= i0: continue
        u = (np.arange(i0, i1) / RATE)
        k = np.minimum(u - a, b - u) / rise
        x[i0:i1] = np.where(k >= 1, 1, 0.5 - 0.5 * np.cos(np.pi * np.clip(k, 0, 1)))
    return x

def label(chars):
    lab = []; prev_space = False
    for c, a, b in chars:
        if c == ' ': prev_space = True; continue
        if a < 0.02 or b > T_SEC - 0.02: continue
        if lab and prev_space: lab.append(1)
        lab.append(IDX[c]); prev_space = False
    # niente spazio prima della prima lettera presa
    return lab

class Data(torch.utils.data.IterableDataset):
    def __init__(self, seed, fixed=None): self.seed = seed; self.fixed = fixed
    def __iter__(self):
        wi = torch.utils.data.get_worker_info(); r = random.Random(self.seed + (wi.id if wi else 0) * 100003)
        while True: yield self.one(r)
    def one(self, r, cond=None):
        cond = dict(cond or self.fixed or {})
        wpm = cond.get('wpm') or math.exp(r.uniform(math.log(9), math.log(48)))
        none = cond.get('none', r.random() < 0.07)
        t0 = r.uniform(-3.0, 2.5) if r.random() < 0.8 else r.uniform(-1, T_SEC - 1.5)
        text = sentence(r, int(wpm * 0.9 * T_SEC / 1.2 * 0.5) + 20)
        els, chars = keying(text, r, t0, wpm)
        if r.random() < 0.15:  # pausa a metà
            cut = r.uniform(0, T_SEC); gap = r.uniform(0.5, 4)
            els = [(a + gap, b + gap) if a > cut else (a, b) for a, b in els]; chars = [(c, a + gap, b + gap) if a > cut else (c, a, b) for c, a, b in chars]
        rise = r.uniform(0.001, 0.008)
        env = envelope(els, rise) if not none else np.zeros(NS, np.float32)
        lab = [] if none else label(chars)
        # disturbi: un'altra stazione
        q = np.zeros(NS, np.float32); qoff = 0.0; qdb = -99.0
        if r.random() < cond.get('qrm', 0.35):
            qw = math.exp(r.uniform(math.log(10), math.log(40))); qe, _ = keying(sentence(r, 80), r, r.uniform(-4, 3), qw)
            q = envelope(qe, r.uniform(0.002, 0.008)); qoff = r.choice([-1, 1]) * r.uniform(55, 380); qdb = r.uniform(-15, 15)
            if 'qrmhz' in cond: qoff = cond['qrmhz']; qdb = cond['qrmdb']
        p = dict(snr=cond.get('snr', r.uniform(-13, 22) if r.random() < 0.85 else r.uniform(-6, 6)),
                 tone=r.uniform(350, 1000), err=cond.get('err', max(-22, min(22, r.gauss(0, 7)))), drift=cond.get('drift', r.gauss(0, 6) if r.random() < 0.3 else 0),
                 fade=cond.get('fade', r.choice([0, 0, 0, 1, 2])), fd=cond.get('fd', math.exp(r.uniform(math.log(0.05), math.log(2.0)))), K=r.uniform(0.5, 10),
                 qoff=qoff, qdb=qdb, carrier=(r.random() < 0.05), coff=r.choice([-1, 1]) * r.uniform(50, 300), cdb=r.uniform(-10, 10),
                 qrn=cond.get('qrn', r.uniform(0.5, 5) if r.random() < 0.25 else 0), seed=r.getrandbits(31))
        return env, q, np.array([p[k] for k in KEYS], np.float64), np.array(lab, np.int64)

KEYS = ['snr', 'tone', 'err', 'drift', 'fade', 'fd', 'K', 'qoff', 'qdb', 'carrier', 'coff', 'cdb', 'qrn', 'seed']

def collate(b):
    env = torch.from_numpy(np.stack([x[0] for x in b])); q = torch.from_numpy(np.stack([x[1] for x in b])); p = torch.from_numpy(np.stack([x[2] for x in b]))
    labs = [torch.from_numpy(x[3]) for x in b]; ll = torch.tensor([len(l) for l in labs]); lab = torch.cat(labs) if ll.sum() > 0 else torch.zeros(0, dtype=torch.long)
    return env, q, p, lab, ll

def fading(B, n, fd, K, kind, g):
    """Guadagno complesso lento (100 punti al secondo) portato a 12 kHz."""
    m = int(n / 120) + 2; dev = fd.device
    w = torch.randn(B, m, dtype=torch.complex64, device=dev, generator=g)
    f = torch.fft.fftfreq(m, d=0.01, device=dev).abs()[None, :]
    spec = torch.fft.fft(w) * torch.exp(-(f / fd[:, None]) ** 2)
    h = torch.fft.ifft(spec); h = h / (h.abs().pow(2).mean(1, keepdim=True).sqrt() + 1e-9)
    ric = torch.sqrt(K / (K + 1))[:, None] + torch.sqrt(1 / (K + 1))[:, None] * h
    gain = torch.where((kind == 1)[:, None], ric, h); gain = torch.where((kind == 0)[:, None], torch.ones_like(h), gain)
    gr = F.interpolate(gain.real[:, None], size=n, mode='linear', align_corners=False)[:, 0]; gi = F.interpolate(gain.imag[:, None], size=n, mode='linear', align_corners=False)[:, 0]
    return torch.complex(gr, gi)

def synth(env, q, p, dev, g):
    """Audio a 12 kHz come arriva dalla radio, poi le 9 bande intorno alla nota stimata."""
    B, n = env.shape; env = env.to(dev); q = q.to(dev); p = p.to(dev, torch.float32)
    snr, tone, err, drift, kind, fd, K, qoff, qdb, car, coff, cdb, qrn = [p[:, i] for i in range(13)]
    t = torch.arange(n, device=dev, dtype=torch.float32)[None, :] / RATE
    f = tone[:, None] + drift[:, None] * (t / T_SEC - 0.5)
    ph = 2 * math.pi * torch.cumsum(f / RATE, 1) + 2 * math.pi * torch.rand(B, 1, device=dev, generator=g)
    gain = fading(B, n, fd, K, kind.long(), g)
    x = env * (gain * torch.exp(1j * ph)).real
    qg = 10 ** (qdb / 20); qph = 2 * math.pi * (tone + qoff)[:, None] * t + 2 * math.pi * torch.rand(B, 1, device=dev, generator=g)
    x = x + qg[:, None] * q * torch.cos(qph)
    cg = torch.where(car > 0.5, 10 ** (cdb / 20), torch.zeros_like(cdb)); x = x + cg[:, None] * torch.cos(2 * math.pi * (tone + coff)[:, None] * t)
    sd = torch.sqrt(6 / 10 ** (snr / 10))
    noise = torch.randn(B, n, device=dev, generator=g) * sd[:, None]
    # il rumore cambia livello: AGC, un'altra antenna, la banda che si apre
    step = (torch.rand(B, 1, device=dev, generator=g) < 0.3).float(); at = torch.rand(B, 1, device=dev, generator=g) * T_SEC
    db = (torch.rand(B, 1, device=dev, generator=g) * 16 - 8) * step
    ramp = (torch.rand(B, 1, device=dev, generator=g) < 0.15).float() * (torch.rand(B, 1, device=dev, generator=g) * 12 - 6) * (t / T_SEC - 0.5)
    noise = noise * 10 ** ((db * (t > at).float() + ramp) / 20)
    # scariche: brevi lampi di rumore forte
    if (qrn > 0).any():
        rate = qrn[:, None] / RATE; hit = (torch.rand(B, n, device=dev, generator=g) < rate).float() * (8 + 22 * torch.rand(B, n, device=dev, generator=g))
        tau = 40.0; k = torch.exp(-torch.arange(0, 240, device=dev, dtype=torch.float32) / tau).flip(0)
        burst = F.conv1d(F.pad(hit[:, None], (239, 0)), k[None, None])[:, 0]
        noise = noise * (1 + burst)
    x = x + noise
    x = x * (10 ** torch.empty(B, 1, device=dev).uniform_(-2, 1, generator=g))  # volume qualsiasi
    return features(x, tone + err)

HANN = None
def features(x, hz):
    """x: (B, n) a 12 kHz, hz: nota stimata (B,). Uscita (B, 9, frames): log10 della potenza meno la mediana."""
    global HANN
    dev = x.device; B, n = x.shape
    if HANN is None or HANN.device != dev: HANN = (0.5 - 0.5 * torch.cos(2 * math.pi * torch.arange(WIN, device=dev, dtype=torch.float64) / WIN)).float()
    fr = x.unfold(1, WIN, HOP) * HANN  # (B, F, 240)
    k = torch.arange(WIN, device=dev, dtype=torch.float64)
    w = 2 * math.pi * (hz.double()[:, None] + torch.tensor(OFFS, device=dev, dtype=torch.float64)[None, :]) / RATE  # (B, 9)
    ang = w[:, None, :] * k[None, :, None]  # (B, 240, 9)
    c = torch.cos(ang).float(); s = torch.sin(ang).float()
    re = torch.bmm(fr, c); im = torch.bmm(fr, s)
    pw = re * re + im * im
    lg = torch.log10(pw + 1e-20).transpose(1, 2)  # (B, 9, F)
    return ((lg - floor(lg)) * 0.5).clamp(-2, 5)

def floor(lg):
    """Livello del rumore locale: mediana di tutte le bande su ±1 s, ogni 0,25 s, interpolata."""
    B, _, Fr = lg.shape; nb = max(1, Fr // 50); c = [25 + 50 * j for j in range(nb)]
    m = torch.stack([lg[:, :, max(0, x - 200):min(Fr, x + 200)].reshape(B, -1).median(1).values for x in c], 1)  # (B, nb)
    if nb == 1: return m[:, :1, None].expand(B, 1, Fr)
    t = torch.arange(Fr, device=lg.device)
    j = ((t - 25) // 50).clamp(0, nb - 2); w = ((t - 25 - 50 * j).float() / 50).clamp(0, 1)
    return (m[:, j] + (m[:, j + 1] - m[:, j]) * w[None, :])[:, None, :]

class Net(nn.Module):
    def __init__(self, H=96):
        super().__init__()
        self.c1 = nn.Conv1d(BANDS, 48, 5, padding=2); self.c2 = nn.Conv1d(48, 64, 5, stride=2, padding=2); self.c3 = nn.Conv1d(64, 64, 5, stride=2, padding=2)
        self.rnn = nn.GRU(64, H, num_layers=2, bidirectional=True, batch_first=True); self.out = nn.Linear(2 * H, len(VOCAB)); self.H = H
    def forward(self, f):
        x = F.relu(self.c1(f)); x = F.relu(self.c2(x)); x = F.relu(self.c3(x))
        x, _ = self.rnn(x.transpose(1, 2)); return self.out(x)  # (B, T, V)

def greedy(logits):
    best = logits.argmax(-1).cpu().numpy(); out = []
    for row in best:
        s = []; prev = 0
        for v in row:
            if v != prev and v != 0: s.append(VOCAB[v])
            prev = v
        out.append("".join(s))
    return out

def lev(a, b):
    d = list(range(len(b) + 1))
    for i, ca in enumerate(a, 1):
        p, d[0] = d[0], i
        for j, cb in enumerate(b, 1): p, d[j] = d[j], min(d[j] + 1, d[j - 1] + 1, p + (ca != cb))
    return d[len(b)]

def text_of(lab): return "".join(VOCAB[i] for i in lab)

EVAL = [("15wpm -3dB", dict(wpm=15, snr=-3, qrm=0, fade=0, qrn=0)), ("25wpm -3dB", dict(wpm=25, snr=-3, qrm=0, fade=0, qrn=0)), ("35wpm 0dB", dict(wpm=35, snr=0, qrm=0, fade=0, qrn=0)),
        ("25wpm -6dB", dict(wpm=25, snr=-6, qrm=0, fade=0, qrn=0)), ("25wpm +6dB", dict(wpm=25, snr=6, qrm=0, fade=0, qrn=0)), ("QSB Rayleigh 1Hz 6dB", dict(wpm=22, snr=6, qrm=0, fade=2, fd=1.0, qrn=0)),
        ("QRM 120Hz 0dB", dict(wpm=24, snr=6, qrm=1, qrmhz=120, qrmdb=0, fade=0, qrn=0)), ("QRN 3/s", dict(wpm=24, snr=6, qrm=0, fade=0, qrn=3)), ("misto", {})]

def evaluate(net, dev, n=96):
    net.eval(); res = []; g = torch.Generator(device=dev); g.manual_seed(1234)
    with torch.no_grad():
        for name, cond in EVAL:
            r = random.Random(77); ds = Data(0); b = collate([ds.one(r, cond) for _ in range(n)])
            f = synth(b[0], b[1], b[2], dev, g); out = greedy(net(f)); labs = torch.split(b[3], b[4].tolist())
            e = sum(lev(o, text_of(l.tolist())) for o, l in zip(out, labs)); tot = max(1, int(b[4].sum()))
            res.append((name, e / tot, out[0], text_of(labs[0].tolist())))
    net.train(); return res

def export(net, path):
    sd = {k: v.detach().cpu().float().numpy() for k, v in net.state_dict().items()}
    with open(path, 'wb') as fo:
        fo.write(b'CWNN'); fo.write(struct.pack('<iii', 1, net.H, len(sd)))
        for k, v in sd.items():
            name = k.encode(); fo.write(struct.pack('<i', len(name))); fo.write(name); fo.write(struct.pack('<i', v.ndim)); fo.write(struct.pack('<' + 'i' * v.ndim, *v.shape)); fo.write(v.astype('<f4').tobytes())

def main():
    out = sys.argv[1]; steps = int(sys.argv[2]); H = int(sys.argv[3]) if len(sys.argv) > 3 else 96
    dev = torch.device('cuda'); torch.backends.cudnn.benchmark = True
    net = Net(H).to(dev); print("parametri", sum(p.numel() for p in net.parameters()), flush=True)
    lr = 2e-3
    if len(sys.argv) > 4: net.load_state_dict(torch.load(sys.argv[4])); lr = 1e-3; print("si parte da", sys.argv[4], flush=True)
    opt = torch.optim.AdamW(net.parameters(), lr, weight_decay=1e-4)
    sch = torch.optim.lr_scheduler.OneCycleLR(opt, lr, total_steps=steps, pct_start=0.06)
    dl = torch.utils.data.DataLoader(Data(int(time.time())), batch_size=128, num_workers=5, collate_fn=collate, persistent_workers=True, prefetch_factor=4)
    ctc = nn.CTCLoss(zero_infinity=True); g = torch.Generator(device=dev); g.manual_seed(int(time.time()))
    t0 = time.time(); avg = None
    for step, (env, q, p, lab, ll) in enumerate(dl):
        if step >= steps: break
        with torch.no_grad(): f = synth(env, q, p, dev, g)
        lo = net(f).log_softmax(-1).transpose(0, 1)
        loss = ctc(lo, lab.to(dev), torch.full((lo.shape[1],), lo.shape[0], dtype=torch.long), ll)
        opt.zero_grad(); loss.backward(); nn.utils.clip_grad_norm_(net.parameters(), 1.0); opt.step(); sch.step()
        avg = loss.item() if avg is None else avg * 0.98 + loss.item() * 0.02
        if step % 200 == 0: print(f"{step} perdita {avg:.3f} {time.time() - t0:.0f}s", flush=True)
        if step % 2000 == 0 and step > 0 or step == steps - 1:
            for name, c, o, l in evaluate(net, dev): print(f"   {name:22s} {c * 100:5.1f}%  {o[:60]} | {l[:60]}", flush=True)
            torch.save(net.state_dict(), out + ".pt"); export(net, out + ".bin")
    # vettore di prova per il C#: audio, nota, uscita
    net.eval(); r = random.Random(5); env, q, p, lab, ll = collate([Data(0).one(r, dict(wpm=22, snr=3, qrm=0, fade=0, qrn=0))])
    g.manual_seed(9); B, n = env.shape
    x = (env.to(dev) * torch.cos(2 * math.pi * 700 * torch.arange(n, device=dev) / RATE)) + torch.randn(1, n, device=dev, generator=g) * 0.5
    f = features(x, torch.tensor([703.0], device=dev)); lg = net(f)[0].log_softmax(-1)
    with open(out + ".test", 'wb') as fo:
        fo.write(struct.pack('<ii', n, lg.shape[0])); fo.write(x[0].cpu().numpy().astype('<f4').tobytes()); fo.write(f[0].detach().cpu().numpy().astype('<f4').tobytes()); fo.write(lg.detach().cpu().numpy().astype('<f4').tobytes())
    print("prova:", greedy(lg[None])[0], "|", text_of(lab.tolist()))

if __name__ == '__main__': main()
