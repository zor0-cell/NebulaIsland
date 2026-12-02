using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace NebulaIsland
{
    // ===================== Windows sound: volume, mute, peak meter =====================
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int mask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr p);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr p);
        [PreserveSig] int GetChannelCount(out int c);
        [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint ch, float level, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint ch, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
        [PreserveSig] int GetMeteringChannelCount(out int count);
        [PreserveSig] int GetChannelsPeakValues(int count, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] peaks);
    }

    public class SoundControl
    {
        IAudioEndpointVolume vol; IAudioMeterInformation meter; DateTime got = DateTime.MinValue;
        Guid ctx = Guid.NewGuid();
        readonly float[] peaks = new float[2];

        void Ensure()
        {
            if (vol != null && (DateTime.UtcNow - got).TotalSeconds < 4) return;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                if (en.GetDefaultAudioEndpoint(0, 1, out var dev) != 0 || dev == null) { vol = null; meter = null; return; }
                var g1 = typeof(IAudioEndpointVolume).GUID; var g2 = typeof(IAudioMeterInformation).GUID;
                dev.Activate(ref g1, 23, IntPtr.Zero, out var v); dev.Activate(ref g2, 23, IntPtr.Zero, out var m);
                vol = v as IAudioEndpointVolume; meter = m as IAudioMeterInformation; got = DateTime.UtcNow;
            }
            catch (Exception e) { vol = null; meter = null; got = DateTime.UtcNow; Log.Write("audio " + e.Message); }
        }
        public bool Available { get { Ensure(); return vol != null; } }
        public float Volume
        {
            get { Ensure(); try { if (vol != null && vol.GetMasterVolumeLevelScalar(out var l) == 0) return l; } catch { vol = null; } return -1; }
            set { Ensure(); try { vol?.SetMasterVolumeLevelScalar(Math.Clamp(value, 0f, 1f), ref ctx); if (value > 0.005f) vol?.SetMute(false, ref ctx); } catch { vol = null; } }
        }
        public bool Muted
        {
            get { Ensure(); try { if (vol != null && vol.GetMute(out var m) == 0) return m; } catch { vol = null; } return false; }
            set { Ensure(); try { vol?.SetMute(value, ref ctx); } catch { vol = null; } }
        }
        public (float l, float r) Peaks()
        {
            Ensure();
            try
            {
                if (meter == null) return (0, 0);
                meter.GetMeteringChannelCount(out var n);
                if (n >= 2) { meter.GetChannelsPeakValues(2, peaks); return (peaks[0], peaks[1]); }
                meter.GetPeakValue(out var p); return (p, p);
            }
            catch { meter = null; return (0, 0); }
        }
    }

    // ===================== Win32 helpers =====================
    public static class Native
    {
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        public delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
        [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public KEYBDINPUT ki; public long pad1; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }

        public static void SendCtrlV()
        {
            var list = new[] { Key(0x11, false), Key(0x56, false), Key(0x56, true), Key(0x11, true) };
            SendInput((uint)list.Length, list, Marshal.SizeOf<INPUT>());
        }
        static INPUT Key(ushort vk, bool up) => new INPUT { type = 1, ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? 2u : 0u } };

        public static string ProcessNameOf(IntPtr h)
        {
            try { GetWindowThreadProcessId(h, out var pid); return Process.GetProcessById((int)pid).ProcessName; } catch { return ""; }
        }
        public static string TitleOf(IntPtr h) { var sb = new StringBuilder(512); GetWindowText(h, sb, 512); return sb.ToString(); }
        public static string ClassOf(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }

        // Something is running full screen (game, video, presentation)?
        public static bool FullscreenActive(IntPtr own, bool useShell = true)
        {
            try
            {
                if (useShell && SHQueryUserNotificationState(out var st) == 0 && (st == 2 || st == 3 || st == 4)) return true;
                var fg = GetForegroundWindow();
                if (fg == IntPtr.Zero || fg == own) return false;
                GetWindowThreadProcessId(fg, out var pid);
                if (pid == (uint)Environment.ProcessId) return false; // our own windows (snow, lyrics, karaoke)
                var cls = ClassOf(fg);
                if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow") return false;
                if (!GetWindowRect(fg, out var r)) return false;
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (!GetMonitorInfo(MonitorFromWindow(fg, 2), ref mi)) return false;
                return r.L <= mi.rcMonitor.L && r.T <= mi.rcMonitor.T && r.R >= mi.rcMonitor.R && r.B >= mi.rcMonitor.B;
            }
            catch { return false; }
        }

        // Windows 10 volume pop-up (Windows 11 does not allow hiding it this way)
        public static void HideWindowsVolumeOsd()
        {
            try
            {
                var h = IntPtr.Zero;
                while ((h = FindWindowEx(IntPtr.Zero, h, "NativeHWNDHost", "")) != IntPtr.Zero)
                    if (FindWindowEx(h, IntPtr.Zero, "DirectUIHWND", "") != IntPtr.Zero) { ShowWindow(h, 6); return; }
            }
            catch { }
        }
    }

    // ===================== small JSON stores =====================
    public static class Store
    {
        public static T Load<T>(string name, T fallback)
        {
            try { var p = Path.Combine(Log.Dir, name); if (File.Exists(p)) return JsonSerializer.Deserialize<T>(File.ReadAllText(p)) ?? fallback; } catch (Exception e) { Log.Write("load " + name + " " + e.Message); }
            return fallback;
        }
        public static void Save<T>(string name, T value)
        {
            try { Directory.CreateDirectory(Log.Dir); File.WriteAllText(Path.Combine(Log.Dir, name), JsonSerializer.Serialize(value)); } catch (Exception e) { Log.Write("save " + name + " " + e.Message); }
        }
    }

    public class LikedSong { public string Title { get; set; } public string Artist { get; set; } public string App { get; set; } public DateTime At { get; set; } }
    public class Shortcut { public string Name { get; set; } public string Target { get; set; } public bool IsSite { get; set; } }
    public class AlarmItem { public string Text { get; set; } public DateTime When { get; set; } }

    // ===================== messages: unread counters in Telegram / Discord window titles =====================
    public class MessageWatcher
    {
        readonly Dictionary<string, int> last = new();
        public event Action<string, int> NewMessages;   // app name, unread count
        static readonly Regex Count = new Regex(@"\((\d+)\)");
        public void Poll()
        {
            var found = new Dictionary<string, int>();
            try
            {
                Native.EnumWindows((h, l) =>
                {
                    if (!Native.IsWindowVisible(h)) return true;
                    var t = Native.TitleOf(h); if (t.Length == 0) return true;
                    string app = null;
                    if (t.Contains("Telegram")) app = "Telegram";
                    else if (t.Contains("Discord")) app = "Discord";
                    else if (t.Contains("WhatsApp")) app = "WhatsApp";
                    if (app == null) return true;
                    var pn = Native.ProcessNameOf(h).ToLowerInvariant();
                    if (!(pn.Contains("telegram") || pn.Contains("discord") || pn.Contains("whatsapp"))) return true;
                    var m = Count.Match(t);
                    int n = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                    found[app] = Math.Max(found.TryGetValue(app, out var o) ? o : 0, n);
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            foreach (var kv in found)
            {
                last.TryGetValue(kv.Key, out var before);
                if (kv.Value > before && last.ContainsKey(kv.Key)) NewMessages?.Invoke(kv.Key, kv.Value);
                last[kv.Key] = kv.Value;
            }
        }
    }

    // ===================== laptop screen brightness (WMI) =====================
    public class BrightnessWatcher : IDisposable
    {
        System.Management.ManagementEventWatcher w;
        public event Action<int> Changed;
        public bool Ok => w != null;
        public void Start()
        {
            try
            {
                w = new System.Management.ManagementEventWatcher(new System.Management.ManagementScope(@"root\wmi"), new System.Management.EventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
                w.EventArrived += (s, e) => { try { Changed?.Invoke(Convert.ToInt32(e.NewEvent.Properties["Brightness"].Value)); } catch { } };
                w.Start();
            }
            catch (Exception e) { Log.Write("brightness " + e.Message); w = null; }
        }
        public void Dispose() { try { w?.Stop(); w?.Dispose(); } catch { } }
    }

    // ===================== translation of lyrics =====================
    public static class Translator
    {
        public static async Task<List<string>> ToRussian(List<string> lines)
        {
            var result = new List<string>();
            var chunk = new List<string>(); int len = 0;
            async Task Flush()
            {
                if (chunk.Count == 0) return;
                var tr = await Translate(string.Join("\n", chunk));
                var parts = tr?.Split('\n').Select(x => x.Trim()).ToList();
                if (parts == null || parts.Count != chunk.Count) parts = chunk.Select(_ => (string)null).ToList();
                result.AddRange(parts); chunk.Clear(); len = 0;
            }
            foreach (var l in lines)
            {
                if (len + l.Length > 1200) await Flush();
                chunk.Add(string.IsNullOrWhiteSpace(l) ? "..." : l); len += l.Length + 1;
            }
            await Flush();
            return result;
        }
        static async Task<string> Translate(string text)
        {
            using (var d = await Net.GetJson("https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=ru&dt=t&q=" + Uri.EscapeDataString(text)))
            {
                try
                {
                    if (d != null)
                    {
                        var sb = new StringBuilder();
                        foreach (var seg in d.RootElement[0].EnumerateArray()) sb.Append(seg[0].GetString());
                        return sb.ToString();
                    }
                }
                catch { }
            }
            using (var d = await Net.GetJson("https://api.mymemory.translated.net/get?langpair=en|ru&q=" + Uri.EscapeDataString(text.Length > 480 ? text[..480] : text)))
            {
                try { return d?.RootElement.GetProperty("responseData").GetProperty("translatedText").GetString(); } catch { return null; }
            }
        }
    }

    // ===================== icons for shortcuts and shelf =====================
    public static class IconCache
    {
        static readonly Dictionary<string, BitmapSource> cache = new();
        public static BitmapSource ForFile(string path)
        {
            if (cache.TryGetValue("f:" + path, out var b)) return b;
            try
            {
                using var ic = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (ic == null) return null;
                var bs = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ic.Handle, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bs.Freeze(); cache["f:" + path] = bs; return bs;
            }
            catch { return null; }
        }
        static readonly System.Net.Http.HttpClient http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        public static async Task<BitmapSource> ForSite(string url)
        {
            string host; try { host = new Uri(url).Host; } catch { return null; }
            if (cache.TryGetValue("s:" + host, out var b)) return b;
            try
            {
                var bytes = await http.GetByteArrayAsync("https://www.google.com/s2/favicons?sz=64&domain=" + Uri.EscapeDataString(host));
                var img = new BitmapImage(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.StreamSource = new MemoryStream(bytes); img.EndInit(); img.Freeze();
                if (img.PixelWidth <= 16) return null;
                cache["s:" + host] = img; return img;
            }
            catch { return null; }
        }
    }
}
