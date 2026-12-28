using System.Collections.Concurrent;
using DxStation.Core.Digital;
using PortAudioSharp;
using PaStream = PortAudioSharp.Stream;

namespace DxStation.Core.Platform;

/// <summary>Schede audio: WASAPI su Windows, PortAudio (CoreAudio) su macOS.</summary>
public static class AudioHw
{
    public static List<AudioDevice> Devices() => OperatingSystem.IsWindows() ? WasapiSource.Devices() : PortAudioHw.Devices();
    public static IAudioSource Source(string id, string channel) => OperatingSystem.IsWindows() ? new WasapiSource(id, channel) : new PortAudioSource(id, channel);
    public static IAudioSink Sink(string id, string channel) => OperatingSystem.IsWindows() ? new WasapiSink(id, channel) : new PortAudioSink(id, channel);
}

internal static class PortAudioHw
{
    internal static readonly object Sync = new();
    private static bool _init; private static int _open;

    // PortAudio legge l'elenco delle schede solo all'avvio: per vedere una scheda appena collegata
    // si riparte, ma mai mentre un flusso è aperto
    private static void Refresh()
    {
        if (_open > 0) return;
        if (_init) PortAudio.Terminate();
        _init = false; PortAudio.Initialize(); _init = true;
    }

    /// <summary>Il nome è l'identificativo (l'indice di PortAudio cambia); i doppioni prendono un numero.</summary>
    private static List<(string Id, int Index, DeviceInfo Info, bool Output)> All()
    {
        var l = new List<(string, int, DeviceInfo, bool)>();
        for (int output = 0; output < 2; output++)
        {
            var seen = new Dictionary<string, int>();
            for (int i = 0; i < PortAudio.DeviceCount; i++)
            {
                var d = PortAudio.GetDeviceInfo(i);
                if ((output == 1 ? d.maxOutputChannels : d.maxInputChannels) < 1) continue;
                int n = seen[d.name] = seen.GetValueOrDefault(d.name) + 1;
                l.Add(((output == 1 ? "out:" : "in:") + d.name + (n > 1 ? " #" + n : ""), i, d, output == 1));
            }
        }
        return l;
    }

    public static List<AudioDevice> Devices()
    {
        lock (Sync)
        {
            Refresh();
            return All().Select(d => new AudioDevice(d.Id, d.Id[(d.Id.IndexOf(':') + 1)..], d.Output)).ToList();
        }
    }

    internal static (int Index, DeviceInfo Info)? Find(string id, bool output)
    {
        Refresh();
        if (id.Length == 0 && !output)
        {
            int i = PortAudio.DefaultInputDevice;
            return i < 0 ? null : (i, PortAudio.GetDeviceInfo(i));
        }
        foreach (var d in All()) if (d.Output == output && d.Id == id) return (d.Index, d.Info);
        return null;
    }

    internal static void Opened() => _open++;
    internal static void Closed() { lock (Sync) _open--; }
}

internal sealed class PortAudioSource : IAudioSource
{
    private readonly PaStream _stream;
    private readonly PaStream.Callback _callback; // il delegato va tenuto vivo finché il flusso esiste
    private readonly int _channels, _channel;
    private readonly BlockingCollection<float[]> _queue = new(200);
    private Thread? _worker; private Timer? _watch; private long _last; private volatile bool _closing;
    public int Rate { get; }
    public event Action<float[]>? Data;
    public event Action<string>? Failed;

    public PortAudioSource(string id, string channel)
    {
        lock (PortAudioHw.Sync)
        {
            var (index, info) = PortAudioHw.Find(id, false) ?? throw new Exception(id.Length > 0 ? "L'ingresso audio scelto non è collegato: scegline un altro" : "Nessun ingresso audio collegato al computer");
            _channels = Math.Min(2, info.maxInputChannels); Rate = (int)info.defaultSampleRate;
            _channel = channel switch { "right" => 1, "both" => 2, _ => 0 };
            var p = new StreamParameters { device = index, channelCount = _channels, sampleFormat = SampleFormat.Float32, suggestedLatency = 0.06, hostApiSpecificStreamInfo = IntPtr.Zero };
            _callback = OnData;
            _stream = new PaStream(p, null, Rate, 0, StreamFlags.ClipOff, _callback, IntPtr.Zero);
            PortAudioHw.Opened();
        }
    }

