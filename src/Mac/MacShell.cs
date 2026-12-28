using System.Diagnostics;

namespace DxStation.Mac;

/// <summary>Funzioni del sistema, chiamate con gli strumenti di serie di macOS.</summary>
public static class MacShell
{
    private static string? Run(string tool, bool wait, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardOutput = wait, RedirectStandardError = wait };
            foreach (var a in args) psi.ArgumentList.Add(a);
            var p = Process.Start(psi);
            if (p == null || !wait) return null;
            var text = p.StandardOutput.ReadToEnd(); p.WaitForExit();
            return p.ExitCode == 0 ? text.Trim() : null;
        }
        catch { return null; }
    }

    public static void OpenUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https")) Run("/usr/bin/open", false, u.AbsoluteUri);
    }

    // il testo passa come argomento, mai dentro lo script
    public static void Notify(string title, string text) => Run("/usr/bin/osascript", false,
        "-e", "on run argv", "-e", "display notification (item 2 of argv) with title (item 1 of argv)", "-e", "end run", title, text);

    public static void PlayFile(string path) => Run("/usr/bin/afplay", false, path);

    public static string? PickFile(string prompt) => Run("/usr/bin/osascript", true,
        "-e", "on run argv", "-e", "POSIX path of (choose file with prompt (item 1 of argv))", "-e", "end run", prompt);

    public static string? PickFolder() => Run("/usr/bin/osascript", true, "-e", "POSIX path of (choose folder)");
}
