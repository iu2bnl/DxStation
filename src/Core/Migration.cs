using Microsoft.Data.Sqlite;

namespace DxStation.Core;

/// <summary>DxStation è il nuovo nome di MyDxLog: al primo avvio ne copia i dati, lasciando gli originali dove sono.</summary>
public static class Migration
{
    /// <summary>Vero se ha copiato qualcosa. Non fa nulla se DxStation ha già un suo log o se MyDxLog non è mai stato usato.</summary>
    public static bool FromMyDxLog(string oldDir, string newDir)
    {
        string from = Path.Combine(oldDir, "mydxlog.db"), to = Path.Combine(newDir, "dxstation.db"), part = to + ".part";
        if (File.Exists(to) || !File.Exists(from)) return false;
        Directory.CreateDirectory(newDir); if (File.Exists(part)) File.Delete(part);
        using (var a = new SqliteConnection($"Data Source={from};Mode=ReadOnly;Pooling=False"))
        using (var b = new SqliteConnection($"Data Source={part};Pooling=False"))
        {
            a.Open(); b.Open(); a.BackupDatabase(b); // copia coerente, compreso ciò che è ancora nel giornale
            using var c = b.CreateCommand(); c.CommandText = "PRAGMA journal_mode=DELETE; UPDATE qso SET source='dxstation' WHERE source='mydxlog';"; c.ExecuteNonQuery();
            c.CommandText = "PRAGMA integrity_check"; if (c.ExecuteScalar() as string != "ok") throw new IOException("la copia del log non è integra");
        }
        foreach (var f in new[] { "cty.csv", "window.json" }) if (File.Exists(Path.Combine(oldDir, f))) File.Copy(Path.Combine(oldDir, f), Path.Combine(newDir, f), true);
        File.Move(part, to); return true; // per ultimo: se qualcosa si interrompe, al prossimo avvio si ricomincia
    }
}
