using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NebulaIsland
{
    // Big karaoke view: previous line, current line lit word by word, next line. Window or full screen.
    public class KaraokeWindow : Window
    {
        static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Display, Segoe UI");
        static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        TextBlock prev, cur, next, title, msg, fsGlyph;
        GradientStop g0, g1;
        List<LyricLine> lines = new();
        int shownIdx = -9, shownWords = -1;
        bool full;
        Rect normal;

        public KaraokeWindow()
        {
            Title = "Караоке";
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResizeWithGrip;
            Width = 900; Height = 460; MinWidth = 420; MinHeight = 240;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = UiFont; Foreground = Brushes.White;
            var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            g0 = new GradientStop(Color.FromRgb(40, 40, 48), 0); g1 = new GradientStop(Color.FromRgb(8, 10, 22), 1);
            grad.GradientStops.Add(g0); grad.GradientStops.Add(g1);
            Background = grad;

            var root = new Grid();
            var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(48, 30, 48, 30) };
            prev = Line(30, .35); cur = Line(56, 1); next = Line(30, .35);
            cur.Margin = new Thickness(0, 22, 0, 22);
            msg = Line(22, .7); msg.Visibility = Visibility.Collapsed;
            center.Children.Add(prev); center.Children.Add(cur); center.Children.Add(next); center.Children.Add(msg);
            var vb = new Viewbox { Child = center, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            center.Width = 1100;
            root.Children.Add(vb);

            title = new TextBlock { FontSize = 15, Opacity = .7, Margin = new Thickness(22, 0, 0, 18), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
            root.Children.Add(title);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 12, 0) };
            fsGlyph = Glyph("");
            btns.Children.Add(Btn(fsGlyph, ToggleFull, "На весь экран (F11)"));
            btns.Children.Add(Btn(Glyph(""), Close, "Закрыть (Esc)"));
            root.Children.Add(btns);
            Content = root;

            MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2) { ToggleFull(); return; }
                if (!full) try { DragMove(); } catch { }
            };
            KeyDown += (s, e) =>
            {
                if (e.Key == Key.F11) ToggleFull();
                else if (e.Key == Key.Escape) { if (full) ToggleFull(); else Close(); }
            };
        }
        static TextBlock Line(double size, double op) => new TextBlock { FontSize = size, FontWeight = FontWeights.Bold, Opacity = op, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        static TextBlock Glyph(string g) => new TextBlock { Text = g, FontFamily = Icons, FontSize = 15, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        static Border Btn(UIElement c, Action click, string tip)
        {
            var b = new Border { Child = c, Width = 38, Height = 34, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Cursor = Cursors.Hand, ToolTip = tip, Margin = new Thickness(6, 0, 0, 0) };
            b.MouseLeftButtonDown += (s, e) => e.Handled = true;
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            return b;
        }

        void ToggleFull()
        {
            if (!full)
            {
                normal = new Rect(Left, Top, Width, Height);
                ResizeMode = ResizeMode.NoResize; Topmost = true; WindowState = WindowState.Maximized; full = true; fsGlyph.Text = "";
            }
            else
            {
                WindowState = WindowState.Normal; Topmost = false; ResizeMode = ResizeMode.CanResizeWithGrip;
                Left = normal.Left; Top = normal.Top; Width = normal.Width; Height = normal.Height; full = false; fsGlyph.Text = "";
            }
        }

        public void SetTint(Color c)
        {
            g0.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(c, TimeSpan.FromMilliseconds(500)));
            g1.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(Color.FromRgb((byte)(c.R * .18), (byte)(c.G * .18), (byte)Math.Min(255, c.B * .18 + 24)), TimeSpan.FromMilliseconds(500)));
        }

        public void SetTrack(string t, string a, List<LyricLine> l, bool hasPlain)
        {
            title.Text = string.IsNullOrEmpty(t) ? "" : t + "  ·  " + a;
            lines = l ?? new List<LyricLine>(); shownIdx = -9; shownWords = -1;
            bool ok = lines.Count > 0;
            prev.Visibility = cur.Visibility = next.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
            msg.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
            msg.Text = string.IsNullOrEmpty(t) ? "Включи музыку, и здесь появится караоке."
                : hasPlain ? "У этой песни текст без меток времени, поэтому караоке не может идти в такт. Попробуй «Найти» во вкладке «Текст» ещё раз или вставь текст с метками [мм:сс.xx]."
                : "Текста пока нет. Во вкладке «Текст» нажми «Найти».";
        }

        public void Tick(double now)
        {
            if (lines.Count == 0) return;
            int i = -1; for (int k = 0; k < lines.Count; k++) { if (lines[k].T <= now) i = k; else break; }
            string Txt(int k) => k >= 0 && k < lines.Count ? (string.IsNullOrEmpty(lines[k].X) ? "♪" : lines[k].X) : "";
            var words = Txt(i).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int lit = 0;
            if (i >= 0)
            {
                double start = lines[i].T, end = i + 1 < lines.Count ? lines[i + 1].T : start + 4;
                double frac = Math.Clamp((now - start) / Math.Max(.5, (end - start) * .85), 0, 1);
                lit = (int)Math.Ceiling(words.Length * frac);
            }
            if (i == shownIdx && lit == shownWords) return;
            if (i != shownIdx)
            {
                prev.Text = Txt(i - 1); next.Text = Txt(i + 1);
                cur.BeginAnimation(OpacityProperty, new DoubleAnimation(.3, 1, TimeSpan.FromMilliseconds(260)));
            }
            shownIdx = i; shownWords = lit;
            cur.Inlines.Clear();
            if (i < 0) { cur.Inlines.Add(new Run("♪")); return; }
            for (int w = 0; w < words.Length; w++)
            {
                var r = new Run(words[w] + (w < words.Length - 1 ? " " : ""))
                { Foreground = w < lit ? Brushes.White : new SolidColorBrush(Color.FromArgb(95, 255, 255, 255)) };
                cur.Inlines.Add(r);
            }
        }
    }
}
