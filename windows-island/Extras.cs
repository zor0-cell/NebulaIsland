using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Windows.Devices.Radios;

namespace NebulaIsland
{
    // ===================== audio output devices (speakers / headphones) =====================
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator2
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int mask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice2 device);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint n);
        [PreserveSig] int Item(uint i, out IMMDevice2 device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice2
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }
    [StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmtid; public int pid; }
    [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort vt, r1, r2, r3; public IntPtr p, p2; }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint n);
        [PreserveSig] int GetAt(uint i, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT v);
    }
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(IntPtr a, IntPtr b);
        [PreserveSig] int GetDeviceFormat(IntPtr a, int b, IntPtr c);
        [PreserveSig] int ResetDeviceFormat(IntPtr a);
        [PreserveSig] int SetDeviceFormat(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int GetProcessingPeriod(IntPtr a, int b, IntPtr c, IntPtr d);
        [PreserveSig] int SetProcessingPeriod(IntPtr a, IntPtr b);
        [PreserveSig] int GetShareMode(IntPtr a, IntPtr b);
        [PreserveSig] int SetShareMode(IntPtr a, IntPtr b);
        [PreserveSig] int GetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int SetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        [PreserveSig] int SetEndpointVisibility(IntPtr a, int b);
    }
    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfigClient { }

    public class AudioDevice { public string Id, Name; public bool Default; }

    public static class AudioDevices
    {
        public static List<AudioDevice> List()
        {
            var res = new List<AudioDevice>();
            try
            {
                var en = (IMMDeviceEnumerator2)new MMDeviceEnumeratorCom();
                string def = null;
                if (en.GetDefaultAudioEndpoint(0, 1, out var d) == 0 && d != null) d.GetId(out def);
                if (en.EnumAudioEndpoints(0, 1, out var col) != 0) return res;
                col.GetCount(out var n);
                var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                for (uint i = 0; i < n; i++)
                {
                    if (col.Item(i, out var dev) != 0) continue;
                    dev.GetId(out var id);
                    string name = id;
                    if (dev.OpenPropertyStore(0, out var ps) == 0 && ps.GetValue(ref key, out var v) == 0 && v.p != IntPtr.Zero) name = Marshal.PtrToStringUni(v.p);
                    res.Add(new AudioDevice { Id = id, Name = name, Default = id == def });
                }
            }
            catch (Exception e) { Log.Write("devices " + e.Message); }
            return res;
        }
        public static bool SetDefault(string id)
        {
            try
            {
                var pc = (IPolicyConfig)new PolicyConfigClient();
                int r = 0; for (int role = 0; role < 3; role++) r |= pc.SetDefaultEndpoint(id, role);
                return r == 0;
            }
            catch (Exception e) { Log.Write("set device " + e.Message); return false; }
        }
    }

    // ===================== Wi-Fi and Bluetooth =====================
    public static class Radios
    {
        public static async Task<Dictionary<string, bool>> States()
        {
            var d = new Dictionary<string, bool>();
            try
            {
                await Radio.RequestAccessAsync();
                foreach (var r in await Radio.GetRadiosAsync())
                {
                    var k = r.Kind == RadioKind.WiFi ? "wifi" : r.Kind == RadioKind.Bluetooth ? "bt" : null;
                    if (k != null) d[k] = d.TryGetValue(k, out var o) ? o || r.State == RadioState.On : r.State == RadioState.On;
                }
            }
            catch (Exception e) { Log.Write("radios " + e.Message); }
            return d;
        }
        public static async Task<bool> Set(string kind, bool on)
        {
            try
            {
                var acc = await Radio.RequestAccessAsync();
                if (acc != RadioAccessStatus.Allowed) return false;
                bool ok = false;
                foreach (var r in await Radio.GetRadiosAsync())
                    if ((kind == "wifi" && r.Kind == RadioKind.WiFi) || (kind == "bt" && r.Kind == RadioKind.Bluetooth))
                        ok |= await r.SetStateAsync(on ? RadioState.On : RadioState.Off) == RadioAccessStatus.Allowed;
                return ok;
            }
            catch (Exception e) { Log.Write("radio set " + e.Message); return false; }
        }
    }

    // ===================== screenshot =====================
    public static class Screenshot
    {
        public static string Take()
        {
            try
            {
                var b = System.Windows.Forms.SystemInformation.VirtualScreen;
                using var bmp = new System.Drawing.Bitmap(b.Width, b.Height);
                using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size);
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Скриншоты Небула");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, "Скриншот " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".png");
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                try { System.Windows.Forms.Clipboard.SetImage(bmp); } catch { }
                return file;
            }
            catch (Exception e) { Log.Write("screenshot " + e.Message); return null; }
        }
    }

    // ===================== voice notes (Windows built-in recorder MCI) =====================
    public static class VoiceRecorder
    {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int mciSendString(string cmd, StringBuilder ret, int len, IntPtr cb);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern bool mciGetErrorString(int err, StringBuilder buf, int len);
        public static bool Recording { get; private set; }
        public static DateTime Started;
        static int Cmd(string c) => mciSendString(c, null, 0, IntPtr.Zero);
        public static string Start()
        {
            Cmd("close nebrec");
            int e = Cmd("open new type waveaudio alias nebrec");
            if (e != 0) return Err(e);
            Cmd("set nebrec bitspersample 16 channels 1 samplespersec 44100");
            e = Cmd("record nebrec");
            if (e != 0) { Cmd("close nebrec"); return Err(e); }
            Recording = true; Started = DateTime.Now; return null;
        }
        public static string Stop(out string file)
        {
            file = null;
            if (!Recording) return null;
            Recording = false;
            Cmd("stop nebrec");
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Голосовые заметки Небула");
            Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, "Заметка " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".wav");
            int e = Cmd("save nebrec \"" + f + "\"");
            Cmd("close nebrec");
            if (e != 0) return Err(e);
            file = f; return null;
        }
        static string Err(int e) { var sb = new StringBuilder(256); mciGetErrorString(e, sb, 256); return sb.ToString(); }
    }

    // ===================== NVIDIA GPU load and temperature =====================
    public static class Gpu
    {
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr dev);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint t);
        [StructLayout(LayoutKind.Sequential)] struct NvUtil { public uint gpu, mem; }
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out NvUtil u);
        static bool tried, ok; static IntPtr dev;
        public static (int load, int temp)? Read()
        {
            try
            {
                if (!tried) { tried = true; ok = nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out dev) == 0; }
                if (!ok) return null;
                nvmlDeviceGetTemperature(dev, 0, out var t); nvmlDeviceGetUtilizationRates(dev, out var u);
                return ((int)u.gpu, (int)t);
            }
            catch { ok = false; return null; }
        }
    }

    // ===================== data =====================
    public class PlayRecord { public string Title { get; set; } public string Artist { get; set; } public string App { get; set; } public DateTime At { get; set; } }
    public class ScheduleItem { public string Time { get; set; } public string Text { get; set; } public bool Daily { get; set; } public string Date { get; set; } }
    public class CounterItem { public string Name { get; set; } public DateTime Date { get; set; } public bool Yearly { get; set; } }
}