    private unsafe StreamCallbackResult OnData(IntPtr input, IntPtr output, uint frames, ref StreamCallbackTimeInfo time, StreamCallbackFlags flags, IntPtr user)
    {
        if (_closing) return StreamCallbackResult.Complete;
        var x = (float*)input; var r = new float[frames]; int c = Math.Min(_channel, _channels - 1);
        for (int i = 0; i < frames; i++)
            r[i] = _channel == 2 && _channels > 1 ? (x[i * 2] + x[i * 2 + 1]) / 2 : x[i * _channels + c];
        Volatile.Write(ref _last, Environment.TickCount64);
        _queue.TryAdd(r); // il filo audio non deve mai aspettare
        return StreamCallbackResult.Continue;
    }

    public void Start()
    {
        _worker = new Thread(() => { foreach (var block in _queue.GetConsumingEnumerable()) if (!_closing) Data?.Invoke(block); }) { IsBackground = true, Name = "Audio" };
        _worker.Start();
        Volatile.Write(ref _last, Environment.TickCount64);
        _stream.Start();
        // una scheda scollegata smette semplicemente di consegnare audio
        _watch = new Timer(_ => { if (!_closing && Environment.TickCount64 - Volatile.Read(ref _last) > 4000) { _watch?.Dispose(); Failed?.Invoke("la scheda audio si è fermata"); } }, null, 2000, 2000);
    }

    public void Dispose()
    {
        if (_closing) return;
        _closing = true; _watch?.Dispose();
        try { _stream.Stop(); } catch { } try { _stream.Dispose(); } catch { }
        _queue.CompleteAdding(); PortAudioHw.Closed();
    }
}

internal sealed class PortAudioSink : IAudioSink
{
    private readonly int _index, _channels; private readonly string _channel;
    private PaStream? _stream; private PaStream.Callback? _callback; private volatile bool _closing; private bool _open;
    public int Rate { get; }
#pragma warning disable CS0067
    public event Action<string>? Failed;
#pragma warning restore CS0067

    public PortAudioSink(string id, string channel)
    {
        _channel = channel;
        lock (PortAudioHw.Sync)
        {
            var (index, info) = PortAudioHw.Find(id, true) ?? throw new Exception("L'uscita audio scelta per trasmettere non è collegata");
            _index = index; _channels = Math.Min(2, info.maxOutputChannels); Rate = (int)info.defaultSampleRate;
        }
    }

    public unsafe void Play(float[] mono, double at, Func<float> gain)
    {
        long pos = long.MinValue; float g = 0; bool left = _channel != "right", right = _channel != "left";
        _callback = (IntPtr input, IntPtr output, uint frames, ref StreamCallbackTimeInfo time, StreamCallbackFlags flags, IntPtr user) =>
        {
            var o = (float*)output;
            if (pos == long.MinValue)
            {
                // il primo campione esce dalla scheda dopo la latenza dichiarata: si tiene conto anche di quella
                double latency = Math.Clamp(time.outputBufferDacTime - time.currentTime, 0, 0.5);
                g = gain(); pos = -(long)(Math.Max(0, at - TxEngine.Now() - latency) * Rate);
            }
            for (int i = 0; i < frames; i++, pos++)
            {
                g += (gain() - g) * 0.001f;
                float v = !_closing && pos >= 0 && pos < mono.Length ? mono[pos] * g : 0;
                if (_channels == 1) o[i] = v;
                else { o[i * 2] = left ? v : 0; o[i * 2 + 1] = right ? v : 0; }
            }
            return _closing || pos >= mono.Length + Rate / 4 ? StreamCallbackResult.Complete : StreamCallbackResult.Continue;
        };
        lock (PortAudioHw.Sync)
        {
            var p = new StreamParameters { device = _index, channelCount = _channels, sampleFormat = SampleFormat.Float32, suggestedLatency = 0.1, hostApiSpecificStreamInfo = IntPtr.Zero };
            _stream = new PaStream(null, p, Rate, 0, StreamFlags.ClipOff, _callback, IntPtr.Zero);
            PortAudioHw.Opened(); _open = true;
        }
        _stream.Start();
    }

    public void Dispose()
    {
        _closing = true;
        try { _stream?.Abort(); } catch { } try { _stream?.Dispose(); } catch { }
        if (_open) { _open = false; PortAudioHw.Closed(); }
    }
}
