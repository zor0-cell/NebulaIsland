using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NebulaIsland
{
    // New Year: a garland of lights around the island itself and little snowflakes falling inside it.
    public partial class IslandWindow
    {
        // one garland per island (main island and the small Claude island)
        class GarlandSet { public readonly List<(Ellipse glow, Ellipse bulb)> garland = new(); public Polyline garWire; public readonly List<(Ellipse e, double u, double v, double sp, double ph)> inSnow = new(); }
        readonly GarlandSet garMain = new(), garSide = new();
        static readonly Color[] GarColors = { Color.FromRgb(255, 60, 70), Color.FromRgb(255, 200, 60), Color.FromRgb(70, 220, 110), Color.FromRgb(80, 160, 255), Color.FromRgb(255, 120, 220) };

        void UpdateIslandGarland()
        {
            if (beatCanvas == null) return;
            GarlandFor(garMain, isl, S.NewYear && Visibility == Visibility.Visible, 0);
            GarlandFor(garSide, claudePill, S.NewYear && Visibility == Visibility.Visible && claudePill != null && claudePill.Visibility == Visibility.Visible, 2);
        }

        void GarlandFor(GarlandSet gs, Border isl, bool on, int shift)
        {
            var garland = gs.garland; var inSnow = gs.inSnow;
            on = on && isl != null && isl.ActualWidth > 0;
            if (!on)
            {
                if (gs.garWire != null) { foreach (var (g, b) in garland) { beatCanvas.Children.Remove(g); beatCanvas.Children.Remove(b); } garland.Clear(); beatCanvas.Children.Remove(gs.garWire); gs.garWire = null; foreach (var x in inSnow) beatCanvas.Children.Remove(x.e); inSnow.Clear(); }
                return;
            }
            GeneralTransform gt;
            try { gt = isl.TransformToAncestor((Visual)beatCanvas.Parent); } catch { return; }
            double w = isl.ActualWidth, h = isl.ActualHeight, r = Math.Min(isl.CornerRadius.TopLeft, Math.Min(w, h) / 2);
            double per = 2 * (w + h - 4 * r) + 2 * Math.PI * r;
            // point at distance d along the rounded outline, pushed 3px outward
            Point At(double d)
            {
                d = ((d % per) + per) % per; double o = 3;
                double top = w - 2 * r, side = h - 2 * r, arc = Math.PI * r / 2;
                if (d < top) return new Point(r + d, -o); d -= top;
                if (d < arc) { var a = -Math.PI / 2 + d / r; return new Point(w - r + Math.Cos(a) * (r + o), r + Math.Sin(a) * (r + o)); } d -= arc;
                if (d < side) return new Point(w + o, r + d); d -= side;
                if (d < arc) { var a = d / r; return new Point(w - r + Math.Cos(a) * (r + o), h - r + Math.Sin(a) * (r + o)); } d -= arc;
                if (d < top) return new Point(w - r - d, h + o); d -= top;
                if (d < arc) { var a = Math.PI / 2 + d / r; return new Point(r + Math.Cos(a) * (r + o), h - r + Math.Sin(a) * (r + o)); } d -= arc;
                if (d < side) return new Point(-o, h - r - d); d -= side;
                { var a = Math.PI + d / r; return new Point(r + Math.Cos(a) * (r + o), r + Math.Sin(a) * (r + o)); }
            }
            int n = Math.Max(10, (int)(per / 24));
            if (gs.garWire == null)
            {
                gs.garWire = new Polyline { Stroke = new SolidColorBrush(Color.FromArgb(170, 40, 90, 50)), StrokeThickness = 1.2 };
                beatCanvas.Children.Insert(0, gs.garWire);
            }
            while (garland.Count < n)
            {
                var c = GarColors[(garland.Count + shift) % GarColors.Length];
                var g = new Ellipse { Width = 14, Height = 14, Fill = new RadialGradientBrush(Color.FromArgb(170, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B)) };
                var b = new Ellipse { Width = 4.5, Height = 6, Fill = new SolidColorBrush(c) };
                beatCanvas.Children.Add(g); beatCanvas.Children.Add(b); garland.Add((g, b));
            }
            while (garland.Count > n) { var (g, b) = garland[^1]; beatCanvas.Children.Remove(g); beatCanvas.Children.Remove(b); garland.RemoveAt(garland.Count - 1); }
            double t = Environment.TickCount64 / 1000.0, beat = media.State.Playing ? Math.Min(1, curPeak * 1.8) : 0;
            var wire = new PointCollection();
            for (int i = 0; i <= 80; i++) wire.Add(gt.Transform(At(per * i / 80)));
            gs.garWire.Points = wire;
            for (int i = 0; i < n; i++)
            {
                var p = gt.Transform(At(per * i / n + t * 4));
                var (g, b) = garland[i];
                double lit = 0.3 + 0.7 * (0.5 + 0.5 * Math.Sin(t * 3 - i * 0.8));
                lit = Math.Min(1, lit + beat * 0.6);
                g.Opacity = lit; b.Opacity = 0.45 + 0.55 * lit;
                Canvas.SetLeft(g, p.X - 7); Canvas.SetTop(g, p.Y - 7); Canvas.SetLeft(b, p.X - 2.25); Canvas.SetTop(b, p.Y - 3);
            }
            // snowflakes inside the island
            int want = (int)Math.Clamp(w * h / 900, 4, 40);
            var rnd = Random.Shared;
            while (inSnow.Count < want) { var e = new Ellipse { Width = 2, Height = 2, Fill = Brushes.White }; e.Width = e.Height = 1.2 + rnd.NextDouble() * 1.6; beatCanvas.Children.Add(e); inSnow.Add((e, rnd.NextDouble(), rnd.NextDouble(), 0.08 + rnd.NextDouble() * 0.12, rnd.NextDouble() * 6)); }
            while (inSnow.Count > want) { beatCanvas.Children.Remove(inSnow[^1].e); inSnow.RemoveAt(inSnow.Count - 1); }
            for (int i = 0; i < inSnow.Count; i++)
            {
                var (e, u, v, sp, ph) = inSnow[i];
                v += sp / 60 * (60 / Math.Max(20, h)); if (v > 1) { v = 0; u = rnd.NextDouble(); }
                inSnow[i] = (e, u, v, sp, ph);
                double x = r * 0.5 + u * (w - r) + Math.Sin(t * 1.5 + ph) * 4, y = 3 + v * (h - 6);
                var p = gt.Transform(new Point(Math.Clamp(x, 4, w - 4), y));
                e.Opacity = 0.25 + 0.35 * Math.Sin(v * Math.PI);
                Canvas.SetLeft(e, p.X); Canvas.SetTop(e, p.Y);
            }
        }
    }
}
