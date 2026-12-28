using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace DxStation.Core;

/// <summary>
/// Copia di sicurezza completa in un file ZIP: log, impostazioni, password cifrate, registrazioni dei QSO e posizione della finestra.
/// Il ripristino si prepara in una cartella a parte e si applica al riavvio, prima di aprire il log.
/// </summary>
public static class FullBackup
{
    public const string Manifest = "dxstation-backup.json", Prefix = "dxstation_completo_";
    private const string Staging = "restore.new", Ready = "READY";
    private static readonly string[] Dirs = ["rec"];

    public sealed record Info(string File, DateTime Created, long Qsos, string Callsign, string Version, bool WithRec, long Size);

    /// <summary>Crea il file ZIP. copyDb scrive una copia coerente del database nel percorso indicato.</summary>
    public static Info Create(string dataDir, Action<string> copyDb, string zipFile, bool withRec, long qsos, string callsign, string version)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(zipFile)!);
        var tmpDb = Path.Combine(Path.GetTempPath(), "dxstation_copia_" + Guid.NewGuid().ToString("N") + ".db"); var part = zipFile + ".part";
        try
        {
            copyDb(tmpDb); SqliteConnection.ClearAllPools();
            using (var z = ZipFile.Open(part, ZipArchiveMode.Create))
            {
                z.CreateEntryFromFile(tmpDb, "dxstation.db", CompressionLevel.Optimal);
                var win = Path.Combine(dataDir, "window.json"); if (File.Exists(win)) z.CreateEntryFromFile(win, "window.json");
                foreach (var d in Dirs)
                {
                    if (d == "rec" && !withRec) continue; var dir = Path.Combine(dataDir, d); if (!Directory.Exists(dir)) continue;
                    foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                        z.CreateEntryFromFile(f, d + "/" + Path.GetRelativePath(dir, f).Replace('\\', '/'), f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? CompressionLevel.Fastest : CompressionLevel.Optimal);
                }
                var m = z.CreateEntry(Manifest);
                using var w = new StreamWriter(m.Open());
                w.Write(JsonSerializer.Serialize(new { app = "DxStation", version, created = DateTime.UtcNow.ToString("o"), qsos, callsign, withRec }));
            }
            File.Move(part, zipFile, true);
            return Read(zipFile)!;
        }
        finally { try { File.Delete(tmpDb); } catch { } try { File.Delete(part); } catch { } }
    }

    /// <summary>Dati della copia, oppure null se il file non è una copia di DxStation.</summary>
    public static Info? Read(string zipFile)
    {
        try
        {
            using var z = ZipFile.OpenRead(zipFile);
            var m = z.GetEntry(Manifest); if (m == null || z.GetEntry("dxstation.db") == null) return null;
            using var r = new StreamReader(m.Open()); var j = JsonNode.Parse(r.ReadToEnd())!;
            DateTime.TryParse(j["created"]?.ToString(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var at);
            return new Info(zipFile, at.ToUniversalTime(), j["qsos"]?.GetValue<long>() ?? 0, j["callsign"]?.ToString() ?? "", j["version"]?.ToString() ?? "", j["withRec"]?.GetValue<bool>() ?? false, new FileInfo(zipFile).Length);
        }
        catch { return null; }
    }

    /// <summary>Copie trovate in una cartella, la più recente per prima.</summary>
    public static List<Info> List(string dir) =>
        !Directory.Exists(dir) ? [] : Directory.GetFiles(dir, Prefix + "*.zip").Select(Read).OfType<Info>().OrderByDescending(i => i.Created).ToList();

    /// <summary>Tiene solo le ultime copie complete di DxStation in quella cartella.</summary>
    public static void Prune(string dir, int keep)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.GetFiles(dir, Prefix + "*.zip").OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal).Skip(Math.Max(1, keep)))
            try { File.Delete(f); } catch { }
    }

    /// <summary>Estrae la copia in una cartella d'attesa e controlla che il log si apra. Si applica al prossimo avvio.</summary>
    public static Info Stage(string dataDir, string zipFile)
    {
        var info = Read(zipFile) ?? throw new Exception("Il file scelto non è una copia di sicurezza completa di DxStation");
        var st = Path.Combine(dataDir, Staging);
        if (Directory.Exists(st)) Directory.Delete(st, true);
        Directory.CreateDirectory(st);
        try
        {
            using (var z = ZipFile.OpenRead(zipFile))
                foreach (var e in z.Entries)
                {
                    if (e.FullName.EndsWith('/') || e.FullName == Manifest) continue;
                    var to = Path.GetFullPath(Path.Combine(st, e.FullName));
                    if (!to.StartsWith(Path.GetFullPath(st) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new Exception("La copia contiene percorsi non validi");
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!); e.ExtractToFile(to, true);
                }
            var db = Path.Combine(st, "dxstation.db");
            using (var c = new SqliteConnection($"Data Source={db};Mode=ReadOnly;Pooling=False"))
            {
                c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT COUNT(*) FROM qso"; cmd.ExecuteScalar();
            }
            File.WriteAllText(Path.Combine(st, Ready), info.File);
            return info;
        }
        catch (Exception ex)
        {
            try { Directory.Delete(st, true); } catch { }
            throw new Exception(ex is SqliteException ? "Il log nella copia è danneggiato: ripristino annullato" : ex.Message);
        }
    }

    public static bool Pending(string dataDir) => File.Exists(Path.Combine(dataDir, Staging, Ready));

    /// <summary>
    /// Se c'è un ripristino in attesa lo applica: i dati attuali vanno in backup\prima-del-ripristino_…, poi entrano quelli della copia.
    /// Restituisce il messaggio da annotare, oppure null.
    /// </summary>
    public static string? ApplyPending(string dataDir)
    {
        var st = Path.Combine(dataDir, Staging); if (!File.Exists(Path.Combine(st, Ready))) return null;
        var from = File.ReadAllText(Path.Combine(st, Ready));
        var keep = Path.Combine(dataDir, "backup", "prima-del-ripristino_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss")); Directory.CreateDirectory(keep);
        SqliteConnection.ClearAllPools();
        foreach (var n in new[] { "dxstation.db", "dxstation.db-wal", "dxstation.db-shm", "window.json" })
        {
            var f = Path.Combine(dataDir, n); if (File.Exists(f)) File.Move(f, Path.Combine(keep, n), true);
        }
        foreach (var d in Dirs) { var f = Path.Combine(dataDir, d); if (Directory.Exists(f)) Directory.Move(f, Path.Combine(keep, d)); }
        foreach (var f in Directory.GetFiles(st)) if (Path.GetFileName(f) != Ready) File.Move(f, Path.Combine(dataDir, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(st))
        {
            var to = Path.Combine(dataDir, Path.GetFileName(d)); if (Directory.Exists(to)) Directory.Move(to, Path.Combine(keep, Path.GetFileName(d))); // per esempio i vecchi messaggi vocali
            Directory.Move(d, to);
        }
        Directory.Delete(st, true);
        return $"Ripristinata la copia {Path.GetFileName(from)}; i dati di prima sono in {keep}";
    }

    /// <summary>Cartelle sincronizzate con il cloud trovate sul PC: OneDrive, Google Drive, Dropbox.</summary>
    public static List<(string Name, string Path)> CloudDirs()
    {
        var l = new List<(string, string)>(); var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        void Add(string name, string? p) { if (!string.IsNullOrEmpty(p) && Directory.Exists(p) && !l.Any(x => string.Equals(x.Item2, p, StringComparison.OrdinalIgnoreCase))) l.Add((name, p)); }
        Add("OneDrive", Environment.GetEnvironmentVariable("OneDrive")); Add("OneDrive", Environment.GetEnvironmentVariable("OneDriveConsumer")); Add("OneDrive", Environment.GetEnvironmentVariable("OneDriveCommercial"));
        foreach (var n in new[] { "Il mio Drive", "My Drive", "Google Drive" }) Add("Google Drive", Path.Combine(home, n));
        try { foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady)) foreach (var n in new[] { "Il mio Drive", "My Drive" }) Add("Google Drive", Path.Combine(d.RootDirectory.FullName, n)); } catch { }
        Add("Dropbox", Path.Combine(home, "Dropbox"));
        // macOS tiene i cloud in ~/Library/CloudStorage
        var cloud = Path.Combine(home, "Library", "CloudStorage");
        if (OperatingSystem.IsMacOS() && Directory.Exists(cloud))
            foreach (var d in Directory.GetDirectories(cloud))
            {
                var name = Path.GetFileName(d);
                if (name.StartsWith("GoogleDrive")) foreach (var n in new[] { "Il mio Drive", "My Drive" }) Add("Google Drive", Path.Combine(d, n));
                else if (name.StartsWith("OneDrive")) Add("OneDrive", d);
                else if (name.StartsWith("Dropbox")) Add("Dropbox", d);
            }
        return l;
    }
}
