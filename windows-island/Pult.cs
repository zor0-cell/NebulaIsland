using System;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NebulaIsland
{
    // ---------- Screen brightness: WMI for laptops, DDC/CI for external monitors ----------
    static class Brightness
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PHYSICAL_MONITOR { public IntPtr h; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string desc; }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hmon, out uint n);
        [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hmon, uint n, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(IntPtr h, uint val);
        [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n, [In] PHYSICAL_MONITOR[] arr);
        const uint MONITOR_DEFAULTTOPRIMARY = 1;

        // mode: 0 unknown, 1 WMI, 2 DDC, -1 none
        static int mode;

        static bool WmiGet(out int pct)
        {
            pct = -1;
            try
            {
                using var s = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
                foreach (ManagementObject o in s.Get()) { pct = Convert.ToInt32(o["CurrentBrightness"]); return true; }
            }
            catch { }
            return false;
        }
        static bool WmiSet(int pct)
        {
            try
            {
                using var s = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
                foreach (ManagementObject o in s.Get()) { o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)Math.Clamp(pct, 0, 100) }); return true; }
            }
            catch { }
            return false;
        }

        static PHYSICAL_MONITOR[] Ddc(IntPtr hwnd)
        {
            try
            {
                var hmon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTOPRIMARY);
                if (hmon == IntPtr.Zero) return null;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hmon, out var n) || n == 0) return null;
                var arr = new PHYSICAL_MONITOR[n];
                return GetPhysicalMonitorsFromHMONITOR(hmon, n, arr) ? arr : null;
            }
            catch { return null; }
        }

        public static bool Supported(IntPtr hwnd)
        {
            if (mode > 0) return true;
            if (WmiGet(out _)) { mode = 1; return true; }
            var a = Ddc(hwnd);
            if (a != null) { mode = 2; DestroyPhysicalMonitors((uint)a.Length, a); return true; }
            if (hwnd != IntPtr.Zero) mode = -1; // only give up for good once we had a real window handle
            return false;
        }

        public static int Get(IntPtr hwnd)
        {
            if (!Supported(hwnd)) return -1;
            if (mode == 1) return WmiGet(out var p) ? p : -1;
            var arr = Ddc(hwnd); if (arr == null) return -1;
            try { foreach (var m in arr) if (GetMonitorBrightness(m.h, out _, out var cur, out var max) && max > 0) return (int)Math.Round(cur * 100.0 / max); }
            finally { DestroyPhysicalMonitors((uint)arr.Length, arr); }
            return -1;
        }

        public static bool Set(IntPtr hwnd, int pct)
        {
            if (!Supported(hwnd)) return false;
            pct = Math.Clamp(pct, 0, 100);
            if (mode == 1) return WmiSet(pct);
            var arr = Ddc(hwnd); if (arr == null) return false;
            bool ok = false;
            try { foreach (var m in arr) if (GetMonitorBrightness(m.h, out var min, out _, out var max) && max >= min) { uint v = (uint)Math.Round(min + (max - min) * pct / 100.0); if (SetMonitorBrightness(m.h, v)) ok = true; } }
            finally { DestroyPhysicalMonitors((uint)arr.Length, arr); }
            return ok;
        }
    }

    // ---------- Misc system controls ----------
    static class SysControl
    {
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
        [DllImport("user32.dll")] public static extern bool LockWorkStation();
        [DllImport("powrprof.dll", SetLastError = true)] static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x00000001, ES_DISPLAY_REQUIRED = 0x00000002;
        const byte VK_LWIN = 0x5B, VK_MENU = 0x12, VK_R = 0x52, VK_D = 0x44;
        const uint KEYEVENTF_KEYUP = 0x0002;

        // Keep the PC and screen awake until turned off (call on the long-lived UI thread).
        public static void Caffeine(bool on) => SetThreadExecutionState(on ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED : ES_CONTINUOUS);

        // Windows app+system theme: true = light, false = dark.
        public static bool IsWindowsLight()
        {
            try { return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) ?? 1) != 0; }
            catch { return true; }
        }
        public static void SetWindowsTheme(bool light)
        {
            try
            {
                const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
                Registry.SetValue(key, "AppsUseLightTheme", light ? 1 : 0, RegistryValueKind.DWord);
                Registry.SetValue(key, "SystemUsesLightTheme", light ? 1 : 0, RegistryValueKind.DWord);
                SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "ImmersiveColorSet", 2, 200, out _);
            }
            catch { }
        }

        static void Chord(byte mod1, byte mod2, byte key)
        {
            keybd_event(mod1, 0, 0, UIntPtr.Zero);
            if (mod2 != 0) keybd_event(mod2, 0, 0, UIntPtr.Zero);
            keybd_event(key, 0, 0, UIntPtr.Zero);
            keybd_event(key, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            if (mod2 != 0) keybd_event(mod2, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(mod1, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        // Win+Alt+R — start/stop Game Bar screen recording.
        public static void ToggleRecord() => Chord(VK_LWIN, VK_MENU, VK_R);
        // Win+D — show desktop / restore.
        public static void ShowDesktop() => Chord(VK_LWIN, 0, VK_D);

        public static void Sleep() { try { SetThreadExecutionState(ES_CONTINUOUS); SetSuspendState(false, false, false); } catch { } }
        public static void Shutdown() { try { Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false }); } catch { } }
        public static void Restart() { try { Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false }); } catch { } }
    }
}
