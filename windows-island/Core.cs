using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.Media.Control;

namespace NebulaIsland
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            using var mutex = new Mutex(true, "NebulaIsland_SingleInstance_v1", out bool first);
            if (!first)
            {
                MessageBox.Show("Остров уже запущен.\nОн сверху по центру экрана, а его значок — справа внизу, возле часов.", "Остров Небула");
                return;
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (s, e) => { Log.Write("UI: " + e.Exception); e.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("FATAL: " + e.ExceptionObject);
            TaskScheduler.UnobservedTaskException += (s, e) => { Log.Write("TASK: " + e.Exception); e.SetObserved(); };
            try
            {
                var w = new IslandWindow();
                w.Show();
                app.Run();
            }
            catch (Exception ex)
            {
                Log.Write("START: " + ex);
                MessageBox.Show("Остров не запустился:\n\n" + ex.Message + "\n\nПодробности в файле:\n" + Log.FilePath, "Остров Небула");
            }
        }
    }

    public static class Log
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NebulaIsland");
        public static string FilePath => Path.Combine(Dir, "log.txt");
        public static void Write(string s)
        {
            try { Directory.CreateDirectory(Dir); File.AppendAllText(FilePath, DateTime.Now.ToString("dd.MM HH:mm:ss ") + s + Environment.NewLine); } catch { }
        }
    }

    public class Settings
    {
        public string City { get; set; } = "Москва";
        public double Lat { get; set; } = 55.7558;
        public double Lon { get; set; } = 37.6173;
        public int FocusMin { get; set; } = 25;
        public int BreakMin { get; set; } = 5;
        public string Tab { get; set; } = "music";
        public double LyrX { get; set; } = -9999;
        public double LyrY { get; set; } = -9999;
        public double LyrW { get; set; } = 380;
        public double LyrH { get; set; } = 520;
        public bool LyrPinned { get; set; } = true;
        public int LyrFont { get; set; } = 20;
        public bool LyrOpen { get; set; } = false;
        public string Theme { get; set; } = "cover";
        public string Position { get; set; } = "center";
        public int Scale { get; set; } = 100;
        public bool HideFullscreen { get; set; } = true;
        public bool HideWinOsd { get; set; } = true;
        public bool ShowTranslation { get; set; } = false;
        public bool VolumeOsd { get; set; } = true;
        public bool MessageBanners { get; set; } = true;
        public bool Glow { get; set; } = true;
        public bool Animations { get; set; } = true;
        public bool GameStats { get; set; } = true;
        public Dictionary<string, string> TabColors { get; set; } = new Dictionary<string, string>();
        public List<string> TabBar { get; set; } = new List<string> { "music", "lyrics", "widgets", "day", "control" };
        public bool Compact { get; set; } = false;
        public string UpdateRepo { get; set; } = "";
        public DateTime LastUpdateCheck { get; set; } = DateTime.MinValue;
        public bool LockBanners { get; set; } = true;
        public bool DownloadBanners { get; set; } = true;
        public string AiProvider { get; set; } = "gemini";
        public string AiModel { get; set; } = "";
        public string AiKeyEnc { get; set; } = "";
        public string Font { get; set; } = "";
        public bool Rim { get; set; } = true;
        public bool Shadow { get; set; } = true;
        public string Expand { get; set; } = "smooth";
        public bool Detached { get; set; } = false;
        public double DetX { get; set; } = double.NaN;
        public double DetY { get; set; } = double.NaN;
        public bool Eyes { get; set; } = true;
        public bool PhoneOn { get; set; } = false;
        public string PhoneToken { get; set; } = "";
        public string PhoneIp { get; set; } = "";
        public bool PhoneAnywhere { get; set; } = false;
        public bool PhoneFirewall { get; set; } = false;
        public bool PhoneFw2 { get; set; } = false;
        public bool NewYear { get; set; } = false;
        public bool? SnowFast { get; set; } = null;
        public string PhoneNotify { get; set; } = "phone";
        public bool Pet { get; set; } = true;
        public string PetName { get; set; } = "Кнопа";
        public string PetKind { get; set; } = "cloud";
        public bool PetTalk { get; set; } = true;
        public string PetChatty { get; set; } = "normal";
        public bool BeatEdge { get; set; } = true;
        public double BorderW { get; set; } = 1;
        public double Radius { get; set; } = 24;
        public double OpenWidth { get; set; } = 540;
        public bool ClaudePill { get; set; } = true;
        public bool ClaudeAlerts { get; set; } = true;

        static string PathFile => System.IO.Path.Combine(Log.Dir, "settings.json");
        // Allow NaN/Infinity in doubles (e.g. DetX/DetY default to NaN) — otherwise every save throws and settings never persist.
        static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        public static Settings Load()
        {
            try { if (File.Exists(PathFile)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathFile), JsonOpts) ?? new Settings(); } catch (Exception e) { Log.Write("settings " + e.Message); }
            return new Settings();
        }
        public void Save()
        {
            try { Directory.CreateDirectory(Log.Dir); File.WriteAllText(PathFile, JsonSerializer.Serialize(this, JsonOpts)); } catch (Exception e) { Log.Write("settings save " + e.Message); }
        }
    }

    public static class Autostart
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "NebulaIsland";
        public static bool Get()
        {
            try { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(Name) != null; } catch { return false; }
        }
        public static bool Set(bool on)
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(Key, true) ?? Registry.CurrentUser.CreateSubKey(Key);
                if (on) k.SetValue(Name, "\"" + Environment.ProcessPath + "\"");
                else k.DeleteValue(Name, false);
            }
            catch (Exception e) { Log.Write("autostart " + e.Message); }
            return Get();
        }
    }

    public static class Net
    {
        static readonly HttpClient http = CreateClient();
        static HttpClient CreateClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("NebulaIsland/1.0 (desktop widget)");
            return c;
        }
        public static async Task<JsonDocument> GetJson(string url)
        {
            try
            {
                using var r = await http.GetAsync(url);
                if (!r.IsSuccessStatusCode) return null;
                var s = await r.Content.ReadAsStringAsync();
                return JsonDocument.Parse(s);
            }
            catch (Exception e) { Log.Write("net " + e.Message); return null; }
        }
    }

    // ---------- music from Windows (Spotify, Яндекс Музыка, browsers ...) ----------
    public class TrackState
    {
        public bool Has;
        public string Key = "", Title = "", Artist = "", App = "";
        public bool Playing;
        public double Pos, Dur;
        public DateTime At = DateTime.UtcNow;
        public BitmapSource Art;
        public Color? Tint;
        public double Now => Math.Min(Dur > 0 ? Dur : double.MaxValue, Pos + (Playing ? (DateTime.UtcNow - At).TotalSeconds : 0));
    }

    public class MediaWatcher
    {
        GlobalSystemMediaTransportControlsSessionManager mgr;
        public TrackState State = new TrackState();
        public event Action TrackChanged, Updated, ArtReady;
        int artTries;
        DateTime seekHold = DateTime.MinValue;

        public bool Ready => mgr != null;
        public async Task Start()
        {
            try { mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
            catch (Exception e) { Log.Write("media init " + e.Message); }
        }

        GlobalSystemMediaTransportControlsSession Session()
        {
            try { return mgr?.GetCurrentSession(); } catch { return null; }
        }

        public async Task Poll()
        {
            if (mgr == null) { await Start(); if (mgr == null) return; }
            try
            {
                var s = Session();
                if (s == null) { SetNone(); return; }
                var p = await s.TryGetMediaPropertiesAsync();
                var title = (p?.Title ?? "").Trim();
                if (title.Length == 0) { SetNone(); return; }
                var artist = string.IsNullOrWhiteSpace(p.Artist) ? (p.AlbumArtist ?? "") : p.Artist;
                var app = s.SourceAppUserModelId ?? "";
                var key = title + "|" + artist + "|" + app;
                var info = s.GetPlaybackInfo();
                var tl = s.GetTimelineProperties();
                bool playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                double pos = tl.Position.TotalSeconds, dur = (tl.EndTime - tl.StartTime).TotalSeconds;
                var age = (DateTimeOffset.UtcNow - tl.LastUpdatedTime).TotalSeconds;
                if (playing && age > 0 && age < 6 * 3600) pos += age;

                bool changed = key != State.Key || !State.Has;
                if (changed)
                {
                    State = new TrackState { Has = true, Key = key, Title = title, Artist = artist, App = app };
                    artTries = 0;
                }
                State.Playing = playing;
                State.Dur = dur;
                if (DateTime.UtcNow > seekHold) { State.Pos = pos; State.At = DateTime.UtcNow; }

                if (State.Art == null && artTries < 6)
                {
                    artTries++;
                    var art = await ReadArt(p);
                    if (art != null) { State.Art = art; State.Tint = AverageColor(art); if (!changed) ArtReady?.Invoke(); }
                }
                if (changed) TrackChanged?.Invoke(); else Updated?.Invoke();
            }
            catch (Exception e) { Log.Write("media poll " + e.Message); mgr = null; }
        }

        void SetNone()
        {
            if (!State.Has) return;
            State = new TrackState();
            TrackChanged?.Invoke();
        }

        static async Task<BitmapSource> ReadArt(GlobalSystemMediaTransportControlsSessionMediaProperties p)
        {
            try
            {
                if (p?.Thumbnail == null) return null;
                using var ras = await p.Thumbnail.OpenReadAsync();
                using var s = ras.AsStreamForRead();
                var ms = new MemoryStream();
                await s.CopyToAsync(ms);
                if (ms.Length == 0) return null;
                ms.Position = 0;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch (Exception e) { Log.Write("art " + e.Message); return null; }
        }

        static Color? AverageColor(BitmapSource src)
        {
            try
            {
                var small = new TransformedBitmap(new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0),
                    new ScaleTransform(12.0 / src.PixelWidth, 12.0 / src.PixelHeight));
                int w = small.PixelWidth, h = small.PixelHeight;
                var px = new byte[w * h * 4];
                small.CopyPixels(px, w * 4, 0);
                double r = 0, g = 0, b = 0, wt = 0;
                for (int i = 0; i < px.Length; i += 4)
                {
                    double B = px[i], G = px[i + 1], R = px[i + 2];
                    double mx = Math.Max(R, Math.Max(G, B)), mn = Math.Min(R, Math.Min(G, B));
                    double k = (mx - mn) / 255 * (mx / 255) + .02;
                    r += R * k; g += G * k; b += B * k; wt += k;
                }
                byte f(double v) => (byte)Math.Min(190, v / wt);
                return Color.FromRgb(f(r), f(g), f(b));
            }
            catch { return null; }
        }

        public async void Command(string cmd, double value = 0)
        {
            try
            {
                var s = Session();
                if (s == null) return;
                if (cmd == "play") { await s.TryTogglePlayPauseAsync(); State.Pos = State.Now; State.At = DateTime.UtcNow; State.Playing = !State.Playing; seekHold = DateTime.UtcNow.AddSeconds(1.5); }
                else if (cmd == "next") await s.TrySkipNextAsync();
                else if (cmd == "prev") await s.TrySkipPreviousAsync();
                else if (cmd == "seek")
                {
                    State.Pos = value; State.At = DateTime.UtcNow; seekHold = DateTime.UtcNow.AddSeconds(2.5);
                    await s.TryChangePlaybackPositionAsync((long)(value * 10_000_000));
                }
                Updated?.Invoke();
            }
            catch (Exception e) { Log.Write("cmd " + e.Message); }
        }

        public static string AppName(string a)
        {
            a = (a ?? "").ToLowerInvariant();
            if (a.Contains("spotify")) return "Spotify";
            if (a.Contains("yandex")) return "Яндекс Музыка";
            if (a.Contains("chrome")) return "Chrome";
            if (a.Contains("msedge") || a.Contains("edge")) return "Edge";
            if (a.Contains("firefox")) return "Firefox";
            if (a.Contains("opera")) return "Opera";
            if (a.Contains("telegram")) return "Telegram";
            if (a.Contains("vk")) return "VK";
            if (a.Contains("zune") || a.Contains("media")) return "Медиаплеер";
            return a.Length > 0 ? a.Split('\\', '!', '.')[0] : "Windows";
        }
    }

    // ---------- lyrics: found on lrclib.net, pasted by hand, saved per track ----------
    public class LyricLine { public double T; public string X; }

    public class LyricsStore
    {
        static string PathFile => System.IO.Path.Combine(Log.Dir, "lyrics.json");
        Dictionary<string, string> map;
        public LyricsStore()
        {
            try { map = File.Exists(PathFile) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(PathFile)) : null; } catch { }
            map ??= new Dictionary<string, string>();
        }
        public string Get(string key) => key != null && map.TryGetValue(key, out var v) ? v : null;
        public void Set(string key, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) map.Remove(key); else map[key] = text;
            try { Directory.CreateDirectory(Log.Dir); File.WriteAllText(PathFile, JsonSerializer.Serialize(map)); } catch (Exception e) { Log.Write("lyrics save " + e.Message); }
        }

        public static List<LyricLine> ParseSynced(string raw)
        {
            var list = new List<LyricLine>();
            if (string.IsNullOrEmpty(raw)) return list;
            var rx = new System.Text.RegularExpressions.Regex(@"\[(\d+):(\d+(?:[.:]\d+)?)\]");
            foreach (var line in raw.Split('\n'))
            {
                var ms = rx.Matches(line);
                if (ms.Count == 0) continue;
                var text = rx.Replace(line, "").Trim();
                foreach (System.Text.RegularExpressions.Match m in ms)
                {
                    double t = int.Parse(m.Groups[1].Value) * 60 + double.Parse(m.Groups[2].Value.Replace(':', '.'), System.Globalization.CultureInfo.InvariantCulture);
                    list.Add(new LyricLine { T = t, X = text });
                }
            }
            return list.OrderBy(l => l.T).ToList();
        }

        public static async Task<string> Find(string title, string artist)
        {
            string E(string s) => Uri.EscapeDataString(s ?? "");
            string Pick(JsonElement el)
            {
                if (el.TryGetProperty("syncedLyrics", out var a) && a.ValueKind == JsonValueKind.String && a.GetString().Length > 0) return a.GetString();
                if (el.TryGetProperty("plainLyrics", out var b) && b.ValueKind == JsonValueKind.String && b.GetString().Length > 0) return b.GetString();
                return null;
            }
            using (var d = await Net.GetJson($"https://lrclib.net/api/get?artist_name={E(artist)}&track_name={E(title)}"))
                if (d != null && d.RootElement.ValueKind == JsonValueKind.Object) { var t = Pick(d.RootElement); if (t != null) return t; }
            using (var d = await Net.GetJson($"https://lrclib.net/api/search?q={E((title + " " + artist).Trim())}"))
            {
                if (d == null || d.RootElement.ValueKind != JsonValueKind.Array) return null;
                string plain = null;
                foreach (var el in d.RootElement.EnumerateArray())
                {
                    if (el.TryGetProperty("syncedLyrics", out var a) && a.ValueKind == JsonValueKind.String && a.GetString().Length > 0) return a.GetString();
                    plain ??= Pick(el);
                }
                return plain;
            }
        }
    }

    // ---------- system: CPU, RAM, network, battery ----------
    public class SysInfo
    {
        [StructLayout(LayoutKind.Sequential)] struct FILETIME { public uint Lo, Hi; public ulong V => ((ulong)Hi << 32) | Lo; }
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        class MEMORYSTATUSEX { public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)); public uint dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)] static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX m);

        ulong lastIdle, lastTotal; long lastRx, lastTx; DateTime lastNet = DateTime.MinValue;
        public double Cpu, RamPct, RamUsedGb, Down, Up; public int Battery = -1; public bool Plugged;

        public void Sample()
        {
            try
            {
                if (GetSystemTimes(out var idle, out var k, out var u))
                {
                    ulong total = k.V + u.V;
                    if (lastTotal > 0 && total > lastTotal) Cpu = Math.Clamp(100.0 * (1 - (double)(idle.V - lastIdle) / (total - lastTotal)), 0, 100);
                    lastIdle = idle.V; lastTotal = total;
                }
                var m = new MEMORYSTATUSEX();
                if (GlobalMemoryStatusEx(m)) { RamPct = m.dwMemoryLoad; RamUsedGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0; }
                long rx = 0, tx = 0;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var st = ni.GetIPStatistics(); rx += st.BytesReceived; tx += st.BytesSent;
                }
                var now = DateTime.UtcNow;
                if (lastNet != DateTime.MinValue)
                {
                    var dt = Math.Max(0.5, (now - lastNet).TotalSeconds);
                    Down = Math.Max(0, (rx - lastRx) / dt); Up = Math.Max(0, (tx - lastTx) / dt);
                }
                lastRx = rx; lastTx = tx; lastNet = now;
                var ps = System.Windows.Forms.SystemInformation.PowerStatus;
                if (ps.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)) Battery = -1;
                else { Battery = (int)Math.Round(ps.BatteryLifePercent * 100); Plugged = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online; }
            }
            catch (Exception e) { Log.Write("sys " + e.Message); }
        }

        public static string Speed(double v) => v > 1048576 ? (v / 1048576).ToString("0.0") + " МБ/с" : v > 1024 ? Math.Round(v / 1024) + " КБ/с" : Math.Round(v) + " Б/с";
    }
}
