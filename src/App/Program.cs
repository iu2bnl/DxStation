using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using DxStation.Core;

namespace DxStation.App;

public static class Program
{
    // Cartella dei dati: %APPDATA%\DxStation, oppure quella indicata nella variabile d'ambiente DXSTATION_DATA
    public static readonly string DataDir =
        Environment.GetEnvironmentVariable("DXSTATION_DATA") is { Length: > 0 } custom
            ? Path.GetFullPath(custom)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DxStation");

    internal static Backend? Backend;

    internal static bool Minimized;

    [STAThread]
    public static void Main(string[] args)
    {
        Minimized = args.Contains("--minimized");
        using var mutex = new Mutex(true, "DxStation.SingleInstance", out bool first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "DxStation.Show");
        if (!first && args.Contains("--restart"))
        {
            // riavvio dopo un ripristino: si aspetta che la copia di prima finisca di chiudersi
            try { first = mutex.WaitOne(TimeSpan.FromSeconds(60)); } catch (AbandonedMutexException) { first = true; }
        }
        if (!first) { if (!Minimized) show.Set(); return; } // è già aperto, magari vicino all'orologio: si mostra quello
        var english = !System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("it");
        if (Mutex.TryOpenExisting("MyDxLog.SingleInstance", out var old))
        {
            old.Dispose();
            MessageBox.Show(english ? "MyDxLog is still open. Close it, then start DxStation again." : "MyDxLog è ancora aperto. Chiudilo e avvia di nuovo DxStation.", "DxStation", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try { Migration.FromMyDxLog(Path.Combine(Path.GetDirectoryName(DataDir)!, "MyDxLog"), DataDir); }
        catch (Exception ex)
        {
            LogCrash(ex);
            MessageBox.Show((english ? "The MyDxLog data could not be copied, so DxStation will not start with an empty log:\n\n" : "Non riesco a copiare i dati di MyDxLog, quindi DxStation non parte con un log vuoto:\n\n") + ex.Message, "DxStation", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, e) =>
        {
            LogCrash(e.Exception);
            MessageBox.Show("Si è verificato un errore imprevisto:\n\n" + e.Exception.Message +
                            "\n\nI dettagli sono nel file di log.", "DxStation", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { LogCrash(e.ExceptionObject as Exception); Backend?.PanicStop(); };
        app.SessionEnding += (_, _) => Backend?.PanicStop(); // spegnimento di Windows: la radio non deve restare in trasmissione
        var window = new MainWindow();
        var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => window.Dispatcher.BeginInvoke(window.Reveal), null, -1, false);
        app.Run(window); wait.Unregister(null);
    }

    public static void LogCrash(Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.Combine(DataDir, "logs"));
            File.AppendAllText(Path.Combine(DataDir, "logs", "dxstation.log"), $"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z ERRORE: {ex}\r\n");
        }
        catch { }
    }
}

public sealed class MainWindow : Window
{
    private readonly WebView2 _web = new();
    private Backend? _backend;
    private readonly System.Windows.Forms.NotifyIcon _tray = new() { Text = "DxStation" };
    private bool _exit; private System.Media.SoundPlayer? _player;
    private readonly string _placementFile = Path.Combine(Program.DataDir, "window.json");

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public MainWindow()
    {
        Title = "DxStation";
        Width = 1360; Height = 880; MinWidth = 1000; MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x0d, 0x11, 0x17));
        _web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x0d, 0x11, 0x17);
        Content = _web;
        RestorePlacement();
        if (Program.Minimized) { _startMax = WindowState == WindowState.Maximized; WindowState = WindowState.Minimized; ShowInTaskbar = false; ShowActivated = false; }
        SetupTray();
        SourceInitialized += (_, _) =>
        {
            int dark = 1; // barra del titolo scura
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int));
        };
        Loaded += async (_, _) => await Init();
        Closing += (_, e) =>
        {
            if (!_exit && _backend?.SettingOn("win.tray") == true)
            {
                // resta vicino all'orologio per gli avvisi: nessuna trasmissione con la finestra nascosta
                e.Cancel = true; _backend.PanicStop(); SavePlacement(); Hide(); return;
            }
            _tray.Visible = false; _backend?.ForceExitAfter(5000); SavePlacement();
        };
        Closed += (_, _) => { _tray.Dispose(); try { _backend?.Dispose(); } catch { } };
    }

    private bool _startMax;
    private static bool English => !System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("it");

    private void SetupTray()
    {
        try { _tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { _tray.Icon = System.Drawing.SystemIcons.Application; }
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add(English ? "Open DxStation" : "Apri DxStation", null, (_, _) => Reveal()); menu.Items.Add(English ? "Exit" : "Esci", null, (_, _) => { _exit = true; Close(); });
        _tray.ContextMenuStrip = menu; _tray.DoubleClick += (_, _) => Reveal(); _tray.Visible = true;
        _tray.BalloonTipClicked += (_, _) => { Reveal(); Post("dx.open", null); };
    }

    /// <summary>Riporta la finestra in primo piano, anche da vicino all'orologio.</summary>
    public void Reveal()
    {
        ShowInTaskbar = true; Show(); if (WindowState == WindowState.Minimized) WindowState = _startMax ? WindowState.Maximized : WindowState.Normal;
        Activate(); Topmost = true; Topmost = false;
    }

    private void Post(string name, object? data) { var json = Backend.EventJson(name, data); Dispatcher.BeginInvoke(() => { try { _web.CoreWebView2?.PostWebMessageAsJson(json); } catch { } }); }

    /// <summary>Avviso di Windows e suono scelto nelle impostazioni.</summary>
    private void Alert(object? data)
    {
        var a = System.Text.Json.JsonSerializer.SerializeToElement(data, Backend.Json); string S(string k) => a.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        _tray.ShowBalloonTip(10000, S("title"), S("text"), System.Windows.Forms.ToolTipIcon.Info);
        if (!a.GetProperty("sound").GetBoolean()) return;
        try
        {
            int kind = a.GetProperty("kind").GetInt32();
            if (kind == 2) { System.Media.SystemSounds.Exclamation.Play(); return; }
            _player?.Dispose(); _player = kind == 3 && File.Exists(S("file")) ? new(S("file")) : new(new MemoryStream(kind == 1 ? Core.Dx.AlertSounds.Chime() : Core.Dx.AlertSounds.Morse()));
            _player.Play();
        }
        catch (Exception ex) { Program.LogCrash(ex); }
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private void Hooks(Backend b)
    {
        b.PickWav = () => Dispatcher.Invoke(() => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "WAV|*.wav" }; return d.ShowDialog(this) == true ? d.FileName : null; });
        b.AutostartGet = () => { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("DxStation") != null; };
        b.AutostartSet = on => { using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey); if (on) k.SetValue("DxStation", $"\"{Environment.ProcessPath}\" --minimized"); else k.DeleteValue("DxStation", false); };
        b.PickFile = filter => Dispatcher.Invoke(() => { var d = new Microsoft.Win32.OpenFileDialog { Filter = filter }; return d.ShowDialog(this) == true ? d.FileName : null; });
        b.PickFolder = () => Dispatcher.Invoke(() => { var d = new Microsoft.Win32.OpenFolderDialog(); return d.ShowDialog(this) == true ? d.FolderName : null; });
        b.Restart = () => Dispatcher.BeginInvoke(() =>
        {
            try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--restart") { UseShellExecute = false }); _exit = true; Close(); }
            catch (Exception ex) { Post("toast", new { kind = "error", text = "Riavvio non riuscito: chiudi e riapri DxStation. " + ex.Message }); }
        });
        b.InstallUpdate = file => Dispatcher.BeginInvoke(() =>
        {
            try { Process.Start(new ProcessStartInfo(file, "/SILENT /AUTOUPDATE=1") { UseShellExecute = true }); _exit = true; Close(); }
            catch (Exception ex) { Post("toast", new { kind = "error", text = "Aggiornamento non avviato: " + ex.Message }); } // per esempio: permesso negato
        });
    }

    private async Task Init()
    {
        try
        {
            Directory.CreateDirectory(Program.DataDir);
            var baseDir = AppContext.BaseDirectory;
            _backend = Program.Backend = new Backend(Program.DataDir, baseDir); Hooks(_backend);
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Program.DataDir, "WebView2"));
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = true;
            core.SetVirtualHostNameToFolderMapping("app.dxstation", Path.Combine(baseDir, "wwwroot"), CoreWebView2HostResourceAccessKind.Allow);

            // La pagina Radio può mostrare il video di un acquisitore HDMI/USB: solo le nostre pagine, solo il video
            core.PermissionRequested += (_, e) =>
            {
                e.State = e.PermissionKind == CoreWebView2PermissionKind.Camera && e.Uri.StartsWith("https://app.dxstation/", StringComparison.OrdinalIgnoreCase) ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                e.Handled = true;
            };

            core.WebMessageReceived += async (_, e) =>
            {
                var backend = _backend;
                if (backend == null) return;
                var request = e.WebMessageAsJson;
                var response = await Task.Run(() => backend.HandleJson(request));
                try { core.PostWebMessageAsJson(response); } catch { }
            };
            _backend.Event += (name, data) =>
            {
                if (name == "window.restore") { Dispatcher.BeginInvoke(Reveal); return; }
                if (name == "alert") Dispatcher.BeginInvoke(() => Alert(data));
                var json = Backend.EventJson(name, data);
                Dispatcher.BeginInvoke(() => { try { core.PostWebMessageAsJson(json); } catch { } });
            };
            // I collegamenti esterni si aprono nel browser predefinito, mai dentro l'app
            core.NewWindowRequested += (_, e) => { e.Handled = true; OpenExternal(e.Uri); };
            core.NavigationStarting += (_, e) =>
            {
                if (e.Uri.StartsWith("https://app.dxstation/", StringComparison.OrdinalIgnoreCase) || e.Uri.StartsWith("blob:") || e.Uri.StartsWith("data:")) return;
                e.Cancel = true; OpenExternal(e.Uri);
            };
            // le mappe sono in cornici: anche da lì i collegamenti si aprono nel browser
            // eccezione: la pagina Livestream mostra in una cornice il livestream di Club Log
            core.FrameNavigationStarting += (_, e) => { if (e.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !e.Uri.StartsWith("https://app.dxstation/", StringComparison.OrdinalIgnoreCase) && !Backend.LivestreamFrameOk(e.Uri)) { e.Cancel = true; OpenExternal(e.Uri); } };
            core.Navigate("https://app.dxstation/index.html");
            if (Program.Minimized && WindowState == WindowState.Minimized) Hide();
            if (Environment.GetEnvironmentVariable("DXSTATION_OFFLINE") != "1") _backend.StartOnline();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show("Per funzionare DxStation ha bisogno di Microsoft Edge WebView2 Runtime, che su questo PC non è installato.\n\n" +
                            "Scaricalo gratuitamente da:\nhttps://developer.microsoft.com/microsoft-edge/webview2/", "DxStation", MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
        }
        catch (Exception ex)
        {
            Program.LogCrash(ex);
            MessageBox.Show("DxStation non riesce ad avviarsi:\n\n" + ex.Message, "DxStation", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    private static void OpenExternal(string uri)
    {
        if (!uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
    }

    private sealed record Placement(double Left, double Top, double Width, double Height, bool Maximized);

    private void RestorePlacement()
    {
        try
        {
            if (!File.Exists(_placementFile)) return;
            var p = JsonSerializer.Deserialize<Placement>(File.ReadAllText(_placementFile));
            if (p == null || p.Width < 600 || p.Height < 400) return;
            // solo se la finestra resta visibile sullo schermo virtuale
            if (p.Left + 100 > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth || p.Left + p.Width < SystemParameters.VirtualScreenLeft + 100 ||
                p.Top + 50 > SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight || p.Top < SystemParameters.VirtualScreenTop - 10) return;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = p.Left; Top = p.Top; Width = p.Width; Height = p.Height;
            if (p.Maximized) WindowState = WindowState.Maximized;
        }
        catch { }
    }

    private void SavePlacement()
    {
        try
        {
            var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            Directory.CreateDirectory(Program.DataDir);
            File.WriteAllText(_placementFile, JsonSerializer.Serialize(new Placement(r.Left, r.Top, r.Width, r.Height, WindowState == WindowState.Maximized)));
        }
        catch { }
    }
}
