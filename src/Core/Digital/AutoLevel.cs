namespace DxStation.Core.Digital;

/// <summary>
/// Sceglie il livello audio (Pwr) guardando i misuratori della radio: il più alto che dà la potenza impostata senza far intervenire l'ALC.
/// Un'istanza per ogni banda e modo, così ricorda fin dove si può salire.
/// </summary>
public sealed class AutoLevel
{
    /// <summary>Sotto questo valore (da 0 a 1) l'ALC si considera fermo.</summary>
    public const double Quiet = 0.04;
    private double _ceil = 1, _lastGain, _lastWatt, _alc; private int _hold; private int? _set;

    /// <summary>ok: a posto; up/down: sta regolando; limit: livello al massimo ma potenza non piena; swr: ROS alto.</summary>
    public string State { get; private set; } = "";

    /// <summary>Da chiamare a ogni trasmissione: le condizioni possono essere un po' cambiate.</summary>
    public void Begin() { _ceil = Math.Min(1, _ceil * 1.03); _lastGain = 0; _hold = 0; }

    /// <summary>Una lettura dei misuratori con il livello attuale; restituisce quello nuovo, uguale se va già bene.</summary>
    public double Step(double gain, double alc, double? watt, int? set, double? swr)
    {
        if (set != _set) { _set = set; _ceil = 1; _lastGain = 0; } // cambiata la potenza sulla radio: si ricomincia
        if (alc > Quiet)
        {
            // appena abbassato: il misuratore ALC della radio torna giù piano, abbassare ancora toglierebbe potenza per niente
            if (_hold > 0 && alc < _alc + 0.003) { _hold = alc < _alc - 0.003 ? 1 : _hold - 1; _alc = Math.Min(_alc, alc); State = "down"; return gain; }
            _hold = 1; _alc = alc;
            _ceil = Math.Min(_ceil, gain * 0.98); _lastGain = 0; State = "down";
            return Math.Max(0.01, gain * (alc > 0.5 ? 0.7 : alc > 0.25 ? 0.82 : alc > 0.1 ? 0.9 : 0.96));
        }
        _hold = 0;
        if (set > 0 && watt >= set * 0.97) { State = "ok"; return gain; }
        if (swr > 3) { State = "swr"; return gain; } // con ROS alto la radio riduce da sola: spingere non serve
        if (watt < 0.5 && gain >= 0.5) { State = "limit"; return gain; } // nessuna potenza: l'audio non arriva alla radio
        // livello alzato ma potenza ferma: oltre non si guadagna, si torna dove bastava
        if (_lastGain > 0 && watt > 1 && gain > _lastGain * 1.08 && watt < _lastWatt * 1.02) { var back = _lastGain; _ceil = Math.Min(_ceil, back); _lastGain = 0; State = "ok"; return back; }
        if (gain >= _ceil * 0.995) { State = _ceil < 1 ? "ok" : "limit"; return gain; }
        // la potenza cresce col quadrato del livello: si va vicino al punto giusto senza superarlo
        double up = set > 0 && watt > 1 ? Math.Clamp(Math.Sqrt(set.Value / watt.Value), 1.02, 1.35) : watt == null || set is null or 0 ? 1.12 : 1.35;
        _lastGain = gain; _lastWatt = watt ?? 0; State = "up"; return Math.Min(_ceil, Math.Max(0.02, gain * up));
    }
}
