using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;

namespace NebulaIsland
{
    // Phone link over the home Wi-Fi: the island runs a tiny web server, the phone opens a page by QR code.
    // Files both ways and a shared clipboard. Every request must carry the secret token from the QR code.
    public partial class IslandWindow
    {
        TcpListener phoneSrv; int phonePort; string phoneIp; volatile string lastPcClip = "";
        readonly List<string> phoneLog = new();
        // What was sent, which way, when. Kept between restarts.
        public class Transfer { public DateTime At { get; set; } public bool ToPhone { get; set; } public string Kind { get; set; } public string Name { get; set; } public long Size { get; set; } public string Path { get; set; } public string Device { get; set; } }
        List<Transfer> transfers; string phoneName = "Телефон";
        static string PcName => "Ноутбук";
        void AddTransfer(bool toPhone, string kind, string name, long size, string path)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                transfers ??= Store.Load("transfers.json", new List<Transfer>());
                transfers.Insert(0, new Transfer { At = DateTime.Now, ToPhone = toPhone, Kind = kind, Name = name, Size = size, Path = path, Device = phoneName });
                if (transfers.Count > 60) transfers.RemoveRange(60, transfers.Count - 60);
                Store.Save("transfers.json", transfers); RenderPhone();
            }));
        }
        static string PhoneModel(string ua)
        {
            if (string.IsNullOrEmpty(ua)) return "Телефон";
            if (ua.Contains("iPhone")) return "iPhone";
            if (ua.Contains("iPad")) return "iPad";
            var m = System.Text.RegularExpressions.Regex.Match(ua, @"Android [\d.]+; (?:[a-z]{2}-[a-z]{2}; )?([^;)]+?)(?: Build|\))");
            if (m.Success) { var n = m.Groups[1].Value.Trim(); if (n.Length > 1 && n != "K") return n.Length > 24 ? n[..24] : n; }
            return ua.Contains("Android") ? "Android" : "Телефон";
        }
        string PhoneUrl => phoneSrv == null ? null : S.PhoneAnywhere ? (tunnelUrl == null ? null : $"{tunnelUrl}/?t={S.PhoneToken}") : phoneIp == null ? null : $"http://{phoneIp}:{phonePort}/?t={S.PhoneToken}";
        static string InboxDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Небула с телефона");

        static string NewToken() { var b = new byte[12]; System.Security.Cryptography.RandomNumberGenerator.Fill(b); return Convert.ToHexString(b).ToLowerInvariant(); }
        static readonly string[] VirtualWords = { "virtual", "hyper-v", "vethernet", "vmware", "virtualbox", "wsl", "tap-", "tap ", "vpn", "wireguard", "tailscale", "zerotier", "hamachi", "radmin", "bluetooth", "docker", "npcap", "loopback" };
        // All addresses a phone in the same Wi-Fi could reach, best first (Wi-Fi, then cable). Virtual adapters are skipped.
        static List<(string ip, string name)> LocalIps()
        {
            var res = new List<(string, string, int)>();
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                    var d = (n.Name + " " + n.Description).ToLowerInvariant();
                    bool virt = VirtualWords.Any(d.Contains);
                    var p = n.GetIPProperties();
                    bool gw = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                    foreach (var u in p.UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        var a = u.Address.ToString(); if (a.StartsWith("169.254") || a.StartsWith("127.")) continue;
                        bool hotspot = a.StartsWith("192.168.137.");
                        int rank = virt && !hotspot ? 9 : n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? (gw ? 0 : 2) : hotspot ? 1 : gw ? 3 : 5;
                        var nm = hotspot ? "Точка доступа ПК" : n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? (virt ? "Виртуальная сеть" : "Кабель") : n.Name;
                        res.Add((a, nm, rank));
                    }
                }
            }
            catch { }
            return res.Where(x => x.Item3 < 9).OrderBy(x => x.Item3).Select(x => (x.Item1, x.Item2)).Distinct().ToList();
        }
        string LocalIp()
        {
            var all = LocalIps();
            if (!string.IsNullOrEmpty(S.PhoneIp) && all.Any(x => x.ip == S.PhoneIp)) return S.PhoneIp;
            return all.FirstOrDefault().ip;
        }

        // ---------- firewall: the most common reason the QR page doesn't open ----------
        void AllowFirewall()
        {
            try
            {
                var exe = Environment.ProcessPath;
                var cmd = "/c netsh advfirewall firewall delete rule name=\"Остров Небула\" & " +
                          "netsh advfirewall firewall add rule name=\"Остров Небула\" dir=in action=allow protocol=TCP localport=47800-47819 profile=any & " +
                          "netsh advfirewall firewall add rule name=\"Остров Небула\" dir=in action=allow protocol=UDP localport=47799 profile=any & " +
                          $"netsh advfirewall firewall add rule name=\"Остров Небула\" dir=in action=allow program=\"{exe}\" profile=any";
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", cmd) { Verb = "runas", UseShellExecute = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden });
                Task.Run(() => { p?.WaitForExit(15000); Dispatcher.BeginInvoke(new Action(() => { S.PhoneFw2 = true; S.Save(); Toast("Доступ открыт. Сканируй код ещё раз"); RenderPhone(); })); });
            }
            catch { Toast("Нужно нажать «Да» в окне Windows"); }
        }

        void StartPhoneServer()
        {
            StopPhoneServer();
            if (!S.PhoneOn) return;
            if (string.IsNullOrEmpty(S.PhoneToken)) { S.PhoneToken = NewToken(); S.Save(); }
            phoneIp = LocalIp();
            for (int port = 47800; port < 47820; port++)
            {
                try { var l = new TcpListener(IPAddress.Any, port); l.Start(); phoneSrv = l; phonePort = port; break; } catch { }
            }
            if (phoneSrv == null) { PhoneStatus("Не удалось открыть порт"); return; }
            var srv = phoneSrv;
            Task.Run(async () =>
            {
                while (srv == phoneSrv)
                {
                    TcpClient c;
                    try { c = await srv.AcceptTcpClientAsync(); } catch { break; }
                    _ = Task.Run(() => Handle(c));
                }
            });
            if (S.PhoneAnywhere) _ = StartTunnel();
            StartDiscovery();
            RenderPhone();
        }
        void StopPhoneServer() { try { phoneSrv?.Stop(); } catch { } phoneSrv = null; StopTunnel(); try { discovery?.Close(); } catch { } discovery = null; }
        void PhoneStatus(string s) { Dispatcher.BeginInvoke(new Action(() => { phoneLog.Insert(0, DateTime.Now.ToString("HH:mm") + "  " + s); if (phoneLog.Count > 8) phoneLog.RemoveAt(8); RenderPhone(); })); }

        // ---------- "anywhere" mode: a free Cloudflare tunnel, so the phone works over LTE too ----------
        string tunnelUrl; System.Diagnostics.Process tunnelProc; bool tunnelStarting;
        static string CloudflaredExe => Path.Combine(Log.Dir, "cloudflared.exe");
        async Task StartTunnel()
        {
            if (tunnelProc != null || tunnelStarting || phoneSrv == null) return;
            tunnelStarting = true; tunnelErr = null;
            try
            {
                if (!File.Exists(CloudflaredExe) || new FileInfo(CloudflaredExe).Length < 1_000_000)
                {
                    PhoneStatus("Скачиваю модуль связи через интернет (один раз)…");
                    using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(10) };
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("NebulaIsland");
                    using var r = await http.GetAsync("https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe", System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
                    r.EnsureSuccessStatusCode();
                    var total = r.Content.Headers.ContentLength ?? 60_000_000;
                    var tmp = CloudflaredExe + ".part";
                    using (var src = await r.Content.ReadAsStreamAsync()) using (var dst = File.Create(tmp))
                    {
                        var b = new byte[81920]; long got = 0; int n; var last = DateTime.MinValue;
                        while ((n = await src.ReadAsync(b)) > 0)
                        {
                            await dst.WriteAsync(b.AsMemory(0, n)); got += n;
                            if ((DateTime.Now - last).TotalMilliseconds > 500) { last = DateTime.Now; var pct = (double)got / total; _ = Dispatcher.BeginInvoke(new Action(() => ShowBanner("", "Скачиваю модуль связи", "Нужно один раз · " + MB(total), pct, Color.FromRgb(124, 108, 255), 3, Math.Round(pct * 100) + "%"))); }
                        }
                    }
                    File.Move(tmp, CloudflaredExe, true);
                }
                var psi = new System.Diagnostics.ProcessStartInfo(CloudflaredExe, $"tunnel --no-autoupdate --url http://127.0.0.1:{phonePort}")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
                var p = System.Diagnostics.Process.Start(psi); tunnelProc = p;
                var rx = new System.Text.RegularExpressions.Regex(@"https://[a-z0-9-]+\.trycloudflare\.com");
                void OnLine(string line)
                {
                    if (line == null) return;
                    var m = rx.Match(line);
                    if (m.Success && tunnelUrl == null) { tunnelUrl = m.Value; Dispatcher.BeginInvoke(new Action(() => { PhoneStatus("Связь через интернет готова"); RenderPhone(); })); }
                }
                p.ErrorDataReceived += (s, e) => OnLine(e.Data); p.OutputDataReceived += (s, e) => OnLine(e.Data);
                p.BeginErrorReadLine(); p.BeginOutputReadLine();
                p.EnableRaisingEvents = true;
                p.Exited += (s, e) => Dispatcher.BeginInvoke(new Action(() => { if (tunnelProc == p) { tunnelProc = null; tunnelUrl = null; RenderPhone(); } }));
                Dispatcher.ShutdownStarted += (s, e) => { try { if (!p.HasExited) p.Kill(); } catch { } };
                _ = Task.Run(async () => { await Task.Delay(30000); if (tunnelUrl == null && tunnelProc == p) { tunnelErr = "Сервер связи не ответил. Проверь интернет и нажми «Попробовать снова»."; _ = Dispatcher.BeginInvoke(new Action(RenderPhone)); } });
            }
            catch (Exception e) { Log.Write("tunnel " + e.Message); tunnelErr = "Не удалось запустить связь через интернет: " + e.Message; }
            finally { tunnelStarting = false; _ = Dispatcher.BeginInvoke(new Action(RenderPhone)); }
        }
        string tunnelErr;
        void StopTunnel() { try { if (tunnelProc != null && !tunnelProc.HasExited) tunnelProc.Kill(); } catch { } tunnelProc = null; tunnelUrl = null; }

        // ---------- files waiting for the phone ("drag a file onto the island and it goes to the phone") ----------
        readonly List<(int seq, string path)> pushQ = new(); int pushSeq; DateTime phoneSeen = DateTime.MinValue;
        bool PhoneNear => phoneSrv != null && (DateTime.Now - phoneSeen).TotalSeconds < 15;
        static string FileId(string path) => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())))[..12].ToLowerInvariant();
        void SendToPhone(string path)
        {
            if (!File.Exists(path)) return;
            if (!shelf.Contains(path)) { shelf.Add(path); Store.Save("shelf.json", shelf); RenderShelf(); }
            lock (pushQ) { pushQ.Add((++pushSeq, path)); if (pushQ.Count > 20) pushQ.RemoveAt(0); }
            ShowBanner("", PhoneNear ? "Отправлено на телефон" : "Ждёт телефон", Path.GetFileName(path) + (PhoneNear ? " · нажми «Скачать» на телефоне" : " · открой страницу острова на телефоне"), null, Color.FromRgb(124, 108, 255), 3.5);
        }
        void AddPhoneItem(ContextMenu cm, string path)
        {
            if (!S.PhoneOn || !File.Exists(path)) return;
            var m = new MenuItem { Header = "Отправить на телефон" }; m.Click += (s, e) => SendToPhone(path);
            cm.Items.Insert(0, m);
        }

        // ---------- minimal HTTP ----------
        sealed class Body
        {
            readonly NetworkStream ns; readonly byte[] pre; int pos; readonly bool chunked; long left; bool done;
            public Body(NetworkStream ns, byte[] pre, long clen, bool chunked) { this.ns = ns; this.pre = pre; this.chunked = chunked; left = chunked ? 0 : clen; }
            async Task<int> Raw(byte[] b, int off, int count)
            {
                if (pos < pre.Length) { int n = Math.Min(count, pre.Length - pos); Array.Copy(pre, pos, b, off, n); pos += n; return n; }
                return await ns.ReadAsync(b.AsMemory(off, count));
            }
            async Task<string> Line()
            {
                var sb = new StringBuilder(); var one = new byte[1];
                while (sb.Length < 200) { if (await Raw(one, 0, 1) <= 0) return null; if (one[0] == '\n') break; if (one[0] != '\r') sb.Append((char)one[0]); }
                return sb.ToString();
            }
            public async Task<int> Read(byte[] b)
            {
                if (done) return 0;
                if (chunked && left == 0)
                {
                    var l = await Line(); if (l == "") l = await Line();
                    if (l == null) { done = true; return 0; }
                    left = Convert.ToInt64(l.Split(';')[0].Trim(), 16);
                    if (left == 0) { done = true; return 0; }
                }
                if (left <= 0) { done = true; return 0; }
                int r = await Raw(b, 0, (int)Math.Min(b.Length, left));
                if (r <= 0) { done = true; return 0; }
                left -= r; return r;
            }
            public async Task<byte[]> All(int max)
            {
                var ms = new MemoryStream(); var b = new byte[16384]; int n;
                while (ms.Length < max && (n = await Read(b)) > 0) ms.Write(b, 0, n);
                return ms.ToArray();
            }
        }

        async Task Handle(TcpClient c)
        {
            using (c)
            {
                try
                {
                    c.ReceiveTimeout = 60000; c.SendTimeout = 60000;
                    var ns = c.GetStream();
                    var buf = new byte[65536]; int len = 0, hdrEnd = -1;
                    while (hdrEnd < 0 && len < buf.Length)
                    {
                        int n = await ns.ReadAsync(buf, len, buf.Length - len); if (n <= 0) return; len += n;
                        for (int i = 3; i < len; i++) if (buf[i - 3] == '\r' && buf[i - 2] == '\n' && buf[i - 1] == '\r' && buf[i] == '\n') { hdrEnd = i + 1; break; }
                    }
                    if (hdrEnd < 0) return;
                    var head = Encoding.UTF8.GetString(buf, 0, hdrEnd).Split("\r\n");
                    var first = head[0].Split(' '); if (first.Length < 2) return;
                    string method = first[0], target = first[1];
                    long clen = 0; bool chunked = false;
                    foreach (var h in head.Skip(1))
                    {
                        var k = h.IndexOf(':'); if (k <= 0) continue;
                        var name = h[..k].Trim(); var val = h[(k + 1)..].Trim();
                        if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) long.TryParse(val, out clen);
                        if (name.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)) { var pm = PhoneModel(val); if (!val.Contains("cloudflared")) phoneName = pm; }
                        if (name.Equals("X-Nebula-Device", StringComparison.OrdinalIgnoreCase) && val.Length > 0) phoneName = Uri.UnescapeDataString(val);
                        if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) && val.Contains("chunked", StringComparison.OrdinalIgnoreCase)) chunked = true;
                    }
                    var path = target.Split('?')[0];
                    var q = System.Web.HttpUtility.ParseQueryString(target.Contains('?') ? target[(target.IndexOf('?') + 1)..] : "");
                    if (path == "/favicon.ico") { await Send(ns, 404, "text/plain", Array.Empty<byte>()); return; }
                    if (q["t"] != S.PhoneToken) { await Send(ns, 403, "text/html; charset=utf-8", Encoding.UTF8.GetBytes("<meta name=viewport content='width=device-width'><body style='font:18px sans-serif;background:#0b0c14;color:#fff;padding:24px'>Этот код устарел. Отсканируй новый QR-код на острове (вкладка «Телефон»).")); return; }
                    var body = new Body(ns, buf[hdrEnd..len], clen, chunked);
                    if ((DateTime.Now - phoneSeen).TotalSeconds > 60) Dispatcher.BeginInvoke(new Action(() => { ShowBanner("", "Телефон подключён", "Файлы и буфер обмена работают", null, Color.FromRgb(52, 199, 89), 3); }));
                    phoneSeen = DateTime.Now;

                    if (method == "GET" && path == "/") await Send(ns, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(PhonePage.Replace("__TOKEN__", S.PhoneToken)));
                    else if (method == "GET" && path == "/api/files")
                    {
                        var list = Dispatcher.Invoke(() => shelf.ToList()).Where(File.Exists).Select(f => new { id = FileId(f), name = Path.GetFileName(f), size = new FileInfo(f).Length });
                        await Send(ns, 200, "application/json", JsonSerializer.SerializeToUtf8Bytes(list));
                    }
                    else if (method == "GET" && path == "/api/push")
                    {
                        int.TryParse(q["since"], out var since);
                        object res;
                        lock (pushQ) res = new { last = pushSeq, items = pushQ.Where(x => x.seq > since && File.Exists(x.path)).Select(x => new { x.seq, id = FileId(x.path), name = Path.GetFileName(x.path), size = new FileInfo(x.path).Length }).ToList() };
                        await Send(ns, 200, "application/json", JsonSerializer.SerializeToUtf8Bytes(res));
                    }
                    else if (method == "GET" && path == "/api/file")
                    {
                        var all = Dispatcher.Invoke(() => shelf.ToList()); lock (pushQ) all.AddRange(pushQ.Select(x => x.path));
                        var f = all.FirstOrDefault(x => File.Exists(x) && FileId(x) == q["h"]);
                        if (f == null) { await Send(ns, 404, "text/plain", Array.Empty<byte>()); return; }
                        var fi = new FileInfo(f);
                        var hdr = $"HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Length: {fi.Length}\r\nContent-Disposition: attachment; filename=\"file{fi.Extension}\"; filename*=UTF-8''{Uri.EscapeDataString(fi.Name)}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
                        await ns.WriteAsync(Encoding.ASCII.GetBytes(hdr));
                        using var fs = File.OpenRead(f);
                        var b2 = new byte[81920]; long sent = 0; int r; var last = DateTime.MinValue;
                        while ((r = await fs.ReadAsync(b2)) > 0)
                        {
                            await ns.WriteAsync(b2.AsMemory(0, r)); sent += r;
                            if ((DateTime.Now - last).TotalMilliseconds > 400) { last = DateTime.Now; var pct = (double)sent / fi.Length; _ = Dispatcher.BeginInvoke(new Action(() => ShowBanner("", "Отправляю на телефон", fi.Name + " · " + MB(fi.Length), pct, Color.FromRgb(124, 108, 255), 2.5, Math.Round(pct * 100) + "%"))); }
                        }
                        _ = Dispatcher.BeginInvoke(new Action(() => ShowBanner("", "Отправлено на телефон", fi.Name, null, Color.FromRgb(52, 199, 89), 3)));
                        PhoneStatus("На телефон: " + fi.Name);
                    }
                    else if (method == "GET" && path == "/api/ping") await Send(ns, 200, "application/json", Encoding.UTF8.GetBytes("{\"ok\":true}"));
                    else if (method == "POST" && path == "/api/notify")
                    {
                        var j = JsonDocument.Parse(await body.All(64000)).RootElement;
                        string Str(string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
                        bool call = j.TryGetProperty("call", out var cv) && cv.ValueKind == JsonValueKind.True;
                        bool ended = j.TryGetProperty("ended", out var ev) && ev.ValueKind == JsonValueKind.True;
                        phoneCmd = null;
                        _ = Dispatcher.BeginInvoke(new Action(() => PhoneNotification(Str("app"), Str("title"), Str("text"), call, ended)));
                        await Send(ns, 200, "application/json", Encoding.UTF8.GetBytes("{\"ok\":true}"));
                    }
                    else if (method == "GET" && path == "/api/cmd")
                    {
                        var cmd = phoneCmd; phoneCmd = null;
                        await Send(ns, 200, "application/json", JsonSerializer.SerializeToUtf8Bytes(new { cmd = cmd ?? "" }));
                    }
                    else if (method == "GET" && path == "/app.apk")
                    {
                        using var rs = typeof(IslandWindow).Assembly.GetManifestResourceStream("NebulaPhone.apk");
                        if (rs == null) { await Send(ns, 404, "text/plain", Array.Empty<byte>()); return; }
                        var ms = new MemoryStream(); rs.CopyTo(ms); var data = ms.ToArray();
                        var hdr = $"HTTP/1.1 200 OK\r\nContent-Type: application/vnd.android.package-archive\r\nContent-Length: {data.Length}\r\nContent-Disposition: attachment; filename=\"Nebula.apk\"\r\nConnection: close\r\n\r\n";
                        await ns.WriteAsync(Encoding.ASCII.GetBytes(hdr)); await ns.WriteAsync(data);
                    }
                    else if (method == "GET" && path == "/api/history")
                    {
                        var h = Dispatcher.Invoke(() => (transfers ??= Store.Load("transfers.json", new List<Transfer>())).Take(30).Select(t => new { t.ToPhone, t.Kind, t.Name, t.Size, at = t.At.ToString("dd.MM HH:mm"), id = t.Path != null && File.Exists(t.Path) ? FileId(t.Path) : null }).ToList());
                        await Send(ns, 200, "application/json", JsonSerializer.SerializeToUtf8Bytes(new { pc = PcName, items = h }));
                    }
                    else if (method == "POST" && path == "/api/copied")
                    {
                        var text = lastPcClip ?? "";
                        _ = Dispatcher.BeginInvoke(new Action(() => ShowBanner("\uE8C8", $"{PcName} → {phoneName} · текст", "Скопировано на телефоне", null, Color.FromRgb(52, 199, 89), 2.5)));
                        AddTransfer(true, "text", text.Length > 80 ? text[..80] + "…" : text, text.Length, null);
                        await Send(ns, 200, "application/json", Encoding.UTF8.GetBytes("{\"ok\":true}"));
                    }
                    else if (method == "GET" && path == "/api/clip") await Send(ns, 200, "application/json", JsonSerializer.SerializeToUtf8Bytes(new { text = lastPcClip }));
                    else if (method == "POST" && path == "/api/clip")
                    {
                        var text = Encoding.UTF8.GetString(await body.All(200000));
                        Dispatcher.Invoke(() =>
                        {
                            try { ignoreClip = true; Clipboard.SetText(text); } catch { ignoreClip = false; }
                            lastPcClip = text;
                            ShowBanner("", "Скопировано с телефона", text.Length > 60 ? text[..60] + "…" : text, null, Color.FromRgb(124, 108, 255), 3);
                        });
                        PhoneStatus("Буфер с телефона");
                        await Send(ns, 200, "application/json", Encoding.UTF8.GetBytes("{\"ok\":true}"));
                    }
                    else if (method == "POST" && path == "/api/upload")
                    {
                        var name = Path.GetFileName(q["name"] ?? "файл");
                        foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
                        if (string.IsNullOrWhiteSpace(name)) name = "файл";
                        long total = clen > 0 ? clen : long.TryParse(q["size"], out var qs) ? qs : 0;
                        Directory.CreateDirectory(InboxDir);
                        var dest = Path.Combine(InboxDir, name);
                        for (int k = 2; File.Exists(dest); k++) dest = Path.Combine(InboxDir, Path.GetFileNameWithoutExtension(name) + $" ({k})" + Path.GetExtension(name));
                        long got = 0;
                        using (var fs = File.Create(dest))
                        {
                            var b2 = new byte[81920]; int r; var last = DateTime.MinValue;
                            while ((r = await body.Read(b2)) > 0)
                            {
                                await fs.WriteAsync(b2.AsMemory(0, r)); got += r;
                                if ((DateTime.Now - last).TotalMilliseconds > 400) { last = DateTime.Now; var pct = total > 0 ? (double)got / total : 0; _ = Dispatcher.BeginInvoke(new Action(() => ShowBanner("", "Принимаю с телефона", name + " · " + MB(total), pct, Color.FromRgb(124, 108, 255), 2.5, Math.Round(pct * 100) + "%"))); }
                            }
                        }
                        var img0 = IsImg(dest);
                        if (got == 0 || (total > 0 && got < total)) { File.Delete(dest); await Send(ns, 400, "text/plain", Array.Empty<byte>()); return; }
                        _ = Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!shelf.Contains(dest)) { shelf.Add(dest); Store.Save("shelf.json", shelf); RenderShelf(); }
                            var img = IsImg(dest);
                            ShowBannerButtons("", img ? "Фото с телефона" : "Файл с телефона", Path.GetFileName(dest), Color.FromRgb(52, 199, 89), 8,
                                ("Папка", () => { try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + dest + "\""); } catch { } }, false),
                                ("Открыть", () => Launch(dest), true));
                        }));
                        AddTransfer(false, img0 ? "photo" : "file", Path.GetFileName(dest), got, dest);
                        await Send(ns, 200, "application/json", Encoding.UTF8.GetBytes("{\"ok\":true}"));
                    }
                    else await Send(ns, 404, "text/plain", Array.Empty<byte>());
                }
                catch (Exception e) { Log.Write("phone " + e.Message); }
            }
        }
        static async Task Send(NetworkStream ns, int code, string type, byte[] body)
        {
            var text = code switch { 200 => "OK", 403 => "Forbidden", 404 => "Not Found", _ => "Bad Request" };
            var hdr = $"HTTP/1.1 {code} {text}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
            await ns.WriteAsync(Encoding.ASCII.GetBytes(hdr)); await ns.WriteAsync(body);
        }

        volatile string phoneCmd; bool callBanner;
        void PhoneNotification(string app, string title, string text, bool call, bool ended)
        {
            if (ended) { if (callBanner) { callBanner = false; HideBanner(); } return; }
            if (title.Length > 40) title = title[..40] + "…"; if (text.Length > 90) text = text[..90] + "…";
            if (call)
            {
                callBanner = true;
                ShowBannerButtons("\uE717", title.Length > 0 ? title : "Звонок", (app.Length > 0 ? app + " · " : "") + "Входящий звонок", Color.FromRgb(52, 199, 89), 40,
                    ("Отклонить", () => { phoneCmd = "decline"; callBanner = false; }, false),
                    ("Ответить", () => { phoneCmd = "answer"; callBanner = false; Toast("Отвечаю… говори в телефон"); }, true));
                return;
            }
            if (S.PhoneNotify == "off") return;
            ShowBanner("\uE8BD", title + (app.Length > 0 ? " · " + app : ""), text, null, Color.FromRgb(124, 108, 255), 5, "сейчас");
        }

        UdpClient discovery;
        void StartDiscovery()
        {
            try { discovery?.Close(); } catch { }
            try
            {
                var u = new UdpClient(); u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                u.Client.Bind(new IPEndPoint(IPAddress.Any, 47799)); discovery = u;
                Task.Run(async () =>
                {
                    while (discovery == u)
                    {
                        try
                        {
                            var r = await u.ReceiveAsync();
                            if (Encoding.UTF8.GetString(r.Buffer) != "NEBULA?" || phoneSrv == null) continue;
                            var h = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(S.PhoneToken)))[..8].ToLowerInvariant();
                            var reply = Encoding.UTF8.GetBytes($"NEBULA|{phonePort}|{h}|{Environment.MachineName}");
                            await u.SendAsync(reply, reply.Length, r.RemoteEndPoint);
                        }
                        catch (ObjectDisposedException) { break; }
                        catch { }
                    }
                });
            }
            catch (Exception e) { Log.Write("udp " + e.Message); }
        }

        void HistoryBlock()
        {
            transfers ??= Store.Load("transfers.json", new List<Transfer>());
            var hd = new DockPanel { Margin = new Thickness(0, 10, 0, 6) };
            if (transfers.Count > 0) { var cl = TextBtn("Очистить", () => { transfers.Clear(); Store.Save("transfers.json", transfers); RenderPhone(); }); DockPanel.SetDock(cl, Dock.Right); hd.Children.Add(cl); }
            var st = T("Что отправлено", 12, FontWeights.Bold, Dim); st.VerticalAlignment = VerticalAlignment.Center; hd.Children.Add(st);
            phonePanel.Children.Add(hd);
            if (transfers.Count == 0) { phonePanel.Children.Add(Hint("Пока ничего. Здесь будет видно каждый файл и текст: откуда, куда и когда.")); return; }
            foreach (var t in transfers.Take(12))
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var arrow = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 10, 0),
                    Background = new SolidColorBrush(t.ToPhone ? Color.FromArgb(70, 124, 108, 255) : Color.FromArgb(70, 52, 199, 89)),
                    Child = Glyph(t.Kind == "text" ? "\uE8C8" : t.Kind == "photo" ? "\uEB9F" : "\uE8A5", 13) };
                DockPanel.SetDock(arrow, Dock.Left); row.Children.Add(arrow);
                var right = T(t.At.Date == DateTime.Today ? t.At.ToString("HH:mm") : t.At.ToString("dd.MM HH:mm"), 11, null, Dim); right.VerticalAlignment = VerticalAlignment.Center; right.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(right, Dock.Right); row.Children.Add(right);
                var mid = new StackPanel();
                var nm = T(t.Name, 12, FontWeights.SemiBold); nm.TextTrimming = TextTrimming.CharacterEllipsis; mid.Children.Add(nm);
                var dir = t.ToPhone ? $"💻 {PcName}  →  📱 {t.Device ?? "Телефон"}" : $"📱 {t.Device ?? "Телефон"}  →  💻 {PcName}";
                mid.Children.Add(T(dir + (t.Kind != "text" && t.Size > 0 ? "  ·  " + MB(t.Size) : ""), 11, null, Dim));
                row.Children.Add(mid);
                if (t.Path != null && File.Exists(t.Path)) { var pth = t.Path; row.Cursor = System.Windows.Input.Cursors.Hand; row.Background = Brushes.Transparent; row.MouseLeftButtonUp += (s, e) => { try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + pth + "\""); } catch { } }; row.ToolTip = "Показать в папке"; }
                phonePanel.Children.Add(row);
            }
        }

        // ---------- «Телефон» tab ----------
        StackPanel phonePanel;
        FrameworkElement BuildPhone() { phonePanel = new StackPanel(); return new ScrollViewer { Content = phonePanel, MaxHeight = PageMaxH, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; }
        void RenderPhone()
        {
            if (phonePanel == null) return;
            phonePanel.Children.Clear();
            var on = new CheckBox { IsChecked = S.PhoneOn, VerticalAlignment = VerticalAlignment.Center };
            on.Click += (s, e) => { S.PhoneOn = on.IsChecked == true; S.Save(); if (S.PhoneOn) { StartPhoneServer(); if (!S.PhoneFw2) AllowFirewall(); } else { StopPhoneServer(); RenderPhone(); } };
            var d = new DockPanel { Margin = new Thickness(0, 0, 0, 8) }; DockPanel.SetDock(on, Dock.Right); d.Children.Add(on);
            d.Children.Add(T("Связь с телефоном", 14, FontWeights.SemiBold)); phonePanel.Children.Add(d);
            if (!S.PhoneOn) { phonePanel.Children.Add(Hint("Включи, чтобы передавать файлы между телефоном и компьютером, иметь общий буфер обмена и видеть уведомления и звонки телефона на острове.")); NotifyBlock(); return; }

            var modes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            modes.Children.Add(TextBtn("Дома · Wi-Fi", () => { S.PhoneAnywhere = false; S.Save(); StopTunnel(); RenderPhone(); }, !S.PhoneAnywhere));
            modes.Children.Add(TextBtn("Везде · через интернет", () => { S.PhoneAnywhere = true; S.Save(); _ = StartTunnel(); RenderPhone(); }, S.PhoneAnywhere));
            phonePanel.Children.Add(modes);

            var url = PhoneUrl;
            if (url == null)
            {
                if (phoneSrv == null) { phonePanel.Children.Add(Hint("Не получилось запустить связь.")); phonePanel.Children.Add(TextBtn("Попробовать снова", StartPhoneServer)); }
                else if (S.PhoneAnywhere) { phonePanel.Children.Add(Hint(tunnelErr ?? "Готовлю связь через интернет… Это займёт до 30 секунд (в первый раз дольше: скачивается модуль связи).")); if (tunnelErr != null) phonePanel.Children.Add(TextBtn("Попробовать снова", () => { StopTunnel(); _ = StartTunnel(); RenderPhone(); })); }
                else { phonePanel.Children.Add(Hint("Компьютер не подключён к Wi-Fi. Подключи его к Wi-Fi или включи «Везде · через интернет»." )); phonePanel.Children.Add(TextBtn("Проверить снова", StartPhoneServer)); }
                NotifyBlock();
                if (opened && tab == "phone") Resize(true);
                return;
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            try
            {
                var png = new PngByteQRCode(new QRCodeGenerator().CreateQrCode(url, QRCodeGenerator.ECCLevel.L)).GetGraphic(8, new byte[] { 0, 0, 0 }, new byte[] { 255, 255, 255 }, true);
                var img = new BitmapImage(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.StreamSource = new MemoryStream(png); img.EndInit();
                var im = new Image { Source = img, Width = 170, Height = 170 };
                RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.NearestNeighbor);
                row.Children.Add(new Border { Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(8), Child = im, VerticalAlignment = VerticalAlignment.Top });
            }
            catch (Exception e) { Log.Write("qr " + e.Message); }
            var info = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, Width = 290 };
            info.Children.Add(T(PhoneNear ? "● Телефон на связи" : "Наведи камеру телефона на код", 13, FontWeights.SemiBold, PhoneNear ? new SolidColorBrush(Color.FromRgb(52, 199, 89)) : null));
            info.Children.Add(Hint(S.PhoneAnywhere
                ? "Работает с любого интернета, даже по 4G. Связь идёт через бесплатный сервер Cloudflare по HTTPS, доступ только по секретному коду. После перезапуска острова код меняется."
                : "Телефон должен быть в ТОЙ ЖЕ сети Wi-Fi, что и компьютер. На мобильном интернете (4G) страница не откроется: выключи его или включи «Везде»."));
            var u = new TextBox { Text = url, IsReadOnly = true, FontSize = 11, Margin = new Thickness(0, 2, 0, 6) }; StyleBox(u); u.Padding = new Thickness(8, 4, 8, 4); info.Children.Add(u);
            var acts = new WrapPanel();
            acts.Children.Add(TextBtn("Копировать ссылку", () => { try { ignoreClip = true; Clipboard.SetText(url); Toast("Отправь ссылку себе в Telegram и открой на телефоне"); } catch { } }));
            acts.Children.Add(TextBtn("Новый код", () => { S.PhoneToken = NewToken(); S.Save(); RenderPhone(); Toast("Старый код больше не работает"); }));
            info.Children.Add(acts);
            row.Children.Add(info);
            void SaveApk()
            {
                try
                {
                    using var rs = typeof(IslandWindow).Assembly.GetManifestResourceStream("NebulaPhone.apk");
                    var dst = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Остров для Android.apk");
                    using (var fs = File.Create(dst)) rs.CopyTo(fs);
                    System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + dst + "\"");
                }
                catch (Exception e) { Toast("Не получилось: " + e.Message); }
            }
            phonePanel.Children.Add(row);
            phonePanel.Children.Add(Section("Приложение для телефона (Android)"));
            phonePanel.Children.Add(Hint("Отсканируй код → на странице нажми «Скачать приложение», установи и нажми «Открыть в приложении». Дальше открывай «Остров» на телефоне как обычное приложение: он сам найдёт компьютер. В нём же уведомления и звонки телефона на острове и «Поделиться → На компьютер» из галереи. На iPhone пока работает страница в браузере."));
            var apkRow = new WrapPanel(); apkRow.Children.Add(TextBtn("Сохранить APK на компьютер", SaveApk)); phonePanel.Children.Add(apkRow);

            if (!S.PhoneAnywhere)
            {
                phonePanel.Children.Add(Section("Если страница не открывается"));
                phonePanel.Children.Add(Hint("1. На телефоне включи Wi-Fi той же сети (не 4G).  2. Нажми «Открыть доступ» и в окне Windows нажми «Да».  3. Не помогло — включи «Везде · через интернет»."));
                var fix = new WrapPanel();
                fix.Children.Add(TextBtn(S.PhoneFw2 ? "✓ Доступ открыт" : "Открыть доступ", AllowFirewall, !S.PhoneFw2));
                fix.Children.Add(TextBtn("Точка доступа ПК", () => Launch("ms-settings:network-mobilehotspot")));
                phonePanel.Children.Add(fix);
                var ips = LocalIps();
                if (ips.Count > 1)
                {
                    phonePanel.Children.Add(Hint("Сеть компьютера (если не открывается, попробуй другую):"));
                    var ipw = new WrapPanel();
                    foreach (var (ip, nm) in ips) { var a = ip; ipw.Children.Add(TextBtn(nm + " · " + ip, () => { S.PhoneIp = a; S.Save(); phoneIp = a; RenderPhone(); }, ip == phoneIp)); }
                    phonePanel.Children.Add(ipw);
                }
            }
            phonePanel.Children.Add(T("Файлы с телефона сохраняются в «Загрузки\\Небула с телефона». Чтобы отправить файл на телефон, перетащи его на остров, когда телефон на связи, или нажми на нём правой кнопкой на полке → «Отправить на телефон».", 11, null, Dim));
            NotifyBlock();
            HistoryBlock();
            if (phoneLog.Count > 0)
            {
                phonePanel.Children.Add(Section("Состояние"));
                foreach (var l in phoneLog.Take(3)) phonePanel.Children.Add(T(l, 11, null, Dim));
            }
            if (opened && tab == "phone") Resize(true);
        }

        const string PhonePage = @"<!doctype html><html lang=ru><head><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><title>Остров Небула</title>
