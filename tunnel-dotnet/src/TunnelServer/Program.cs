// TunnelServer - .NET 8, HTTP-only tunnel dang UID
// URL cong khai: https://<uid>-tunnel.siuteam.com  (qua IIS reverse proxy / Cloudflare)
//   VD: UID a1b2c3d4 -> https://a1b2c3d4-tunnel.siuteam.com
//   -> thay frp bang app nay, khong can frp nua.
// Cach chay: dotnet run --project src/TunnelServer
//   mac dinh nghe 0.0.0.0:8080, token lay tu bien moi truong TUNNEL_TOKEN (mac dinh "change-me")
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
// FIX 2026-12-03: "http://0.0.0.0:8080" chi nghe IPv4. Client .NET ket noi toi
// 127.0.0.1 bang AF_INET6 dia chi map ::ffff:127.0.0.1 -> Kestrel RST ngay sau
// khi nhan request (da chung minh bang socket thu: IPv4 thi 101, IPv6-map thi RST).
// "http://*:8080" nghe dual-stack (IPv6Any + IPv4) nen ca 2 dang deu vao.
builder.WebHost.UseUrls("http://*:8080");
var app = builder.Build();
app.UseWebSockets();

// FIX 2026-12-03: bo token — Siu muon client chay khong can token.
// Truoc day server doi token khop TUNNEL_TOKEN (mac dinh "change-me").
// Gio dang ky chi can UID, khong kiem tra token nua (client cu van gui token
// thi server cu bo qua). LUU Y: ai cung co the dang ky bat ky UID nao, ke ca UID
// cua nguoi khac — dung UID kho doan / rieng tu, dung dung UID de doan nhu "test",
// "admin", "a1b2c3d4" cho app quan trong.
var clients = new ConcurrentDictionary<string, ClientConn>(StringComparer.OrdinalIgnoreCase);
var jsonOpt = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

app.Logger.LogInformation("TunnelServer listening on :8080, URL dang https://<uid>-tunnel.siuteam.com");

// 1) Client dang ky tunnel qua WebSocket: ws://server:8080/__tunnel/register
app.Map("/__tunnel/register", async (HttpContext ctx) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
    using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
    var conn = new ClientConn(ws);
    string? uid = null;
    try
    {
        while (ws.State == WebSocketState.Open)
        {
            var msg = await ReceiveTextAsync(ws);
            if (msg is null) break;
            using var doc = JsonDocument.Parse(msg);
            var root = doc.RootElement;
            var type = root.GetProperty("type").GetString();
            if (type == "register")
            {
                // Khong kiem tra token nua — chi can UID.
                uid = root.GetProperty("uid").GetString()!;
                clients[uid] = conn;
                app.Logger.LogInformation("Tunnel registered: {Uid} -> https://{Uid}-tunnel.siuteam.com", uid, uid);
                await SendTextAsync(ws, $"{{\"type\":\"registered\",\"uid\":\"{uid}\",\"url\":\"https://{uid}-tunnel.siuteam.com\"}}");
            }
            else if (type == "response")
            {
                var id = root.GetProperty("id").GetString()!;
                if (conn.Pending.TryRemove(id, out var tcs))
                    tcs.TrySetResult(msg);
            }
        }
    }
    catch (Exception ex) { app.Logger.LogWarning(ex, "Tunnel {Uid} disconnected", uid); }
    finally
    {
        if (uid is not null) clients.TryRemove(KeyValuePair.Create(uid, conn));
    }
});

