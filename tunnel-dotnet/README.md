# Tunnel dang UID bang .NET Core (.NET 8)

Tu build 1 dich vu giong localtunnel, khong dung frp, chi dung .NET 8 + WebSocket.

```
Internet
  https://<uid>-tunnel.siuteam.com
        |
   VPS 165.99.16.120
   TunnelServer (.NET 8, port 8080)  <- IIS reverse proxy *.siuteam.com:80 -> 127.0.0.1:8080
        |
   TunnelClient (.NET 8, WebSocket ws://vps:8080/__tunnel/register)
        |
   localhost:3000 (app can show)
```

## Da test chay that tren VM nay (2026-12-03)

- `dotnet --version` 8.0.134, `dotnet build -c Release` thanh cong, 0 warning, 0 error.
- Client dang ky OK, server log `Tunnel registered`.
- Qua tunnel: GET `/?uid=testdotnet1` -> **200** dung trang Node test port 3000;
  POST -> **200**; 2 UID cung luc (`testdotnet1`, `khachb99`) deu 200; UID la -> **404**.
  Host header `testdotnet1-tunnel.siuteam.com` cung **200**.
- Build win-x64 self-contained: `publish/win-x64/server/TunnelServer.exe` (92 MB),
  `publish/win-x64/client/TunnelClient.exe` (65 MB), khong can cai .NET Runtime tren VPS/client.

## Kien truc

| Phan | Lam gi |
|---|---|
| `src/TunnelServer` | ASP.NET Core, nghe `http://*:8080`. (1) `GET /__tunnel/register` upgrade WebSocket, client gui `{type:"register", uid}` (khong can token nua, 2026-12-03); (2) moi request khac, lay UID tu Host header (`<uid>-tunnel.siuteam.com`), forward qua WebSocket toi client do, cho response roi tra ve browser. Timeout 30 giay / request. |
| `src/TunnelClient` | Console app, noi WebSocket toi server, nhan `{type:"request", id, method, path, headers, bodyBase64}`, goi `HttpClient` toi `localhost:<port>`, gui lai `{type:"response", id, status, headers, bodyBase64}`. |
| Protocol | JSON qua WebSocket text frame, body base64. Khong can thu vien ngoai, chi dung thu vien co san cua .NET 8. |

Gioi han: **chi tunnel HTTP**, khong tunnel TCP tho (SSH, database...). Muon tunnel TCP
thi can them 1 lop TCP multiplexing, hoac dung frp o goi `tunnel-uid-vps.zip` truoc do.

## 2 loi da sua (2026-12-03, de lai de khoi mat cong tim lai)

1. **Server chi nghe IPv4 (`http://0.0.0.0:8080`) + client .NET mo socket IPv6-map.**
   ClientWebSocket phan giai `127.0.0.1` thanh `::ffff:127.0.0.1` (AF_INET6);
   stack mang VM nay RST ngay ket noi dang do. Chung minh bang socket thu:
   IPv4 -> `101 Switching Protocols`, `::1` -> 101, `::ffff:127.0.0.1` -> RST
   (ca khi server da nghe dual-stack). Khac phuc:
   - Server: `UseUrls("http://*:8080")` (dual-stack).
   - Client: `AppContext.SetSwitch("System.Net.DisableIPv6", true)` o dau `Program.cs`.
     Tren may Windows cua anh thuong khong bi, nhung giu lai cung vo hai.
2. **Proxy egress cua VM.** ClientWebSocket/HttpClient mac dinh an theo `HTTP_PROXY`,
   ke ca voi localhost. Khac phuc: client dat `ws.Options.Proxy = new WebProxy()`
   va `HttpClient(new HttpClientHandler { UseProxy = false })`.
   (Khong phai loi WebSocket upgrade — server tra 101 binh thuong khi test bang socket tay.)

## Chay thu tren may local

```bash
# Terminal 1 - server (can 1 app local o port 3000 dang chay)

# Terminal 2 - client, tu sinh UID neu khong truyen --uid
dotnet run --project src/TunnelClient -- --server ws://tunnel.siuteam.com --uid a1b2c3d4 --port 3000
# -> Tunnel: https://a1b2c3d4-tunnel.siuteam.com  ->  localhost:3000

# Terminal 3 - test
curl -H "Host: a1b2c3d4-tunnel.siuteam.com" http://127.0.0.1:8080/
```

## Cai tren VPS (Windows, 165.99.16.120)

Ban publish san trong `publish/win-x64/` la **self-contained**, khong can cai .NET Runtime.

1. Copy thu muc `publish/win-x64/server/` len VPS, vi du `C:\tunnel\dotnet\`, kem file `deploy-vps.ps1`.
2. Mo PowerShell **Admin**, chay:
   ```powershell
   .\deploy-vps.ps1
   ```
   Script se: xoa bien moi truong `TUNNEL_TOKEN` cu (neu co), mo firewall 8080,
   tao Scheduled Task `TunnelDotnetServer` tu chay khi khoi dong. Khong con token nua.
3. DNS: `*.siuteam.com  A  165.99.16.120`
4. IIS: deploy TunnelServer len IIS, map domain `tunnel.siuteam.com`, them binding
   `*.siuteam.com` cho site tunnel (xem fix-iis-tunnel.ps1), bat WebSocket Protocol.
   Client noi qua `ws://tunnel.siuteam.com` (hoac `wss://tunnel.siuteam.com`).
5. HTTPS: neu `siuteam.com` qua Cloudflare (nhu `music.siuteam.com`, `video.siuteam.com`),
   bat proxy Cloudflare cho `*.siuteam.com` la co HTTPS luon.

## Dung tren may client

```powershell
.\TunnelClient.exe --server ws://tunnel.siuteam.com --uid khach-a-01 --port 3000
# https://khach-a-01-tunnel.siuteam.com  ->  localhost:3000
```

Khong truyen `--uid` thi tu sinh UID 8 ky tu. Nhieu app cung luc: mo moi app 1 cua so,
moi cai 1 UID + 1 port khac nhau.

## Build lai tu source

```bash
dotnet build -c Release
dotnet publish src/TunnelServer/TunnelServer.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish/win-x64/server
dotnet publish src/TunnelClient/TunnelClient.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish/win-x64/client
```
