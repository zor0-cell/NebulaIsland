using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NebulaIsland
{
    // New Year mode: snow falls over the whole screen, piles up at the bottom, frost creeps in from the corners,
    // a garland blinks along the top. The window lets every click through.
    public class SnowWindow : Window
    {
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int L, R, T, B; }
        [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
        readonly SnowField field; public SnowField Field => field;
        public readonly bool Fast;
        public IntPtr Handle => new WindowInteropHelper(this).Handle;

        // fast = drawn by the video card through Windows' compositor (no lag).
        // Not fast = classic transparent window: works everywhere but costs CPU, so it runs at 30 fps with less snow.
        public SnowWindow(bool fast)
        {
            Fast = fast;
            WindowStyle = WindowStyle.None; AllowsTransparency = !fast; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; Focusable = false; ResizeMode = ResizeMode.NoResize;
            Left = SystemParameters.VirtualScreenLeft; Top = SystemParameters.VirtualScreenTop;
            // 1px shorter than the screen, otherwise Windows treats it as a full-screen app and the island hides everything
            Width = SystemParameters.VirtualScreenWidth; Height = SystemParameters.VirtualScreenHeight - 1;
            Content = field = new SnowField { Light = !fast };
            SourceInitialized += (s, e) =>
            {
                var h = Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x80000 | 0x80 | 0x08000000); // transparent, layered, toolwindow, noactivate
                if (fast)
                {
                    SetLayeredWindowAttributes(h, 0, 255, 2);
                    var src = HwndSource.FromHwnd(h); if (src?.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
                    var m = new MARGINS { L = -1, R = -1, T = -1, B = -1 }; DwmExtendFrameIntoClientArea(h, ref m);
                }
            };
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t.Tick += (s, e) => { Topmost = false; Topmost = true; }; // keep it above everything; snow never pauses
            t.Start();
            Closed += (s, e) => { t.Stop(); field.Stop(); };
        }

        // ---- self-check for the fast mode: is the screen still visible and clickable through the snow? ----
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        public static System.Drawing.Point[] Probes()
        {
            var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds; var list = new List<System.Drawing.Point>();
            for (int i = 1; i <= 3; i++) for (int j = 1; j <= 3; j++) list.Add(new System.Drawing.Point(b.Left + b.Width * i / 4, b.Top + (int)(b.Height * (0.2 + 0.12 * j))));
            return list.ToArray();
        }
        public static uint[] Sample(System.Drawing.Point[] pts)
        {
            var dc = GetDC(IntPtr.Zero); var r = new uint[pts.Length];
            try { for (int i = 0; i < pts.Length; i++) r[i] = GetPixel(dc, pts[i].X, pts[i].Y); } finally { ReleaseDC(IntPtr.Zero, dc); }
            return r;
        }
        public bool LooksBroken(uint[] before)
        {
            var pts = Probes();
            int blocked = 0; foreach (var p in pts) if (GetAncestor(WindowFromPoint(p), 2) == Handle) blocked++;
            if (blocked > 0) return true;
            var after = Sample(pts); int turnedBlack = 0;
            for (int i = 0; i < pts.Length; i++) if ((after[i] & 0xFFFFFF) == 0 && (before[i] & 0xFFFFFF) != 0) turnedBlack++;
            return turnedBlack >= 6;
        }
    }

    public partial class SnowField : FrameworkElement
    {
        struct Flake { public double X, Y, R, V, Phase, Sway, Spin; public bool Star; }
        readonly List<Flake> flakes = new(); readonly Random rnd = new();
        double[] pile; const double Col = 6; double t; DateTime start = DateTime.Now, lastFrame = DateTime.Now;
        System.Drawing.Point lastMouse; int lastMouseX;
        readonly List<(double x, double y, double vx, double vy, double life)> puffs = new();
        static readonly Brush FlakeBrush = Freeze(new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)));
        static readonly Pen StarPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)), 0.9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        static readonly Pen Wire = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(200, 30, 60, 30)), 2));
        static readonly Color[] Bulbs = { Color.FromRgb(255, 60, 70), Color.FromRgb(255, 200, 60), Color.FromRgb(70, 220, 110), Color.FromRgb(80, 160, 255), Color.FromRgb(255, 120, 220) };
        static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

        // ---- snowplow ----
        double plowX = double.NaN, plowHeap, lastPlow = -999; public event Action<string> Notice;
        public void CallPlow() { if (double.IsNaN(plowX)) { plowX = -90; plowHeap = 0; lastPlow = t; Notice?.Invoke("plow"); } }

        // ---- Santa: flies across now and then ----
        double santaX = double.NaN, santaY, santaDir = 1, nextSanta = 90 + new Random().NextDouble() * 120;
        readonly List<(double x, double y, double life)> sparks = new();
        public void CallSanta()
        {
            if (!double.IsNaN(santaX)) return;
            santaDir = rnd.NextDouble() < 0.5 ? 1 : -1;
            santaX = santaDir > 0 ? -160 : ActualWidth + 160;
            santaY = ActualHeight * (0.12 + rnd.NextDouble() * 0.25);
            Notice?.Invoke("santa");
        }

        // ---- snowmen ----
        class Snowman { public double X, Born, Size, Wave, Broken = -1, Dir = 1; public bool Hat; public Color Scarf; }
        readonly List<Snowman> snowmen = new();
        static readonly Color[] Scarves = { Color.FromRgb(230, 50, 60), Color.FromRgb(40, 140, 255), Color.FromRgb(60, 190, 90), Color.FromRgb(255, 170, 30), Color.FromRgb(170, 80, 230) };
        /// <summary>Builds a snowman from the pile. Returns null on success or the reason it can't.</summary>
        int pendingMen;
        public int DestroyAll() { int n = 0; foreach (var m in snowmen) if (m.Broken < 0 && t - m.Born > 3.4) { Break(m, rnd.NextDouble() < .5 ? -1 : 1); n++; } return n; }
        void Break(Snowman m, double dir)
        {
            m.Broken = t; m.Dir = dir;
            double g = GroundAt(m.X);
            for (int i = 0; i < 26 && puffs.Count < 260; i++) puffs.Add((m.X + (rnd.NextDouble() - .5) * 24 * m.Size, g - rnd.NextDouble() * 50 * m.Size, (rnd.NextDouble() - .5) * 140 + dir * 60, -60 - rnd.NextDouble() * 160, 1));
            int c = Math.Clamp((int)(m.X / Col), 0, pile.Length - 1); // its snow falls back onto the pile
            for (int i = Math.Max(0, c - 4); i < Math.Min(pile.Length, c + 5); i++) pile[i] += 6 * m.Size * (1 - Math.Abs(i - c) / 5.0);
        }
        public string BuildSnowman()
        {
            if (pile == null) { pendingMen++; return null; }
            if (snowmen.Count >= 8) snowmen.RemoveAt(0);
            int best = -1; double bestH = 0;
            for (int k = 0; k < 40; k++)
            {
                int c = rnd.Next(8, pile.Length - 8);
                if (snowmen.Exists(m => Math.Abs(m.X - c * Col) < 50)) continue;
                if (best < 0 || pile[c] > bestH) { bestH = pile[c]; best = c; }
            }
            if (best < 0) best = rnd.Next(8, pile.Length - 8);
            for (int i = Math.Max(0, best - 10); i < Math.Min(pile.Length, best + 11); i++) pile[i] *= 0.55 + 0.04 * Math.Abs(i - best);
            snowmen.Add(new Snowman { X = best * Col, Born = t, Size = 0.48 + rnd.NextDouble() * 0.17, Wave = rnd.NextDouble() * 6, Hat = rnd.NextDouble() < 0.6, Scarf = Scarves[rnd.Next(Scarves.Length)] });
            return null;
        }
        double GroundAt(double x) { int c = Math.Clamp((int)(x / Col), 0, pile.Length - 1); return ActualHeight - pile[c]; }

        public bool Light; double frameAcc;
        static readonly Brush PileBrush = Freeze(new LinearGradientBrush(Color.FromArgb(250, 255, 255, 255), Color.FromArgb(250, 200, 220, 245), 90));
        static readonly Pen PilePen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(120, 170, 200, 240)), 1.5));
        static readonly Brush Gold = Freeze(new SolidColorBrush(Color.FromRgb(255, 215, 90)));
        Brush frostBrush; double frostLevel = -1;

        public SnowField()
        {
            IsHitTestVisible = false;
            CompositionTarget.Rendering += Tick;
        }
        public void Stop() => CompositionTarget.Rendering -= Tick;

        Flake NewFlake(bool anywhere)
        {
            var big = rnd.NextDouble() < 0.12;
            return new Flake
            {
                X = rnd.NextDouble() * ActualWidth, Y = anywhere ? rnd.NextDouble() * ActualHeight : -10 - rnd.NextDouble() * 60,
                R = big ? 1.8 + rnd.NextDouble() * 1.4 : 0.6 + rnd.NextDouble() * 1.1, V = 30 + rnd.NextDouble() * 50,
                Phase = rnd.NextDouble() * 6.28, Sway = 10 + rnd.NextDouble() * 25, Star = big, Spin = rnd.NextDouble() * 6
            };
        }

        void Tick(object s, EventArgs e)
        {
            if (ActualWidth < 10 || Visibility != Visibility.Visible) return;
            var now = DateTime.Now; double dt = Math.Min(0.1, (now - lastFrame).TotalSeconds);
            if (Light) { frameAcc += dt; lastFrame = now; if (frameAcc < 1 / 30.0) return; dt = Math.Min(0.1, frameAcc); frameAcc = 0; } else lastFrame = now;
            t += dt;
            if (pile == null) { pile = new double[(int)(ActualWidth / Col) + 2]; for (int i = 0; i < (Light ? 140 : 230); i++) flakes.Add(NewFlake(true)); }
            while (pendingMen > 0) { pendingMen--; BuildSnowman(); }
            double minutes = (now - start).TotalMinutes;
            double maxPile = ActualHeight * Math.Min(0.30, 0.04 + minutes * 0.025); // grows slowly: about a third of the screen after ~10 minutes
            int want = (int)(Math.Min(380, 230 + minutes * 15) * (Light ? 0.6 : 1));
            while (flakes.Count < want) flakes.Add(NewFlake(false));

            for (int i = 0; i < flakes.Count; i++)
            {
                var f = flakes[i];
                f.Y += f.V * dt * (f.Star ? 0.8 : 1); f.X += Math.Sin(t * 1.2 + f.Phase) * f.Sway * dt; f.Spin += dt;
                int c = Math.Clamp((int)(f.X / Col), 0, pile.Length - 1);
                if (f.Y >= ActualHeight - pile[c])
                {
                    if (pile[c] < maxPile) { pile[c] += f.R * 1.6; if (c > 0) pile[c - 1] += f.R * 0.6; if (c < pile.Length - 1) pile[c + 1] += f.R * 0.6; }
                    f = NewFlake(false);
                }
                if (f.X < -20) f.X += ActualWidth + 40; if (f.X > ActualWidth + 20) f.X -= ActualWidth + 40;
                flakes[i] = f;
            }
            // settle: snow slides so the pile stays smooth
            for (int k = 0; k < 2; k++)
                for (int i = 1; i < pile.Length - 1; i++) { var avg = (pile[i - 1] + pile[i + 1]) / 2; pile[i] += (avg - pile[i]) * 0.08; }

            // the mouse can dig through the snow
            try
            {
                var m = System.Windows.Forms.Control.MousePosition; var p = PointFromScreen(new Point(m.X, m.Y));
                double speed = Math.Abs(m.X - lastMouse.X) + Math.Abs(m.Y - lastMouse.Y); lastMouse = m;
                int c = (int)(p.X / Col);
                if (speed > 10)
                    foreach (var sm in snowmen)
                    {
                        if (sm.Broken >= 0 || t - sm.Born < 3.4) continue;
                        double gy = GroundAt(sm.X);
                        if (Math.Abs(p.X - sm.X) < 22 * sm.Size && p.Y > gy - 80 * sm.Size && p.Y < gy + 6) Break(sm, m.X >= lastMouseX ? 1 : -1);
                    }
                lastMouseX = m.X;
                if (speed > 6 && c >= 0 && c < pile.Length && p.Y > ActualHeight - pile[c] - 10)
                    for (int i = Math.Max(0, c - 6); i < Math.Min(pile.Length, c + 7); i++)
                    {
                        var take = Math.Min(pile[i], 6 * (1 - Math.Abs(i - c) / 7.0)); pile[i] -= take;
                        if (take > 2 && puffs.Count < 200) puffs.Add((i * Col, ActualHeight - pile[i], (rnd.NextDouble() - .5) * 160, -60 - rnd.NextDouble() * 140, 1));
                    }
            }
            catch { }
            for (int i = puffs.Count - 1; i >= 0; i--)
            {
                var q = puffs[i]; q.vy += 300 * dt; q.x += q.vx * dt; q.y += q.vy * dt; q.life -= dt * 1.2;
                if (q.life <= 0) puffs.RemoveAt(i); else puffs[i] = q;
            }

            // a snowplow comes when there is a lot of snow
            double fill = 0; foreach (var v in pile) fill += v; fill /= pile.Length;
            if (double.IsNaN(plowX) && fill > ActualHeight * 0.10 && t - lastPlow > 60) CallPlow();
            if (!double.IsNaN(plowX))
            {
                plowX += 120 * dt;
                double blade = plowX + 64;
                int c0 = Math.Max(0, (int)((plowX - 10) / Col)), c1 = Math.Min(pile.Length - 1, (int)(blade / Col));
                for (int i = c0; i <= c1; i++) { if (pile[i] > 3) { plowHeap += (pile[i] - 3) * 0.04; pile[i] = 3; } }
                plowHeap = Math.Min(plowHeap, 70);
                if (rnd.NextDouble() < 0.45 && puffs.Count < 220) puffs.Add((blade + 4, ActualHeight - 6 - plowHeap * 0.2, 40 + rnd.NextDouble() * 110, -80 - rnd.NextDouble() * 110, 1));
                if (plowX > ActualWidth + 60) plowX = double.NaN;
            }
            if (double.IsNaN(santaX) && t > nextSanta) { CallSanta(); nextSanta = t + 300 + rnd.NextDouble() * 600; } // every 5-15 minutes
            if (!double.IsNaN(santaX))
            {
                santaX += santaDir * 170 * dt;
                if (rnd.NextDouble() < 0.6) sparks.Add((santaX - santaDir * 8, SantaBob() + 4 + rnd.NextDouble() * 6, 1));
                if (santaX < -200 || santaX > ActualWidth + 200) santaX = double.NaN;
            }
            for (int i = sparks.Count - 1; i >= 0; i--) { var q = sparks[i]; q.life -= dt * 0.8; q.y += dt * 12; if (q.life <= 0) sparks.RemoveAt(i); else sparks[i] = q; }
            InvalidateVisual();
        }
        double SantaBob() => santaY + Math.Sin(t * 1.6) * 14;

        protected override void OnRender(DrawingContext dc)
        {
            if (pile == null) return;
            double W = ActualWidth, H = ActualHeight, minutes = (DateTime.Now - start).TotalMinutes;

            // frost from the corners
            var frost = Math.Round(Math.Min(0.55, minutes * 0.05), 2);
            if (frost > 0.01)
            {
                if (frost != frostLevel)
                {
                    frostLevel = frost;
                    var g = new RadialGradientBrush { GradientOrigin = new Point(.5, .5), Center = new Point(.5, .5), RadiusX = .75, RadiusY = .75 };
                    g.GradientStops.Add(new GradientStop(Color.FromArgb(0, 220, 240, 255), .55));
                    g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(frost * 200), 225, 240, 255), 1));
                    g.Freeze(); frostBrush = g;
                }
                dc.DrawRectangle(frostBrush, null, new Rect(0, 0, W, H));
            }

            // falling snow
            foreach (var f in flakes)
            {
                if (!f.Star) { dc.DrawEllipse(FlakeBrush, null, new Point(f.X, f.Y), f.R, f.R); continue; }
                for (int a = 0; a < 3; a++)
                {
                    double ang = f.Spin * 0.6 + a * Math.PI / 3, dx = Math.Cos(ang) * f.R * 1.5, dy = Math.Sin(ang) * f.R * 1.5;
                    dc.DrawLine(StarPen, new Point(f.X - dx, f.Y - dy), new Point(f.X + dx, f.Y + dy));
                }
            }

            // snow pile at the bottom
            var ground = new StreamGeometry();
            using (var ctx = ground.Open())
            {
                ctx.BeginFigure(new Point(0, H), true, true);
                for (int i = 0; i < pile.Length; i++) ctx.LineTo(new Point(i * Col, H - pile[i]), true, true);
                ctx.LineTo(new Point(W, H), true, true);
            }
            ground.Freeze();
            dc.DrawGeometry(PileBrush, PilePen, ground);
            // sparkles on the pile
            for (int i = 3; i < pile.Length; i += 9)
            {
                double tw = Math.Sin(t * 4 + i * 1.3); if (tw < 0.85 || pile[i] < 8) continue;
                dc.DrawEllipse(Brushes.White, null, new Point(i * Col, H - pile[i] + 5), 1.6, 1.6);
            }
            foreach (var q in sparks) { dc.PushOpacity(q.life); dc.DrawEllipse(Gold, null, new Point(q.x, q.y), 1.3, 1.3); dc.Pop(); }
            snowmen.RemoveAll(m => m.Broken >= 0 && t - m.Broken > 3.3);
            foreach (var m in snowmen) DrawSnowman(dc, m);
            if (!double.IsNaN(plowX)) { dc.PushTransform(new ScaleTransform(0.32, 0.32, plowX, H)); DrawPlow(dc, plowX, H); dc.Pop(); }
            if (!double.IsNaN(santaX)) DrawSanta(dc);
            foreach (var q in puffs) { dc.PushOpacity(q.life); dc.DrawEllipse(FlakeBrush, null, new Point(q.x, q.y), 1.4, 1.4); dc.Pop(); }
        }
    }

    public partial class SnowField
    {
        static readonly Pen Outline = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(90, 120, 150, 190)), 1));
        static readonly Brush SnowBall = Freeze(new RadialGradientBrush(Color.FromRgb(255, 255, 255), Color.FromRgb(205, 222, 245)) { GradientOrigin = new Point(.35, .3) });
        static readonly Brush Coal = Freeze(new SolidColorBrush(Color.FromRgb(30, 30, 36)));
        static readonly Pen Stick = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(110, 70, 40)), 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

        void DrawSnowman(DrawingContext dc, Snowman m)
        {
            double age = t - m.Born, k = m.Size, x = m.X, g = GroundAt(x) + 4;
            if (m.Broken >= 0) { DrawBroken(dc, m, g); return; }
            double Stage(double from, double len) => Math.Clamp((age - from) / len, 0, 1);
            double Pop(double v) => v <= 0 ? 0 : 1 + Math.Sin(v * Math.PI) * 0.15 * (1 - v); // small bounce
            double r1 = 20 * k, r2 = 14 * k, r3 = 10 * k;
            double s1 = Stage(0, 0.9), s2 = Stage(0.9, 0.7), s3 = Stage(1.6, 0.6), face = Stage(2.2, 0.5), extra = Stage(2.6, 0.8);
            if (s1 <= 0) return;
            // bottom ball rolls in from the side
            double roll = (1 - s1) * 60;
            double y1 = g - r1 * s1;
            dc.DrawEllipse(SnowBall, Outline, new Point(x - roll, y1), r1 * s1, r1 * s1 * 0.95);
            double y2 = y1 - r1 * 0.85 - r2 * 0.75 + (1 - s2) * -30;
            if (s2 > 0)
            {
                // arms
                if (extra > 0)
                {
                    double wave = Math.Sin(t * 3 + m.Wave) * 0.35 * extra;
                    dc.DrawLine(Stick, new Point(x - r2 * 0.9, y2), new Point(x - r2 * 0.9 - 16 * k * extra, y2 - 10 * k * extra));
                    dc.DrawLine(Stick, new Point(x + r2 * 0.9, y2), new Point(x + r2 * 0.9 + 15 * k * extra, y2 - (14 + wave * 20) * k * extra));
                }
                var p2 = Pop(s2);
                dc.DrawEllipse(SnowBall, Outline, new Point(x, y2), r2 * p2, r2 * p2 * 0.95);
                if (face > 0) for (int i = 0; i < 3; i++) dc.DrawEllipse(Coal, null, new Point(x, y2 - r2 * 0.45 + i * r2 * 0.45), 1.6 * k * face, 1.6 * k * face);
            }
            double y3 = y2 - r2 * 0.85 - r3 * 0.8 + (1 - s3) * -30;
            if (s3 > 0)
            {
                var p3 = Pop(s3);
                dc.DrawEllipse(SnowBall, Outline, new Point(x, y3), r3 * p3, r3 * p3 * 0.95);
                if (face > 0)
                {
                    dc.DrawEllipse(Coal, null, new Point(x - r3 * 0.35, y3 - r3 * 0.15), 1.5 * k, 1.5 * k);
                    dc.DrawEllipse(Coal, null, new Point(x + r3 * 0.35, y3 - r3 * 0.15), 1.5 * k, 1.5 * k);
                    var nose = new StreamGeometry();
                    using (var c = nose.Open()) { c.BeginFigure(new Point(x, y3 + r3 * 0.05), true, true); c.LineTo(new Point(x + 11 * k * face, y3 + r3 * 0.2), true, true); c.LineTo(new Point(x, y3 + r3 * 0.32), true, true); }
                    dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(255, 130, 30)), null, nose);
                    for (int i = -2; i <= 2; i++) dc.DrawEllipse(Coal, null, new Point(x + i * r3 * 0.18, y3 + r3 * 0.5 - Math.Abs(i) * -0.5 - (2 - Math.Abs(i)) * 0.8), 0.9 * k, 0.9 * k);
                }
                if (extra > 0)
                {
                    // scarf
                    var sc = new SolidColorBrush(Color.FromArgb((byte)(255 * extra), m.Scarf.R, m.Scarf.G, m.Scarf.B));
                    dc.DrawRoundedRectangle(sc, null, new Rect(x - r3 * 1.05, y3 + r3 * 0.75, r3 * 2.1, 4.5 * k), 2, 2);
                    dc.DrawRoundedRectangle(sc, null, new Rect(x + r3 * 0.3, y3 + r3 * 0.75, 4.5 * k, 12 * k + Math.Sin(t * 2 + m.Wave) * 1.5), 2, 2);
                    // hat or earmuffs
                    if (m.Hat)
                    {
                        var hb = new SolidColorBrush(Color.FromArgb((byte)(255 * extra), 25, 25, 32));
                        dc.DrawRectangle(hb, null, new Rect(x - r3 * 1.05, y3 - r3 * 0.95, r3 * 2.1, 3 * k));
                        dc.DrawRectangle(hb, null, new Rect(x - r3 * 0.65, y3 - r3 * 0.95 - 12 * k, r3 * 1.3, 12 * k));
                        dc.DrawRectangle(sc, null, new Rect(x - r3 * 0.65, y3 - r3 * 0.95 - 4 * k, r3 * 1.3, 2.5 * k));
                    }
                    else
                    {
                        dc.DrawEllipse(sc, null, new Point(x, y3 - r3 * 1.05), r3 * 0.55, r3 * 0.45);
                        dc.DrawEllipse(Brushes.White, null, new Point(x, y3 - r3 * 1.5), 3 * k, 3 * k);
                    }
                }
            }
        }

        void DrawBroken(DrawingContext dc, Snowman m, double g)
        {
            double a = t - m.Broken, k = m.Size, x = m.X, d = m.Dir;
            double r1 = 20 * k, r2 = 14 * k, r3 = 10 * k;
            double fade = Math.Clamp(3.2 - a, 0, 1);
            dc.PushOpacity(fade);
            // bottom ball crumbles into a heap
            double crumble = Math.Clamp(a / 0.6, 0, 1);
            dc.DrawEllipse(SnowBall, Outline, new Point(x, g - r1 * (1 - crumble * 0.65)), r1 * (1 + crumble * 0.35), r1 * (1 - crumble * 0.65));
            // middle ball and head fly off and roll on the ground
            double Fall(double startY, double r, double tt) { double y = startY + 260 * tt * tt; double floor = g - r; if (y > floor) y = floor - Math.Abs(Math.Sin(tt * 9)) * 6 * Math.Exp(-tt * 3); return y; }
            double y2 = Fall(g - r1 * 1.7 - r2 * 0.75, r2, a), x2 = x + d * (45 * k) * Math.Min(1, a * 1.6);
            dc.DrawEllipse(SnowBall, Outline, new Point(x2, y2), r2, r2 * 0.95);
            double y3 = Fall(g - r1 * 1.7 - r2 * 1.6 - r3 * 0.8, r3, a), x3 = x + d * (95 * k) * Math.Min(1, a * 1.2);
            dc.DrawEllipse(SnowBall, Outline, new Point(x3, y3), r3, r3 * 0.95);
            double spin = a * 7 * d;
            dc.DrawEllipse(Coal, null, new Point(x3 + Math.Cos(spin) * r3 * .4, y3 + Math.Sin(spin) * r3 * .4), 1.4 * k, 1.4 * k);
            dc.DrawEllipse(Coal, null, new Point(x3 + Math.Cos(spin + 1.2) * r3 * .4, y3 + Math.Sin(spin + 1.2) * r3 * .4), 1.4 * k, 1.4 * k);
            // carrot, hat and sticks fall separately
            double cy = Fall(g - r1 * 1.7 - r2 * 1.6 - r3 * 0.6, 2, a * 0.9), cx = x - d * 30 * k * Math.Min(1, a * 1.4);
            dc.PushTransform(new RotateTransform(a * 400 * d * Math.Max(0, 1 - a / 1.2), cx, cy));
            var nose = new StreamGeometry(); using (var c = nose.Open()) { c.BeginFigure(new Point(cx, cy - 2 * k), true, true); c.LineTo(new Point(cx + 11 * k, cy), true, true); c.LineTo(new Point(cx, cy + 2 * k), true, true); }
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(255, 130, 30)), null, nose); dc.Pop();
            dc.DrawLine(Stick, new Point(x - 20 * k, g - 2), new Point(x - 4 * k, g - 9 * k));
            dc.DrawLine(Stick, new Point(x + 26 * k * d, g - 1), new Point(x + 10 * k * d, g - 6 * k));
            if (m.Hat)
            {
                double hy = Fall(g - r1 * 1.7 - r2 * 1.6 - r3 * 2.2, 4 * k, a * 0.8), hx = x + d * 70 * k * Math.Min(1, a);
                dc.PushTransform(new RotateTransform(Math.Min(90, a * 160) * d, hx, hy));
                var hb = new SolidColorBrush(Color.FromRgb(25, 25, 32));
                dc.DrawRectangle(hb, null, new Rect(hx - r3, hy, r3 * 2, 3 * k)); dc.DrawRectangle(hb, null, new Rect(hx - r3 * .65, hy - 12 * k, r3 * 1.3, 12 * k));
                dc.Pop();
            }
            dc.Pop();
        }

        static Brush VGrad(Color top, Color bottom) => Freeze(new LinearGradientBrush(top, bottom, 90));
        static readonly Brush FurB = VGrad(Color.FromRgb(196, 132, 78), Color.FromRgb(120, 72, 38));
        static readonly Brush FurDark = Freeze(new SolidColorBrush(Color.FromRgb(92, 56, 30)));
        static readonly Brush Belly = Freeze(new SolidColorBrush(Color.FromRgb(236, 214, 178)));
        static readonly Brush Antler = Freeze(new SolidColorBrush(Color.FromRgb(214, 190, 150)));
        static readonly Brush CoatB = VGrad(Color.FromRgb(232, 40, 48), Color.FromRgb(150, 14, 26));
        static readonly Brush SleighB = VGrad(Color.FromRgb(190, 20, 35), Color.FromRgb(105, 8, 20));
        static readonly Brush GoldB = VGrad(Color.FromRgb(255, 226, 120), Color.FromRgb(196, 140, 30));
        static readonly Brush Skin = Freeze(new SolidColorBrush(Color.FromRgb(246, 206, 178)));
        static readonly Brush Cheek = Freeze(new SolidColorBrush(Color.FromArgb(150, 240, 110, 110)));
        static readonly Brush Beard = Freeze(new RadialGradientBrush(Color.FromRgb(255, 255, 255), Color.FromRgb(222, 226, 236)));
        static readonly Brush Black = Freeze(new SolidColorBrush(Color.FromRgb(28, 24, 26)));
        static readonly Brush BagB = VGrad(Color.FromRgb(150, 104, 62), Color.FromRgb(98, 62, 32));
        static readonly Pen Rein = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(120, 40, 30)), 1.1));
        static readonly Dictionary<string, Geometry> geoCache = new();
        static Geometry G(string d) { if (!geoCache.TryGetValue(d, out var g)) geoCache[d] = g = Freeze(Geometry.Parse(d)); return g; }

        void Leg(DrawingContext dc, Point hip, double swing, double knee, Brush b)
        {
            var k = new Point(hip.X + Math.Sin(swing) * 9, hip.Y + Math.Cos(swing) * 9);
            var f = new Point(k.X + Math.Sin(swing + knee) * 9, k.Y + Math.Cos(swing + knee) * 9);
            var pen = new Pen(b, 3.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(pen, hip, k); dc.DrawLine(new Pen(b, 2.4) { EndLineCap = PenLineCap.Round }, k, f);
            dc.DrawEllipse(Black, null, f, 1.8, 1.4);
        }

        void DrawDeer(DrawingContext dc, double x, double y, double ph, bool rudolph)
        {
            double run = t * 9 + ph, s = Math.Sin(run);
            dc.PushTransform(new TranslateTransform(x, y + Math.Sin(run * 2) * 1.6)); // galloping bob
            x = 0; y = 0;
            // far legs (darker), then body, then near legs
            Leg(dc, new Point(x - 11, y + 4), 0.9 * s + 0.3, -0.6, FurDark);
            Leg(dc, new Point(x + 11, y + 4), -0.9 * s - 0.2, 0.7, FurDark);
            dc.DrawEllipse(Freeze(new SolidColorBrush(Color.FromRgb(240, 240, 240))), null, new Point(x - 19, y - 4), 3, 2.2); // tail
            dc.DrawGeometry(FurB, null, G($"M-18,0 C-18,-9 -6,-10 6,-9 C16,-8 19,-2 17,4 C12,9 -12,9 -18,0Z"));
            dc.DrawEllipse(Belly, null, new Point(x, y + 4), 10, 3);
            // harness with a bell
            dc.DrawRectangle(Freeze(new SolidColorBrush(Color.FromRgb(170, 25, 35))), null, new Rect(x + 4, y - 9, 3.2, 16));
            dc.DrawEllipse(GoldB, null, new Point(x + 5.6, y + 7.5), 2.2, 2.2);
            Leg(dc, new Point(x - 12, y + 4), -0.9 * s + 0.2, -0.7, FurB);
            Leg(dc, new Point(x + 12, y + 4), 0.9 * s - 0.3, 0.8, FurB);
            // neck + head
            dc.DrawGeometry(FurB, null, G($"M11,-6 C15,-14 18,-19 22,-21 L26,-15 C22,-11 20,-4 17,1Z"));
            dc.DrawGeometry(FurB, null, G($"M19,-22 C22,-27 30,-25 34,-19 C35,-16 31,-14 27,-15 C23,-15 19,-17 19,-22Z"));
            dc.DrawEllipse(Belly, null, new Point(x + 31, y - 17.5), 3.5, 2.4);
            dc.DrawGeometry(FurDark, null, G($"M21,-24 L16,-27 L20,-21Z")); // ear
            dc.DrawEllipse(Black, null, new Point(x + 26.5, y - 21), 1.3, 1.3);
            dc.DrawEllipse(Brushes.White, null, new Point(x + 26.9, y - 21.4), 0.4, 0.4);
            // antlers
            var ant = new Pen(Antler, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, ant, G($"M22,-25 C20,-31 16,-34 12,-36 M18,-32 L19,-38 M15,-34 L13,-40"));
            dc.DrawGeometry(null, ant, G($"M25,-25 C25,-31 22,-35 20,-39 M23,-32 L27,-37"));
            // nose
            if (rudolph)
            {
                bool on = ((int)(t * 3)) % 2 == 0;
                if (on) dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(210, 255, 50, 50), Color.FromArgb(0, 255, 50, 50)), null, new Point(x + 34.5, y - 19), 9, 9);
                dc.DrawEllipse(new RadialGradientBrush(Color.FromRgb(255, 120, 110), Color.FromRgb(220, 20, 30)), null, new Point(x + 34.5, y - 19), 2.6, 2.6);
            }
            else dc.DrawEllipse(Black, null, new Point(x + 34, y - 19), 1.7, 1.4);
            dc.Pop();
        }

        void DrawSanta(DrawingContext dc)
        {
            dc.PushTransform(new TranslateTransform(santaX, SantaBob()));
            dc.PushTransform(new ScaleTransform(santaDir * 0.42, 0.42));
            dc.PushTransform(new RotateTransform(Math.Sin(t * 1.6 + 1) * 3)); // gentle tilt with the flight
            // reins from Santa's hands to every deer
            for (int i = 0; i < 4; i++)
            {
                double rx = 92 + (i / 2) * 50 + (i % 2) * 8, ry = -6 + Math.Sin(t * 9 + i) * 1.5;
                var rg = new StreamGeometry(); using (var c = rg.Open()) { c.BeginFigure(new Point(48, -27), false, false); c.QuadraticBezierTo(new Point((48 + rx) / 2, ry + 6), new Point(rx + 4, ry - 8), true, true); }
                dc.DrawGeometry(null, Rein, rg);
            }
            DrawDeer(dc, 150, -6, 1.2, true);
            DrawDeer(dc, 100, -2, 0, false);
            // gift bag with presents
            dc.DrawGeometry(BagB, null, G("M-34,-10 C-40,-30 -30,-46 -14,-44 C-2,-46 4,-30 -2,-10Z"));
            dc.DrawRectangle(Freeze(new SolidColorBrush(Color.FromRgb(60, 170, 90))), null, new Rect(-30, -50, 11, 10));
            dc.DrawRectangle(GoldB, null, new Rect(-25.5, -50, 2, 10));
            dc.DrawRectangle(Freeze(new SolidColorBrush(Color.FromRgb(70, 120, 230))), null, new Rect(-17, -54, 10, 13));
            dc.DrawRectangle(Brushes.White, null, new Rect(-12.8, -54, 1.8, 13));
            // Santa: body, belt, arms, head
            dc.DrawGeometry(CoatB, null, G("M6,-14 C4,-34 14,-44 26,-44 C38,-44 44,-32 42,-14Z"));
            dc.DrawRectangle(Brushes.White, null, new Rect(22, -42, 4.5, 28)); // fur stripe
            dc.DrawRectangle(Black, null, new Rect(7, -24, 35, 4.5));
            dc.DrawRectangle(GoldB, null, new Rect(21, -25, 7, 6.5)); dc.DrawRectangle(Black, null, new Rect(23, -23.5, 3, 3.5));
            dc.DrawGeometry(CoatB, null, G("M34,-38 C42,-36 46,-32 48,-27 L42,-24 C40,-28 37,-31 32,-32Z")); // arm
            dc.DrawRectangle(Brushes.White, null, new Rect(41, -29, 6, 4));
            dc.DrawEllipse(Black, null, new Point(48, -26), 3.6, 3.2); // glove
            dc.DrawEllipse(Skin, null, new Point(28, -52), 8.5, 8.5);
            dc.DrawEllipse(Cheek, null, new Point(32.5, -50), 2.6, 1.8);
            dc.DrawEllipse(Black, null, new Point(31, -54), 1.1, 1.3);
            dc.DrawEllipse(Freeze(new SolidColorBrush(Color.FromRgb(240, 160, 140))), null, new Point(35, -51.5), 2.2, 1.8); // nose
            dc.DrawGeometry(Beard, null, G("M20,-50 C18,-40 24,-33 31,-33 C38,-34 42,-40 40,-48 C38,-46 34,-45 31,-46 C27,-45 23,-46 20,-50Z"));
            dc.DrawGeometry(Brushes.White, null, G("M27,-48 C29,-50 32,-50 33,-48 C35,-50 38,-50 39,-48 C37,-45 33,-46 33,-46 C31,-45 28,-45 27,-48Z")); // mustache
            dc.DrawGeometry(CoatB, null, G("M19,-56 C20,-66 30,-69 37,-64 C42,-61 44,-56 46,-52 L43,-50 C40,-55 36,-58 30,-58Z")); // hat
            dc.DrawEllipse(Brushes.White, null, new Point(45, -50), 3.2, 3.2);
            dc.DrawGeometry(Brushes.White, null, G("M18,-58 C24,-61 32,-61 38,-58 L37,-54 C31,-57 24,-57 19,-54Z"));
            // sleigh: curved body, gold scroll, high back, runners with a curl
            dc.DrawGeometry(SleighB, new Pen(GoldB, 1.2), G("M-40,-30 C-44,-12 -36,0 -18,0 L46,0 C58,0 62,-10 58,-18 C55,-23 49,-21 50,-15 C51,-11 46,-11 44,-14 L36,-14 L-28,-14 C-30,-22 -32,-28 -40,-30Z"));
            dc.DrawGeometry(null, new Pen(GoldB, 1.4), G("M-30,-8 C-20,-12 -10,-4 0,-8 C10,-12 20,-4 30,-8"));
            dc.DrawEllipse(GoldB, null, new Point(54, -16), 2, 2);
            var runner = new Pen(GoldB, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, runner, G("M-34,10 L56,10 C66,10 70,4 66,-2 C64,-5 60,-3 61,0"));
            dc.DrawLine(new Pen(GoldB, 2), new Point(-16, 0), new Point(-16, 10)); dc.DrawLine(new Pen(GoldB, 2), new Point(36, 0), new Point(36, 10));
            dc.Pop(); dc.Pop(); dc.Pop();
        }

        void DrawPlow(DrawingContext dc, double x, double H)
        {
            double gy = H - 2; // wheels on the ground
            var body = new SolidColorBrush(Color.FromRgb(255, 140, 20)); var dark = new SolidColorBrush(Color.FromRgb(40, 40, 48));
            // pushed snow in front of the blade
            dc.DrawEllipse(SnowBall, null, new Point(x + 214, gy - 8), 18 + plowHeap * 0.5, 10 + plowHeap * 0.5);
            // body + cab
            dc.DrawRoundedRectangle(body, null, new Rect(x, gy - 58, 150, 40), 6, 6);
            dc.DrawRoundedRectangle(body, null, new Rect(x + 92, gy - 92, 62, 40), 8, 8);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(150, 210, 255)), null, new Rect(x + 106, gy - 86, 42, 22), 4, 4);
            dc.DrawRectangle(dark, null, new Rect(x + 4, gy - 30, 146, 6));
            for (int i = 0; i < 4; i++) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(255, 220, 60)), null, new Rect(x + 8 + i * 20, gy - 52, 10, 4));
            // driver
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(240, 200, 170)), null, new Point(x + 122, gy - 73), 6, 6);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(220, 40, 50)), null, new Rect(x + 116, gy - 82, 12, 4));
            // blinking light
            bool on = ((int)(t * 4)) % 2 == 0;
            dc.DrawRectangle(dark, null, new Rect(x + 116, gy - 98, 14, 6));
            if (on) dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(220, 255, 190, 40), Color.FromArgb(0, 255, 190, 40)), null, new Point(x + 123, gy - 98), 22, 22);
            dc.DrawEllipse(new SolidColorBrush(on ? Color.FromRgb(255, 200, 50) : Color.FromRgb(160, 110, 20)), null, new Point(x + 123, gy - 99), 5, 4);
            // blade
            var bl = new StreamGeometry();
            using (var c = bl.Open()) { c.BeginFigure(new Point(x + 160, gy - 48), true, true); c.LineTo(new Point(x + 200, gy - 54), true, true); c.QuadraticBezierTo(new Point(x + 186, gy - 24), new Point(x + 204, gy), true, true); c.LineTo(new Point(x + 160, gy), true, true); }
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(255, 210, 40)), new Pen(dark, 1.5), bl);
            dc.DrawRectangle(dark, null, new Rect(x + 150, gy - 36, 12, 6));
            // wheels
            foreach (var wx in new[] { 28.0, 120.0 })
            {
                dc.DrawEllipse(dark, null, new Point(x + wx, gy - 14), 15, 15);
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(140, 140, 150)), null, new Point(x + wx, gy - 14), 6, 6);
                var a = t * 9; dc.DrawLine(new Pen(dark, 2), new Point(x + wx + Math.Cos(a) * 5, gy - 14 + Math.Sin(a) * 5), new Point(x + wx - Math.Cos(a) * 5, gy - 14 - Math.Sin(a) * 5));
            }
        }
    }

    static class DcExt
    {
        public static void DrawArc(this DrawingContext dc, Pen p, Point a, Point b)
        {
            var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(a, false, false); c.QuadraticBezierTo(new Point(b.X + 2, a.Y), b, true, true); }
            dc.DrawGeometry(null, p, g);
        }
    }

    public partial class IslandWindow
    {
        SnowWindow snow;
        void SetNewYear(bool on)
        {
            S.NewYear = on; S.Save();
            if (on && snow == null) { OpenSnow(S.SnowFast != false); snow.Field.Notice += k => Dispatcher.BeginInvoke(new Action(() => { if (k == "plow") ShowBanner("\uE804", "Снегоуборщик выехал 🚜", "Сейчас расчистит сугробы", null, Color.FromRgb(255, 140, 20), 3);
                if (k == "santa") ShowBanner("\uE734", "Хо-хо-хо! 🎅", "Санта пролетает над экраном", null, Color.FromRgb(215, 35, 45), 3.5); })); snow.Show(); ShowBanner("", "С наступающим! 🎄", "Снег пошёл. Проведи мышкой по сугробу", null, Color.FromRgb(255, 70, 80), 4); }
            if (!on && snow != null) { snow.Close(); snow = null; }
            UpdateMini(true);
        }
        void OpenSnow(bool fast)
        {
            var before = fast ? SnowWindow.Sample(SnowWindow.Probes()) : null;
            snow = new SnowWindow(fast);
            if (fast)
            {
                var w = snow;
                var check = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
                check.Tick += (s, e) =>
                {
                    check.Stop();
                    if (snow != w) return;
                    bool broken; try { broken = w.LooksBroken(before); } catch { broken = false; }
                    if (broken)
                    {
                        Log.Write("snow: fast mode failed, using compatible mode");
                        S.SnowFast = false; S.Save();
                        var handlers = w.Field; w.Close(); snow = null; SetNewYear(true);
                    }
                    else if (S.SnowFast != true) { S.SnowFast = true; S.Save(); }
                };
                check.Start();
            }
        }
        void MakeSnowman()
        {
            if (snow == null) { SetNewYear(true); }
            var err = snow.Field.BuildSnowman();
            if (err != null) Toast(err); else ShowBanner("\u2603", "Лепим снеговика ☃", "Смотри внизу экрана", null, Color.FromRgb(120, 180, 255), 2.5);
        }
        void BreakSnowmen() { if (snow == null) return; var n = snow.Field.DestroyAll(); Toast(n == 0 ? "Снеговиков нет" : "Бах! ☃💥"); }
        void CallSanta() { if (snow == null) { Toast("Включи новогодний снег"); return; } snow.Field.CallSanta(); }
        void CallPlow() { if (snow == null) { Toast("Включи новогодний снег"); return; } snow.Field.CallPlow(); }
        string NewYearText()
        {
            var now = DateTime.Now;
            if (now.Month == 1 && now.Day <= 7) return "🎄 С Новым годом!";
            var ny = new DateTime(now.Year + 1, 1, 1); var left = ny - now;
            if (left.TotalHours < 24) return $"🎄 до Нового года {left.Hours}:{left.Minutes:00}:{left.Seconds:00}";
            return $"🎄 до Нового года {(int)Math.Ceiling(left.TotalDays)} дн.";
        }
    }
}