<style>:root{--vio:#7c6cff;--blu:#56aaff;--grad:linear-gradient(135deg,#7c6cff,#56aaff);--bg:#0a0916;--card:rgba(32,28,66,.55);--line:rgba(255,255,255,.12);--ink:#f2f2f5;--dim:#9a9ec4;--h2:#cdd0f2;--inset:rgba(10,9,24,.55)}
body{margin:0;min-height:100vh;font-family:system-ui,-apple-system,sans-serif;color:var(--ink);padding:18px;background:var(--bg);background-image:radial-gradient(1200px 600px at 50% -200px,rgba(124,108,255,.22),transparent 70%);background-attachment:fixed}h1{font-size:20px;margin:6px 0 4px}
#st{font-size:13px;color:#34c759;margin-bottom:14px}#st.off{color:#ff6b6b}
.c{background:var(--card);border:1px solid var(--line);border-radius:18px;padding:16px;margin-bottom:14px;backdrop-filter:blur(14px);-webkit-backdrop-filter:blur(14px);box-shadow:0 8px 30px rgba(0,0,0,.35)}h2{font-size:15px;margin:0 0 10px;color:var(--h2)}
button{background:var(--grad);color:#fff;border:0;border-radius:12px;padding:12px 16px;font-size:15px;font-weight:600;width:100%;margin-top:8px;box-shadow:0 4px 16px rgba(124,108,255,.35)}
.g{background:rgba(255,255,255,.08);box-shadow:none}input[type=file]{width:100%;color:var(--dim)}textarea{width:100%;box-sizing:border-box;height:80px;border-radius:12px;background:var(--inset);color:#fff;border:1px solid var(--line);padding:10px;font-size:15px}
.bar{height:8px;background:rgba(255,255,255,.1);border-radius:4px;margin-top:10px;overflow:hidden}.bar i{display:block;height:100%;width:0;background:var(--grad)}
a.f{display:flex;justify-content:space-between;gap:10px;padding:11px 4px;border-bottom:1px solid rgba(255,255,255,.08);color:#fff;text-decoration:none;font-size:15px;word-break:break-all}a.f span{color:var(--dim);font-size:13px;white-space:nowrap}
.hr{display:flex;gap:10px;align-items:center;padding:9px 0;border-bottom:1px solid rgba(255,255,255,.08)}.hr i{font-style:normal;width:32px;height:32px;border-radius:10px;display:flex;align-items:center;justify-content:center;flex:none}
.hr b{display:block;color:#fff;font-size:14px;font-weight:600;word-break:break-all}.hr small{color:var(--dim)}.tp{background:rgba(124,108,255,.28)}.tc{background:rgba(52,199,89,.28)}
.m{color:var(--dim);font-size:13px;margin-top:6px}#pc{white-space:pre-wrap;margin-top:6px;background:var(--inset);border-radius:12px;padding:10px;min-height:20px;word-break:break-word}
#push{position:sticky;top:8px;z-index:5;display:none;background:var(--grad);border-radius:18px;padding:14px 16px;margin-bottom:14px;box-shadow:0 10px 34px rgba(124,108,255,.45)}
#push a{display:block;background:#fff;color:#000;text-align:center;border-radius:12px;padding:11px;margin-top:8px;font-weight:700;text-decoration:none}</style></head><body>
<h1>✳ Остров Небула</h1><div id=st>● На связи с компьютером</div>
<div id=push></div>
<div class=c><h2>Отправить на компьютер</h2><input type=file id=f multiple><button onclick=up()>Отправить</button><div class=bar><i id=p></i></div><div class=m id=s></div></div>
<div class=c><h2>Буфер компьютера</h2><div id=pc>—</div><button onclick=cp()>Копировать на телефон</button>
<div class=m style='margin-top:14px'>Текст для компьютера:</div><textarea id=t placeholder='Вставь сюда текст'></textarea><button class=g onclick=pst()>Вставить из буфера телефона</button><button onclick=sc()>Скопировать на компьютер</button></div>
<div class=c><h2>Файлы с компьютера (полка)</h2><div id=l class=m>Загружаю…</div></div>
<div class=c><h2>Что отправлено</h2><div id=h class=m>—</div></div>
<div class=c id=app><h2>Приложение для Android</h2><div class=m>Остров на телефоне как обычное приложение: само находит компьютер, показывает уведомления и звонки телефона на компьютере, «Поделиться → На компьютер» из галереи.</div>
<button onclick=openApp()>Открыть в приложении</button><a class=f href=""/app.apk?t=__TOKEN__"" style=""justify-content:center;background:rgba(255,255,255,.08);border-radius:12px;margin-top:8px;font-weight:700"">Скачать приложение (если ещё нет)</a></div>
<div class=c id=nt style=display:none><h2>Уведомления телефона на компьютер</h2><div class=m id=ntm></div><button onclick=NebulaNative.notifSettings()>Открыть настройки доступа</button></div>
<script>const T='__TOKEN__',q=p=>p+(p.includes('?')?'&':'?')+'t='+T,E=id=>document.getElementById(id);let last=-1;
const mb=n=>(n/1048576).toFixed(1)+' МБ';
function ok(v){E('st').className=v?'':'off';E('st').textContent=v?'● На связи с компьютером':'● Нет связи. Проверь, что остров открыт и сеть та же'}
async function lf(){try{const r=await fetch(q('/api/files'));const j=await r.json();ok(1);const l=E('l');l.innerHTML=j.length?'':'Полка пустая.';
j.forEach(x=>{const a=document.createElement('a');a.className='f';a.href=q('/api/file?h='+x.id+'&n='+encodeURIComponent(x.name));a.textContent=x.name;const s=document.createElement('span');s.textContent=mb(x.size);a.appendChild(s);l.appendChild(a)})}catch(e){ok(0)}}
async function lp(){try{const r=await fetch(q('/api/push?since='+Math.max(last,0)));const j=await r.json();ok(1);if(last<0){last=j.last;return}last=j.last;
if(j.items.length){const b=E('push');b.innerHTML='';j.items.forEach(x=>{const d=document.createElement('div');d.innerHTML='<b>Компьютер прислал файл</b><div style=""margin-top:4px""></div>';d.children[1].textContent=x.name+' · '+mb(x.size);
const a=document.createElement('a');a.href=q('/api/file?h='+x.id+'&n='+encodeURIComponent(x.name));a.textContent='Скачать';a.onclick=()=>setTimeout(()=>{b.style.display='none'},300);d.appendChild(a);b.appendChild(d)});b.style.display='block';if(navigator.vibrate)navigator.vibrate(80)}}catch(e){ok(0)}}
async function lc(){try{const r=await fetch(q('/api/clip'));const j=await r.json();E('pc').textContent=j.text||'—'}catch(e){}}
function openApp(){location.href='intent://pair?u='+encodeURIComponent(location.origin+'/?t='+T)+'#Intent;scheme=nebula;package=app.nebula.island;end'}
const N=window.NebulaNative;
function nt(){if(!N)return;E('nt').style.display='block';const on=N.notifOn();E('ntm').textContent=on?'✓ Включено: сообщения и звонки телефона появляются на острове.':'Выключено. Нажми кнопку и включи «Остров» в списке. Если Android не даёт: Настройки → Приложения → Остров → ⋮ → «Разрешить ограниченные настройки».'}
function cp(){const v=E('pc').textContent;if(!v||v=='—')return;if(N){N.copy(v);fetch(q('/api/copied'),{method:'POST'}).then(lh);alert('Скопировано. Можно вставлять');return}const done=()=>{fetch(q('/api/copied'),{method:'POST'}).then(lh);alert('Скопировано. Можно вставлять')};
if(navigator.clipboard&&window.isSecureContext){navigator.clipboard.writeText(v).then(done,()=>old(v,done))}else old(v,done)}
function old(v,done){const t=document.createElement('textarea');t.value=v;t.style.position='fixed';t.style.top='0';document.body.appendChild(t);t.focus();t.select();t.setSelectionRange(0,v.length);let k=false;try{k=document.execCommand('copy')}catch(e){}t.remove();if(k)done();else{E('t').value=v;E('t').select();alert('Выдели текст в поле и нажми «Копировать»')}}
async function pst(){if(N){E('t').value=N.paste();return}try{E('t').value=await navigator.clipboard.readText()}catch(e){alert('Браузер не даёт прочитать буфер. Зажми поле и выбери «Вставить»')}}
async function sc(){const v=E('t').value;if(!v)return;await fetch(q('/api/clip'),{method:'POST',body:v});E('t').value='';alert('Скопировано на компьютере')}
function up(){const fs=[...E('f').files];if(!fs.length)return;let i=0;const s=E('s'),p=E('p');
const nx=()=>{lh();if(i>=fs.length){s.textContent='Готово: '+fs.length+' шт.';E('f').value='';return}const f=fs[i++];const x=new XMLHttpRequest();x.open('POST',q('/api/upload?name='+encodeURIComponent(f.name)+'&size='+f.size));
x.upload.onprogress=e=>{p.style.width=(e.loaded/e.total*100)+'%';s.textContent=f.name+' · '+Math.round(e.loaded/e.total*100)+'%'};x.onload=()=>{p.style.width='100%';x.status==200?nx():s.textContent='Ошибка при передаче '+f.name};x.onerror=()=>{s.textContent='Ошибка. Проверь, что остров открыт.'};x.send(f)};nx()}
async function lh(){try{const r=await fetch(q('/api/history'));const j=await r.json();const h=E('h');h.innerHTML=j.items.length?'':'Пока ничего';
j.items.forEach(x=>{const d=document.createElement('div');d.className='hr';const ic=x.Kind=='text'?'📝':x.Kind=='photo'?'🖼':'📄';
d.innerHTML='<i class='+(x.ToPhone?'tp':'tc')+'>'+ic+'</i><div style=""flex:1;min-width:0""><b></b><small></small></div><small></small>';
d.querySelector('b').textContent=x.Name;d.querySelectorAll('small')[0].textContent=(x.ToPhone?'💻 '+j.pc+' → 📱 Телефон':'📱 Телефон → 💻 '+j.pc)+(x.Kind!='text'&&x.Size?' · '+mb(x.Size):'');d.querySelectorAll('small')[1].textContent=x.at;h.appendChild(d)})}catch(e){}}
if(N||!/Android/.test(navigator.userAgent))E('app').style.display='none';nt();document.addEventListener('visibilitychange',nt);
lh();setInterval(lh,8000);lf();lc();lp();setInterval(lf,6000);setInterval(lc,3000);setInterval(lp,2500);</script></body></html>";
    }
}
