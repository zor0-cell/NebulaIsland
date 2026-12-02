using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace NebulaIsland
{
    // 3D pet as a transparent, click-through overlay strip across the top of the screen,
    // so the pet strolls around near the island bar. Everything is bundled → works offline.
    // NOTE: the island window itself is layered (AllowsTransparency), where WebView2 can't render,
    // so the pet lives in its OWN transparent topmost overlay window.
    static class Pets3D
    {
        static Window win;

        const int GWL_EXSTYLE = -20;
        const int WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

        static void Extract(string res, string dest)
        {
            try { using var s = typeof(IslandWindow).Assembly.GetManifestResourceStream(res); if (s == null) return; using var f = File.Create(dest); s.CopyTo(f); }
            catch { }
        }

        public static bool IsOpen => win != null;

        // Toggle the overlay on/off.
        public static void Toggle(Window owner)
        {
            if (win != null) { try { win.Close(); } catch { } win = null; return; }
            Open(owner);
        }

        static async void Open(Window owner)
        {
            try
            {
                var dir = Path.Combine(Log.Dir, "pets3d");
                Directory.CreateDirectory(dir);
                Extract("pets3d.pets.html", Path.Combine(dir, "pets.html"));
                Extract("pets3d.three.min.js", Path.Combine(dir, "three.min.js"));

                double sw = SystemParameters.PrimaryScreenWidth;
                var wv = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Transparent };
                win = new Window
                {
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Background = Brushes.Transparent,
                    Topmost = true,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    ResizeMode = ResizeMode.NoResize,
                    Focusable = false,
                    Title = "Питомцы острова",
                    Left = 0,
                    Top = 0,
                    Width = sw,
                    Height = 300,
                    Content = wv
                };
                win.SourceInitialized += (s, e) =>
                {
                    try
                    {
                        var h = new WindowInteropHelper(win).Handle;
                        int ex = GetWindowLong(h, GWL_EXSTYLE);
                        SetWindowLong(h, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
                    }
                    catch { }
                };
                win.Closed += (s, e) => { win = null; };
                win.Show();

                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Log.Dir, "webview2"), null);
                await wv.EnsureCoreWebView2Async(env);
                var core = wv.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.SetVirtualHostNameToFolderMapping("pets.local", dir, CoreWebView2HostResourceAccessKind.Allow);
                core.Navigate("https://pets.local/pets.html");
            }
            catch (Exception e)
            {
                try { Log.Write("pets3d " + e.Message); } catch { }
                try { win?.Close(); } catch { }
                win = null;
                MessageBox.Show("Не удалось открыть 3D-питомца: " + e.Message, "Остров Небула", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }
}
