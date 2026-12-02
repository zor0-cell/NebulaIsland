using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NebulaIsland
{
    // Separate, movable lyrics window. Text can be selected; the pin keeps it above other windows.
    public class LyricsWindow : Window
    {
        static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
        static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        const string G_Pin = "", G_Pinned = "", G_Close = "", G_Copy = "";

        readonly Settings S;
        public Action<int> LineChosen;      // double click on a line = "this line is playing now"
        FlowDocumentScrollViewer viewer; FlowDocument doc; readonly List<Paragraph> paras = new();
        TextBlock head, sub, pinG, empty; GradientStop s0, s1;
        bool synced; int idx = -1;
        readonly DispatcherTimer saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };

        public LyricsWindow(Settings s)
        {
            S = s;
            Title = "Текст песни";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip; MinWidth = 240; MinHeight = 180;
            Width = S.LyrW; Height = S.LyrH; FontFamily = UiFont; Foreground = Brushes.White;
            Topmost = S.LyrPinned;
            var wa = SystemParameters.WorkArea;
            if (S.LyrX >= wa.Left - 50 && S.LyrX < wa.Right - 60 && S.LyrY >= wa.Top - 10 && S.LyrY < wa.Bottom - 60) { Left = S.LyrX; Top = S.LyrY; }
            else { Left = wa.Right - Width - 24; Top = wa.Top + 80; }

            var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(.4, 1) };
            s0 = new GradientStop(Color.FromRgb(40, 40, 46), 0); s1 = new GradientStop(Color.FromRgb(18, 22, 40), 1);
            grad.GradientStops.Add(s0); grad.GradientStops.Add(s1);
            var root = new Border { Background = grad, CornerRadius = new CornerRadius(16), BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), BorderThickness = new Thickness(1), Margin = new Thickness(8),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = .45 } };
            var dock = new DockPanel();
            root.Child = dock;

            // header: drag to move
            var header = new DockPanel { Margin = new Thickness(14, 10, 8, 6), Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
            header.MouseLeftButtonDown += (o, e) => { if (e.ClickCount == 1) try { DragMove(); } catch { } };
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Cursor = Cursors.Arrow };
            btns.Children.Add(HeadBtn(TextGlyph("A−", false), () => SetFont(-2), "Мельче"));
            btns.Children.Add(HeadBtn(TextGlyph("A+", false), () => SetFont(2), "Крупнее"));
            btns.Children.Add(HeadBtn(TextGlyph(G_Copy, true), CopyAll, "Копировать весь текст"));
            pinG = TextGlyph(G_Pin, true);
            btns.Children.Add(HeadBtn(pinG, () => { Topmost = !Topmost; S.LyrPinned = Topmost; S.Save(); UpdatePin(); }, "Поверх всех окон"));
            btns.Children.Add(HeadBtn(TextGlyph(G_Close, true), Close, "Закрыть"));
            DockPanel.SetDock(btns, Dock.Right); header.Children.Add(btns);
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            head = new TextBlock { FontSize = 14, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
            sub = new TextBlock { FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis };
            titles.Children.Add(head); titles.Children.Add(sub);
            header.Children.Add(titles);
            DockPanel.SetDock(header, Dock.Top); dock.Children.Add(header);

            empty = new TextBlock { FontSize = 13, Foreground = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 6, 16, 6), Visibility = Visibility.Collapsed };
            DockPanel.SetDock(empty, Dock.Top); dock.Children.Add(empty);

            doc = new FlowDocument { PagePadding = new Thickness(16, 4, 16, 60), FontFamily = UiFont, Foreground = Brushes.White, Background = Brushes.Transparent, TextAlignment = TextAlignment.Left };
            viewer = new FlowDocumentScrollViewer { Document = doc, IsToolBarVisible = false, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                SelectionBrush = new SolidColorBrush(Color.FromRgb(124, 108, 255)), Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 10), Zoom = 100 };
            viewer.MouseDoubleClick += (o, e) =>
            {
                if (!synced) return;
                var p = viewer.Selection?.Start?.Paragraph;
                int i = p != null ? paras.IndexOf(p) : -1;
                if (i >= 0) { LineChosen?.Invoke(i); viewer.Selection.Select(viewer.Selection.Start, viewer.Selection.Start); }
            };
            dock.Children.Add(viewer);
            Content = root;

            UpdatePin();
            saveTimer.Tick += (o, e) => { saveTimer.Stop(); S.LyrX = Left; S.LyrY = Top; S.LyrW = Width; S.LyrH = Height; S.Save(); };
            LocationChanged += (o, e) => { saveTimer.Stop(); saveTimer.Start(); };
            SizeChanged += (o, e) => { saveTimer.Stop(); saveTimer.Start(); };
        }

        static TextBlock TextGlyph(string t, bool icon) => new TextBlock { Text = t, FontFamily = icon ? Icons : UiFont, FontSize = icon ? 13 : 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        static Border HeadBtn(UIElement c, Action click, string tip)
        {
            var b = new Border { Child = c, Width = 30, Height = 28, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tip };
            var hover = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
            b.MouseEnter += (o, e) => b.Background = hover; b.MouseLeave += (o, e) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonDown += (o, e) => e.Handled = true;
            b.MouseLeftButtonUp += (o, e) => { e.Handled = true; click(); };
            return b;
        }
        void UpdatePin() { pinG.Text = Topmost ? G_Pinned : G_Pin; pinG.Opacity = Topmost ? 1 : .6; }
        void SetFont(int d) { S.LyrFont = Math.Clamp(S.LyrFont + d, 12, 40); S.Save(); ApplyStyles(); }
        void CopyAll()
        {
            var t = new TextRange(doc.ContentStart, doc.ContentEnd).Text.Trim();
            if (t.Length > 0) try { Clipboard.SetText(t); } catch { }
        }

        public void SetTint(Color c)
        {
            s0.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(c, TimeSpan.FromMilliseconds(450)));
            s1.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(Color.FromRgb((byte)(c.R * .25), (byte)(c.G * .25), (byte)(Math.Min(255, c.B * .25 + 30))), TimeSpan.FromMilliseconds(450)));
        }

        public void SetContent(string title, string artist, List<LyricLine> lines, List<string> plain, string emptyText, List<string> tr = null)
        {
            head.Text = string.IsNullOrEmpty(title) ? "Текст песни" : title;
            sub.Text = artist ?? "";
            doc.Blocks.Clear(); paras.Clear(); idx = -1;
            synced = lines.Count > 0;
            string Tr(int i) => tr != null && i < tr.Count ? tr[i] : null;
            if (synced) for (int i = 0; i < lines.Count; i++) Add(string.IsNullOrEmpty(lines[i].X) ? "♪" : lines[i].X, Tr(i));
            else for (int i = 0; i < plain.Count; i++) Add(plain[i].Length == 0 ? " " : plain[i], Tr(i));
            empty.Text = emptyText ?? "";
            empty.Visibility = paras.Count == 0 && !string.IsNullOrEmpty(emptyText) ? Visibility.Visible : Visibility.Collapsed;
            ApplyStyles();
            ScrollViewerOf()?.ScrollToTop();
        }
        void Add(string text, string tr = null)
        {
            var p = new Paragraph(new Run(text)) { Margin = new Thickness(0, 3, 0, 3) };
            if (!string.IsNullOrWhiteSpace(tr) && tr != text)
            {
                p.Inlines.Add(new LineBreak());
                p.Inlines.Add(new Run(tr) { FontWeight = FontWeights.Normal, FontSize = Math.Max(11, S.LyrFont - 6), Foreground = new SolidColorBrush(Color.FromArgb(210, 200, 225, 255)) });
            }
            paras.Add(p); doc.Blocks.Add(p);
        }
        void ApplyStyles()
        {
            for (int i = 0; i < paras.Count; i++)
            {
                var p = paras[i];
                p.FontSize = synced ? S.LyrFont : S.LyrFont - 2;
                p.FontWeight = synced ? FontWeights.Bold : FontWeights.Normal;
                byte a = !synced ? (byte)240 : i == idx ? (byte)255 : i < idx ? (byte)160 : (byte)105;
                p.Foreground = new SolidColorBrush(Color.FromArgb(a, 255, 255, 255));
            }
        }

        public void SetIndex(int i)
        {
            if (!synced || i == idx) return;
            idx = i; ApplyStyles();
            if (i < 0 || i >= paras.Count) return;
            if (viewer.Selection != null && !viewer.Selection.IsEmpty) return;   // the user is selecting text, don't move
            var sv = ScrollViewerOf(); if (sv == null) return;
            try
            {
                var r = paras[i].ContentStart.GetCharacterRect(LogicalDirection.Forward);
                var target = sv.VerticalOffset + r.Top - sv.ViewportHeight / 2 + r.Height / 2;
                sv.ScrollToVerticalOffset(Math.Max(0, target));
            }
            catch { }
        }
        ScrollViewer ScrollViewerOf()
        {
            try { viewer.ApplyTemplate(); return viewer.Template?.FindName("PART_ContentHost", viewer) as ScrollViewer; } catch { return null; }
        }
    }
}