// 2) Request cong khai: Host = <uid>-tunnel.siuteam.com -> forward ve client do
app.Map("{**catchAll}", async (HttpContext ctx) =>
{
    var host = ctx.Request.Host.Host; // a1b2c3d4-tunnel.siuteam.com
    var isBaseHost = host.Equals("tunnel.siuteam.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("siuteam.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("www.siuteam.com", StringComparison.OrdinalIgnoreCase) ||
        host is "localhost" or "127.0.0.1";
    // UID tu query (?uid=) duoc uu tien khi host la base host — chi khi co ?uid=
    // thi moi xu ly nhu tunnel, khong co thi moi tra trang gioi thieu (xem duoi).
    var queryUid = ctx.Request.Query.TryGetValue("uid", out var qq) && !string.IsNullOrWhiteSpace(qq) ? qq.ToString() : null;
    // FIX 2026-12-03: tunnel.siuteam.com (khong co UID) khong phai la 1 tunnel.
    // Truoc day no bi hieu UID="tunnel" roi bao loi "tunnel-tunnel.siuteam.com" rat kho hieu.
    // Gio tra trang gioi thieu thay vi 404 — NHUNG chi khi khong co ?uid=.
    if (isBaseHost && queryUid is null)
    {
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "text/html; charset=utf-8";
        await ctx.Response.WriteAsync("""
            <!doctype html><html lang="vi"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>SiuTeam Tunnel</title></head><body style="font-family:sans-serif;max-width:640px;margin:40px auto;padding:0 16px;line-height:1.6">
            <h1>SiuTeam Tunnel</h1>
            <p>Day la may chu tunnel, khong phai 1 app. Muon mo app cua ban ra internet, chay TunnelClient tren may do roi mo dia chi dang:</p>
            <p><code>https://&lt;uid&gt;-tunnel.siuteam.com</code></p>
            <p>Vi du: <code>https://a1b2c3d4-tunnel.siuteam.com</code></p>
            <p>Chay client:</p>
            <pre style="background:#f4f4f4;padding:12px;overflow:auto">TunnelClient.exe --server ws://tunnel.siuteam.com --uid a1b2c3d4 --port 3000</pre>
            <p>Neu thay <b>"Tunnel not found or offline"</b> nghia la client co UID do chua chay, hoac da tat.</p>
            </body></html>
            """);
        return;
    }
    var first = host.Split('.')[0];
    var uid = first.EndsWith("-tunnel", StringComparison.OrdinalIgnoreCase) ? first[..^7] : first;
    // FIX 2026-12-03: Siu deploy TunnelServer tren IIS, map domain tunnel.siuteam.com,
    // KHONG chay localhost:8080. Khi request toi qua site Blog (ARR rewrite) hoac qua
    // chinh site tunnel voi ?uid=, host la tunnel.siuteam.com / 127.0.0.1 chu khong
    // phai <uid>-tunnel... nen phai lay UID tu query trong cac truong hop do.
    if (isBaseHost && queryUid is not null)
        uid = queryUid;
    if (string.IsNullOrWhiteSpace(uid) || !clients.TryGetValue(uid, out var conn) || conn.Socket.State != WebSocketState.Open)
    {
        ctx.Response.StatusCode = 404;
        // Bao dung dia chi tunnel nguoi dung muon mo: neu UID lay tu ?uid= thi
        // hien <uid>-tunnel.siuteam.com, neu lay tu Host thi hien dung Host do.
        var shown = queryUid is not null ? $"{queryUid}-tunnel.siuteam.com" : host;
        await ctx.Response.WriteAsync($"Tunnel not found or offline: {shown}");
        return;
    }

    var id = Guid.NewGuid().ToString("N")[..12];
    var headers = new Dictionary<string, string>();
    foreach (var h in ctx.Request.Headers)
        if (!h.Key.Equals("Host", StringComparison.OrdinalIgnoreCase))
            headers[h.Key] = string.Join(",", h.Value.ToArray()!);

    string bodyB64 = "";
    using (var ms = new MemoryStream())
    {
        await ctx.Request.Body.CopyToAsync(ms);
        if (ms.Length > 0) bodyB64 = Convert.ToBase64String(ms.ToArray());
    }

    // Khi UID lay tu ?uid= (qua IIS rewrite), bo param uid khoi query forward
    // xuong app local de app khong nhan them param la.
    var forwardQuery = ctx.Request.Query.Where(kv => !kv.Key.Equals("uid", StringComparison.OrdinalIgnoreCase))
        .SelectMany(kv => kv.Value.Select(v => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(v ?? "")}"));
    var forwardPath = ctx.Request.Path.Value + (forwardQuery.Any() ? "?" + string.Join("&", forwardQuery) : "");
    var reqMsg = JsonSerializer.Serialize(new
    {
        type = "request", id,
        method = ctx.Request.Method,
        path = forwardPath,
        headers, bodyBase64 = bodyB64
    });

    var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    conn.Pending[id] = tcs;
    try
    {
        await conn.SendAsync(reqMsg);
        var done = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        if (done != tcs.Task) { ctx.Response.StatusCode = 504; await ctx.Response.WriteAsync("Tunnel timeout"); return; }
        using var doc = JsonDocument.Parse(await tcs.Task);
        var root = doc.RootElement;
        ctx.Response.StatusCode = root.GetProperty("status").GetInt32();
        foreach (var h in root.GetProperty("headers").EnumerateObject())
        {
            var name = h.Name;
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)) continue;
            ctx.Response.Headers[name] = h.Value.GetString();
        }
        var respBody = root.GetProperty("bodyBase64").GetString();
        if (!string.IsNullOrEmpty(respBody))
            await ctx.Response.Body.WriteAsync(Convert.FromBase64String(respBody));
    }
    finally { conn.Pending.TryRemove(id, out _); }
});

app.Run();

static async Task<string?> ReceiveTextAsync(WebSocket ws)
{
    var buf = new byte[64 * 1024];
    using var ms = new MemoryStream();
    while (true)
    {
        var r = await ws.ReceiveAsync(buf, CancellationToken.None);
        if (r.MessageType == WebSocketMessageType.Close) return null;
        ms.Write(buf, 0, r.Count);
        if (r.EndOfMessage) break;
    }
    return Encoding.UTF8.GetString(ms.ToArray());
}
static Task SendTextAsync(WebSocket ws, string text)
{
    var bytes = Encoding.UTF8.GetBytes(text);
    return ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
}

sealed class ClientConn(WebSocket socket)
{
    public WebSocket Socket { get; } = socket;
    public ConcurrentDictionary<string, TaskCompletionSource<string>> Pending { get; } = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    public async Task SendAsync(string text)
    {
        await _sendLock.WaitAsync();
        try
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            await Socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
        }
        finally { _sendLock.Release(); }
    }
}
