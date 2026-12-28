using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using DxStation.Core;

namespace DxStation.Mac;

/// <summary>
/// Collega l'interfaccia al motore su 127.0.0.1. Risponde solo a chi ha la chiave casuale di questo avvio,
/// così né un altro programma né una pagina web aperta nel browser possono comandare la radio.
/// </summary>
public sealed class Server : IDisposable
{
    private readonly Backend _backend;
    private readonly string _www;
    private readonly string _key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    private readonly HttpListener _http = new();
    private readonly List<HttpListenerResponse> _clients = new();
    private readonly int _port;

    public string Url => $"http://127.0.0.1:{_port}/?k={_key}";

    private static readonly Dictionary<string, string> Mime = new()
    {
        [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".css"] = "text/css; charset=utf-8",
        [".svg"] = "image/svg+xml", [".png"] = "image/png", [".json"] = "application/json", [".geojson"] = "application/json", [".ico"] = "image/x-icon",
    };

    // modifiche all'interfaccia che servono solo su Mac, senza toccare i file condivisi con Windows
    private const string Script = "<script src=\"/mac.js\"></script>";

    private readonly string _res;

    public Server(Backend backend, string resources)
    {
        _backend = backend; _res = resources; _www = Path.GetFullPath(Path.Combine(resources, "wwwroot")) + Path.DirectorySeparatorChar;
        var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start(); _port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        _http.Prefixes.Add($"http://127.0.0.1:{_port}/");
        _http.Start();
        backend.Event += (name, data) => Send(Backend.EventJson(name, data));
        _ = Task.Run(Accept);
    }

    private void Send(string json)
    {
        var bytes = Encoding.UTF8.GetBytes("data: " + json + "\n\n");
        lock (_clients)
            foreach (var c in _clients.ToList())
                try { c.OutputStream.Write(bytes); c.OutputStream.Flush(); } catch { _clients.Remove(c); }
    }

    private async Task Accept()
    {
        while (_http.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _http.GetContextAsync(); } catch { return; }
            _ = Task.Run(() => Handle(ctx));
        }
    }

    private async Task Handle(HttpListenerContext ctx)
    {
        var rq = ctx.Request; var rs = ctx.Response;
        try
        {
            var path = rq.Url!.AbsolutePath;
            if (path == "/" && rq.QueryString["k"] == _key)
            {
                rs.Headers.Add("Set-Cookie", $"dx{_port}={_key}; Path=/; HttpOnly; SameSite=Strict");
            }
            else if (rq.Cookies[$"dx{_port}"]?.Value != _key) { rs.StatusCode = 403; rs.Close(); return; }

            if (path is "/api" or "/open")
            {
                if (rq.HttpMethod != "POST" || (rq.Headers["Origin"] is { } origin && origin != $"http://127.0.0.1:{_port}")) { rs.StatusCode = 403; rs.Close(); return; }
                using var sr = new StreamReader(rq.InputStream, Encoding.UTF8);
                var body = await sr.ReadToEndAsync();
                if (path == "/open") { MacShell.OpenUrl(body); rs.StatusCode = 204; rs.Close(); return; }
                rs.ContentType = "application/json";
                await rs.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(await _backend.HandleJson(body)));
            }
            else if (path == "/events")
            {
                rs.ContentType = "text/event-stream"; rs.Headers["Cache-Control"] = "no-cache"; rs.SendChunked = true;
                var hello = Encoding.UTF8.GetBytes(": ok\n\n");
                rs.OutputStream.Write(hello); rs.OutputStream.Flush();
                lock (_clients) _clients.Add(rs);
                return;
            }
            else if (path == "/mac.js")
            {
                rs.ContentType = Mime[".js"];
                await rs.OutputStream.WriteAsync(File.ReadAllBytes(Path.Combine(_res, "mac.js")));
            }
            else
            {
                var file = Path.GetFullPath(Path.Combine(_www, path == "/" ? "index.html" : Uri.UnescapeDataString(path).TrimStart('/')));
                if (!file.StartsWith(_www, StringComparison.Ordinal) || !File.Exists(file)) { rs.StatusCode = 404; rs.Close(); return; }
                var ext = Path.GetExtension(file).ToLowerInvariant();
                rs.ContentType = Mime.GetValueOrDefault(ext, "application/octet-stream");
                rs.Headers["Cache-Control"] = "no-store"; // dopo un aggiornamento non devono restare file vecchi
                var bytes = await File.ReadAllBytesAsync(file);
                if (ext == ".html") bytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("</head>", Script + "</head>"));
                await rs.OutputStream.WriteAsync(bytes);
            }
            rs.Close();
        }
        catch { try { rs.Abort(); } catch { } }
    }

    public void Dispose() { try { _http.Close(); } catch { } }
}
