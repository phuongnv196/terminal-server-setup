// TunnelClient - .NET 8 console
// Cach dung:
//   TunnelClient.exe --server ws://tunnel.siuteam.com --uid a1b2c3d4 --port 3000
//   (khong can token nua; --server mac dinh la ws://tunnel.siuteam.com,
//    dung wss://tunnel.siuteam.com neu muon qua HTTPS/443)
//   Neu khong truyen --uid, tu sinh UID 8 ky tu.
//   URL cong khai se la: https://<uid>-tunnel.siuteam.com
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

// FIX 2026-12-03 (2): .NET phan giai 127.0.0.1 thanh dia chi IPv6-map ::ffff:127.0.0.1
// va mo socket AF_INET6; stack mang cua VM nay RST ngay ket noi dang do (da chung
// minh: socket IPv4 va ::1 thi 101 OK, ::ffff:127.0.0.1 thi RST ca khi server da
// nghe dual-stack). Tat IPv6 trong client de moi ket noi dung IPv4 thuan.
AppContext.SetSwitch("System.Net.DisableIPv6", true);

var argsDict = ParseArgs(args);
// FIX 2026-12-03: mac dinh la ws://tunnel.siuteam.com (qua IIS, khong can IP:8080).
// Dung wss://tunnel.siuteam.com neu muon qua HTTPS/443, hoac ws://127.0.0.1:8080
// khi test local. Token da bo — neu truyen --token thi van gui kem cho tuong thich
// voi server cu, khong truyen thi khong gui.
var server = argsDict.GetValueOrDefault("server", "ws://tunnel.siuteam.com");
var uid = argsDict.GetValueOrDefault("uid", RandomUid());
var localPort = int.Parse(argsDict.GetValueOrDefault("port", "3000"));
var hasToken = argsDict.TryGetValue("token", out var token);

var ws = new ClientWebSocket();
// Gui qua 1 WebSocket tu nhieu Task dong thoi phai khoa, neu khong
// cac frame se xen nhau va hong message. Khai bao som vi SendTextAsync
// da duoc dung ngay o buoc dang ky.
var _sendLock = new SemaphoreSlim(1, 1);
// FIX 2026-12-03: tren VM nay co egress proxy (HTTP_PROXY) ma .NET ClientWebSocket
// mac dinh dung theo, ke ca voi 127.0.0.1 -> proxy RST connection. Tat proxy hoan toan:
// server tunnel va app local deu la ket noi noi bo, khong can proxy.
ws.Options.Proxy = new System.Net.WebProxy();
Console.WriteLine($"Connecting to {server}/__tunnel/register ...");
await ws.ConnectAsync(new Uri($"{server.TrimEnd('/')}/__tunnel/register"), CancellationToken.None);
await SendTextAsync(ws, hasToken
    ? JsonSerializer.Serialize(new { type = "register", uid, token })
    : JsonSerializer.Serialize(new { type = "register", uid }));
Console.WriteLine($"Tunnel: https://{uid}-tunnel.siuteam.com  ->  localhost:{localPort}");
Console.WriteLine("Press Ctrl+C to stop.");

using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
var buf = new byte[64 * 1024];
// FIX 2026-12-03: xu ly request DONG THOI (concurrent), khong doi tuan tu nua.
// Truoc day vong lap doi http.SendAsync tra ve moi doc message tiep theo, nen
// 1 poll GET cua Socket.IO bi giu lau (long-poll) se chan tat ca request khac
// (POST shell:input, /healthz...) sau no — do la ly do terminal phai gui noop
// moi 2s de cat poll, tao ra hang tram request polling nhu anh thay.
// Gio moi request chay tren Task rieng, poll giu 25s cung khong chan input.
while (ws.State == WebSocketState.Open)
{
    var msg = await ReceiveTextAsync(ws);
    if (msg is null) break;
    using var doc = JsonDocument.Parse(msg);
    var root = doc.RootElement;
    var type = root.GetProperty("type").GetString();
    if (type == "registered")
    {
        Console.WriteLine($"Registered: {root.GetProperty("url").GetString()}");
        continue;
    }
    if (type == "error") { Console.WriteLine($"Server error: {root.GetProperty("message").GetString()}"); break; }
    if (type != "request") continue;
    _ = HandleRequestAsync(msg);
}
async Task HandleRequestAsync(string msg)
{
    using var doc = JsonDocument.Parse(msg);
    var root = doc.RootElement;
    var id = root.GetProperty("id").GetString()!;
    var method = root.GetProperty("method").GetString()!;
    var path = root.GetProperty("path").GetString()!;
    try
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), $"http://127.0.0.1:{localPort}{path}");
        foreach (var h in root.GetProperty("headers").EnumerateObject())
        {
            var name = h.Name;
            if (name.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
            req.Headers.TryAddWithoutValidation(name, h.Value.GetString());
        }
        var bodyB64 = root.GetProperty("bodyBase64").GetString();
        if (!string.IsNullOrEmpty(bodyB64))
            req.Content = new ByteArrayContent(Convert.FromBase64String(bodyB64));

        using var resp = await http.SendAsync(req);
        var respHeaders = new Dictionary<string, string>();
        foreach (var h in resp.Headers) respHeaders[h.Key] = string.Join(",", h.Value);
        foreach (var h in resp.Content.Headers) respHeaders[h.Key] = string.Join(",", h.Value);
        var respBody = Convert.ToBase64String(await resp.Content.ReadAsByteArrayAsync());
        await SendTextAsync(ws, JsonSerializer.Serialize(new
        {
            type = "response", id, status = (int)resp.StatusCode,
            headers = respHeaders, bodyBase64 = respBody
        }));
    }
    catch (Exception ex)
    {
        await SendTextAsync(ws, JsonSerializer.Serialize(new
        {
            type = "response", id, status = 502,
            headers = new Dictionary<string, string> { ["Content-Type"] = "text/plain" },
            bodyBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("Local app error: " + ex.Message))
        }));
    }
}

static Dictionary<string, string> ParseArgs(string[] a)
{
    var d = new Dictionary<string, string>();
    for (var i = 0; i + 1 < a.Length; i += 2)
        if (a[i].StartsWith("--")) d[a[i][2..]] = a[i + 1];
    return d;
}
static string RandomUid()
{
    const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
    return new string(Enumerable.Range(0, 8).Select(_ => chars[Random.Shared.Next(chars.Length)]).ToArray());
}
static async Task<string?> ReceiveTextAsync(ClientWebSocket ws)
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
async Task SendTextAsync(ClientWebSocket ws, string text)
{
    var bytes = Encoding.UTF8.GetBytes(text);
    await _sendLock.WaitAsync();
    try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None); }
    finally { _sendLock.Release(); }
}
