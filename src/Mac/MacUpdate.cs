using System.Diagnostics;

namespace DxStation.Mac;

/// <summary>
/// Aggiornamento della versione per Mac: lo zip scaricato da GitHub (già controllato con l'impronta SHA-256)
/// prende il posto di DxStation.app quando la copia aperta si è chiusa, poi l'app si riapre da sola.
/// </summary>
public static class MacUpdate
{
    /// <summary>La cartella DxStation.app da cui gira il programma, oppure null se non gira da un'app (prove, sviluppo).</summary>
    public static string? AppBundle()
    {
        // .../DxStation.app/Contents/MacOS/
        var macos = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('/');
        var app = Path.GetDirectoryName(Path.GetDirectoryName(macos));
        return app != null && app.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(macos) == "MacOS" ? app : null;
    }

    /// <summary>Perché l'app non si può sostituire da sola, oppure null se si può.</summary>
    public static string? WhyNot(string? app)
    {
        if (app == null) return "questa copia di DxStation non è un'app installata";
        // aperta dai Download senza spostarla: macOS la fa girare da una copia temporanea in sola lettura
        if (app.Contains("/AppTranslocation/")) return "sposta DxStation nella cartella Applicazioni, riaprila e riprova";
        var parent = Path.GetDirectoryName(app)!;
        try
        {
            var probe = Path.Combine(parent, $".dxstation-prova-{Environment.ProcessId}");
            File.WriteAllText(probe, ""); File.Delete(probe);
        }
        catch { return $"non ho il permesso di scrivere in {parent}"; }
        return null;
    }

    // Lo script aspetta che DxStation si chiuda, sostituisce l'app e la riapre. Se qualcosa va storto rimette quella di prima.
    private const string Script = """
        #!/bin/bash
        pid="$1"; zip="$2"; app="$3"; log="$4"
        exec >>"$log" 2>&1
        echo "$(date '+%Y-%m-%d %H:%M:%S') aggiornamento da $zip"
        for i in $(seq 240); do kill -0 "$pid" 2>/dev/null || break; sleep 0.5; done
        new="$(mktemp -d)"
        if ditto -x -k "$zip" "$new" && [ -x "$new/DxStation.app/Contents/MacOS/DxStation" ]; then
          rm -rf "$app.vecchia"
          if mv "$app" "$app.vecchia" && mv "$new/DxStation.app" "$app"; then
            rm -rf "$app.vecchia"; echo "aggiornata"
          else
            [ -d "$app" ] || mv "$app.vecchia" "$app"; echo "sostituzione non riuscita, resta la versione di prima"
          fi
        else
          echo "il file scaricato non contiene DxStation.app, resta la versione di prima"
        fi
        xattr -dr com.apple.quarantine "$app" 2>/dev/null
        rm -rf "$new" "$zip"
        open "$app"
        """;

    /// <summary>Avvia lo script che installa <paramref name="zip"/> in <paramref name="app"/> appena questo processo finisce.</summary>
    public static void Start(string zip, string app, string logDir)
    {
        Directory.CreateDirectory(logDir);
        var script = Path.Combine(Path.GetDirectoryName(zip)!, "installa-aggiornamento.sh");
        // il sorgente può avere gli a capo di Windows: bash vuole solo \n
        File.WriteAllText(script, Script.Replace("\r\n", "\n") + "\n");
        var psi = new ProcessStartInfo("/bin/bash") { UseShellExecute = false };
        foreach (var a in new[] { script, Environment.ProcessId.ToString(), zip, app, Path.Combine(logDir, "aggiornamento.log") }) psi.ArgumentList.Add(a);
        if (Process.Start(psi) == null) throw new Exception("non riesco ad avviare l'installazione");
    }
}
