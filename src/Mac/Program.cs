using System.Text.Json;
using DxStation.Core;
using Photino.NET;

namespace DxStation.Mac;

public static class Program
{
    // ~/Library/Application Support/DxStation, oppure la cartella indicata in DXSTATION_DATA
    private static readonly string DataDir =
        Environment.GetEnvironmentVariable("DXSTATION_DATA") is { Length: > 0 } custom
            ? Path.GetFullPath(custom)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DxStation");

    // dentro DxStation.app interfaccia e dati stanno in Contents/Resources, altrimenti accanto al programma
    private static readonly string ResDir =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources")) is var r && Directory.Exists(Path.Combine(r, "wwwroot"))
            ? r : AppContext.BaseDirectory;

    [STAThread]
    public static int Main(string[] args)
    {
        Directory.CreateDirectory(DataDir);
        var restart = args.Contains("--restart");
        FileStream? single = null;
        for (int i = 0; single == null && i < (restart ? 120 : 1); i++)
        {
            try { single = new FileStream(Path.Combine(DataDir, "in-uso.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { if (restart) Thread.Sleep(500); }
        }
        if (single == null) { MacShell.Notify("DxStation", "DxStation è già aperto"); return 0; }

        var app = MacUpdate.AppBundle();
        // si aggiorna da GitHub solo l'app vera, non una copia di prova
        var backend = new Backend(DataDir, ResDir) { SelfUpdate = app != null };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { LogCrash(e.ExceptionObject as Exception); backend.PanicStop(); };

        int closed = 0;
        void Shutdown()
        {
            if (Interlocked.Exchange(ref closed, 1) != 0) return;
            backend.PanicStop(); backend.ForceExitAfter(5000);
            try { backend.Dispose(); } catch (Exception ex) { LogCrash(ex); }
        }
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Shutdown(); // la radio non deve restare in trasmissione

        using var server = new Server(backend, ResDir);
        backend.PickFile = _ => MacShell.PickFile("Scegli la copia di sicurezza di DxStation");
        backend.PickWav = () => MacShell.PickFile("Scegli un file WAV");
        backend.PickFolder = MacShell.PickFolder;
        backend.Restart = () =>
        {
            Shutdown();
            var self = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            self.ArgumentList.Add("--restart"); System.Diagnostics.Process.Start(self);
            Environment.Exit(0);
        };
        backend.InstallUpdate = zip =>
        {
            if (MacUpdate.WhyNot(app) is { } why) throw new Exception(why);
            MacUpdate.Start(zip, app!, Path.Combine(DataDir, "logs"));
            Shutdown(); single?.Dispose(); Environment.Exit(0); // lo script aspetta che l'app si chiuda, poi la sostituisce e la riapre
        };
        backend.Event += (name, data) => { if (name == "alert") Alert(data); };

        // solo per le prove: motore e interfaccia senza finestra
        if (Environment.GetEnvironmentVariable("DXSTATION_HEADLESS") == "1") { Console.WriteLine(server.Url); Thread.Sleep(Timeout.Infinite); }

        var window = new PhotinoWindow()
            .SetTitle("DxStation")
            .SetUseOsDefaultSize(false).SetSize(1360, 880).SetMinSize(1000, 640).Center()
            .SetContextMenuEnabled(false).SetDevToolsEnabled(false)
            .RegisterWindowClosingHandler((_, _) => { backend.PanicStop(); return false; });
        window.Load(new Uri(server.Url));
        if (Environment.GetEnvironmentVariable("DXSTATION_OFFLINE") != "1") backend.StartOnline();
        window.WaitForClose();
        Shutdown();
        single.Dispose();
        return 0;
    }

    private static void Alert(object? data)
    {
        try
        {
            var a = JsonSerializer.SerializeToElement(data, Backend.Json);
            string S(string k) => a.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            MacShell.Notify(S("title"), S("text"));
            if (!a.GetProperty("sound").GetBoolean()) return;
            int kind = a.GetProperty("kind").GetInt32();
            if (kind == 2) { MacShell.PlayFile("/System/Library/Sounds/Sosumi.aiff"); return; }
            var file = S("file");
            if (kind != 3 || !File.Exists(file))
            {
                file = Path.Combine(Path.GetTempPath(), $"dxstation-avviso-{kind}.wav");
                File.WriteAllBytes(file, kind == 1 ? Core.Dx.AlertSounds.Chime() : Core.Dx.AlertSounds.Morse());
            }
            MacShell.PlayFile(file);
        }
        catch (Exception ex) { LogCrash(ex); }
    }

    private static void LogCrash(Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.Combine(DataDir, "logs"));
            File.AppendAllText(Path.Combine(DataDir, "logs", "dxstation.log"), $"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z ERRORE: {ex}\n");
        }
        catch { }
    }
}
