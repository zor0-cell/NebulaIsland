using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NebulaIsland
{
    public partial class IslandWindow
    {
        const string G_Heart = "", G_HeartFill = "", G_Vol = "", G_Mute = "", G_Bright = "", G_Bolt = "",
            G_Warn = "", G_Msg = "", G_Apps = "", G_Shelf = "", G_Clip = "", G_Note = "", G_Alarm = "",
            G_Close2 = "", G_Trans = "", G_Web = "", G_Folder = "";

        static readonly string[] AllTabs = { "music", "lyrics", "widgets", "day", "control", "apps", "shelf", "clip", "notes", "timer", "likes", "settings", "more", "calendar", "chat", "monitor", "phone" };
        static (string id, string glyph, string label)[] AllTabDefs => new[] {
            ("music", "", "Музыка"), ("lyrics", "", "Текст"), ("widgets", "", "Виджеты"), ("day", "\uE787", "День"), ("control", "\uE7F4", "Пульт"), ("apps", G_Apps, "Ярлыки"),
            ("shelf", G_Shelf, "Полка"), ("clip", G_Clip, "Буфер"), ("notes", G_Note, "Заметки"), ("timer", G_Alarm, "Таймер"),
            ("calendar", "\uE787", "Календарь"), ("chat", "\uE8F2", "ИИ-чат"), ("monitor", "\uE9D9", "Монитор"), ("phone", "\uE8EA", "Телефон"), ("likes", G_Heart, "Мои песни"), ("settings", "", "Настройки") };

        readonly SoundControl sound = new SoundControl();
        readonly MessageWatcher messages = new MessageWatcher();
        readonly BrightnessWatcher brightness = new BrightnessWatcher();
        GradientStop stop2;
        IntPtr ownHwnd, lastForeign;
        double curPeak; readonly double[] eqVals = new double[3];

        // ================= placement, size, theme =================
        void PlaceIsland()
        {
            var wa = SystemParameters.WorkArea; double sc = Math.Clamp(S.Scale, 70, 140) / 100.0;
            Width = (Math.Max(CurOpenW, OpenW) + 40 + 560) * sc; Height = Math.Min(640 * sc, wa.Top + wa.Height);
            Left = S.Position == "left" ? wa.Left + 8 : S.Position == "right" ? wa.Right - Width - 8 : wa.Left + (wa.Width - Width) / 2;
            Top = 0;
            if (S.Detached && !double.IsNaN(S.DetX)) { Left = Math.Clamp(S.DetX, wa.Left - Width / 2, wa.Right - Width / 2); Top = Math.Clamp(S.DetY, wa.Top - 6, wa.Bottom - 60); }
            if (isl != null)
            {
                isl.HorizontalAlignment = S.Position == "left" ? HorizontalAlignment.Left : S.Position == "right" ? HorizontalAlignment.Right : HorizontalAlignment.Center;
                isl.Margin = new Thickness(S.Position == "left" ? 14 : 0, 6, S.Position == "right" ? 14 : 0, 0);
                isl.LayoutTransform = new ScaleTransform(sc, sc);
            }
        }
        double MaxIslandHeight => Math.Min(Height, SystemParameters.WorkArea.Top + SystemParameters.WorkArea.Height) / (Math.Clamp(S.Scale, 70, 140) / 100.0) - 14;

        void ApplyTheme()
        {
            bool glass = S.Theme == "glass", black = S.Theme == "black";
            var t = media.State.Has && media.State.Tint.HasValue && S.Theme == "cover" ? media.State.Tint.Value : Color.FromRgb(42, 42, 46);
            Color c0, c1, c2;
            if (!opened && !bannerOn) { c0 = c1 = c2 = glass ? Color.FromArgb(185, 8, 8, 12) : Colors.Black; }
            else if (glass) { c0 = Color.FromArgb(175, 46, 46, 56); c1 = Color.FromArgb(160, 20, 20, 28); c2 = Color.FromArgb(150, 10, 14, 30); }
            else if (black) { c0 = Color.FromRgb(28, 28, 31); c1 = Color.FromRgb(10, 10, 12); c2 = Color.FromRgb(4, 4, 6); }
            else { c0 = t; c1 = Color.FromRgb((byte)(t.R * .55), (byte)(t.G * .55), (byte)(t.B * .55)); c2 = Color.FromRgb(12, 23, 54); }
            var tc = opened && !bannerOn ? TabColorFor(tab) : null;
            if (tc.HasValue && !(tab == "music" && S.Theme == "cover" && media.State.Tint.HasValue))
            { var k = tc.Value; c0 = k; c1 = Color.FromRgb((byte)(k.R * .45), (byte)(k.G * .45), (byte)(k.B * .45)); c2 = Color.FromRgb((byte)(k.R * .12), (byte)(k.G * .12), (byte)(k.B * .12 + 14)); }
            var d = TimeSpan.FromMilliseconds(450);
            stop0.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(c0, d));
            stop1.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(c1, d));
            stop2?.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(c2, d));
        }

        // ================= Win32: hotkey, clipboard listener =================
        string hotkeyText = "не назначена";
        void InitWin32()
        {
            try
            {
                ownHwnd = new WindowInteropHelper(this).Handle;
                var src = HwndSource.FromHwnd(ownHwnd);
                src.AddHook(WndProc);
                clipListenerOk = Native.AddClipboardFormatListener(ownHwnd);
                if (Native.RegisterHotKey(ownHwnd, 1, 0x1 | 0x4000, 0x20)) hotkeyText = "Alt + Пробел";
                else if (Native.RegisterHotKey(ownHwnd, 2, 0x1 | 0x2 | 0x4000, 0x20)) hotkeyText = "Ctrl + Alt + Пробел";
            }
            catch (Exception e) { Log.Write("win32 " + e.Message); }
        }
        IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x0312) { handled = true; ToggleByKey(); }
            else if (msg == 0x031D) OnClipboardChanged();
            return IntPtr.Zero;
        }
        void ToggleByKey()
        {
            if (opened && pinned) { pinned = false; UpdatePin(); Close(true); }
            else { pinned = true; UpdatePin(); Open(); Activate(); }
        }

        // ================= banner (volume, brightness, charging, messages, alarms) =================
        Grid bannerGrid; Border bnIcon, bnTrack, bnFill; TextBlock bnGlyph, bnTitle, bnSub, bnValue;
        bool bannerOn; const double BannerW = 400, BannerH = 60; DispatcherTimer bannerTimer;
        FrameworkElement BuildBanner()
        {
            bannerGrid = new Grid { Height = BannerH, Width = BannerW, Opacity = 0, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
            bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bannerGrid.ColumnDefinitions.Add(new ColumnDefinition());
            bannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bnGlyph = Glyph(G_Vol, 16);
            bnIcon = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Accent), Child = bnGlyph, Margin = new Thickness(14, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            bannerGrid.Children.Add(bnIcon);
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            bnTitle = T("", 14, FontWeights.Bold); bnSub = T("", 11, null, Dim);
            bnTrack = new Border { Height = 5, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), Margin = new Thickness(0, 6, 0, 0) };
            bnFill = new Border { Height = 5, CornerRadius = new CornerRadius(3), Background = Ink, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            bnTrack.Child = bnFill;
            mid.Children.Add(bnTitle); mid.Children.Add(bnSub); mid.Children.Add(bnTrack);
            Grid.SetColumn(mid, 1); bannerGrid.Children.Add(mid);
            bnValue = T("", 14, FontWeights.SemiBold); bnValue.Margin = new Thickness(12, 0, 18, 0); bnValue.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(bnValue, 2); bannerGrid.Children.Add(bnValue);
            bnBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 10, 0), Visibility = Visibility.Collapsed };
            Grid.SetColumn(bnBtns, 2); bannerGrid.Children.Add(bnBtns);
            bannerTimer = new DispatcherTimer();
            bannerTimer.Tick += (s, e) => { bannerTimer.Stop(); HideBanner(); };
            return bannerGrid;
        }
        StackPanel bnBtns;
        // Banner with buttons (call: answer / decline, received file: folder / open)
        void ShowBannerButtons(string glyph, string title, string sub, Color color, double seconds, params (string label, Action act, bool primary)[] buttons)
        {
            if (opened) Close(true);
            ShowBanner(glyph, title, sub, null, color, seconds);
            if (opened) return;
            bnBtns.Children.Clear();
            foreach (var (label, act, primary) in buttons)
            {
                var a = act;
                bnBtns.Children.Add(TextBtn(label, () => { bannerAction = null; HideBanner(); a(); }, primary));
            }
            bnBtns.Visibility = Visibility.Visible; bnValue.Visibility = Visibility.Collapsed;
            bannerGrid.IsHitTestVisible = true;
            bannerAction = () => { };
        }
        void ShowBanner(string glyph, string title, string sub, double? progress, Color? color = null, double seconds = 2.2, string value = null)
        {
            if (bnBtns != null) { bnBtns.Visibility = Visibility.Collapsed; bnBtns.Children.Clear(); bnValue.Visibility = Visibility.Visible; bannerGrid.IsHitTestVisible = false; }
            if (opened) { Toast(sub == null ? title : title + " · " + sub); return; }
            bnGlyph.Text = glyph; bnIcon.Background = new SolidColorBrush(color ?? Accent);
            bnTitle.Text = title; bnSub.Text = sub ?? ""; bnSub.Visibility = string.IsNullOrEmpty(sub) ? Visibility.Collapsed : Visibility.Visible;
            bnValue.Text = value ?? "";
            bnTrack.Visibility = progress.HasValue ? Visibility.Visible : Visibility.Collapsed;
            if (progress.HasValue)
            {
                bnTrack.UpdateLayout();
                double tw = Math.Max(10, bnTrack.ActualWidth > 0 ? bnTrack.ActualWidth : 240);
                bnFill.BeginAnimation(WidthProperty, new DoubleAnimation(tw * Math.Clamp(progress.Value, 0, 1), TimeSpan.FromMilliseconds(bannerOn ? 120 : 600)) { EasingFunction = new CubicEase() });
            }
            if (!bannerOn)
            {
                bannerOn = true; peekTimer.Stop(); PlayAppear();
                Fade(miniGrid, 0, 100); Fade(bannerGrid, 1, 220, 90);
                isl.CornerRadius = new CornerRadius(Math.Min(S.Radius, BannerH / 2)); ApplyTheme(); Resize(true);
            }
            bannerTimer.Stop(); bannerTimer.Interval = TimeSpan.FromSeconds(seconds); bannerTimer.Start();
        }
        void HideBanner()
        {
            if (!bannerOn) return;
            bannerOn = false; bannerAction = null; bannerGrid.IsHitTestVisible = false;
            Fade(bannerGrid, 0, 120);
            if (!opened) { Fade(miniGrid, 1, 220, 120); isl.CornerRadius = new CornerRadius(MiniH / 2); }
            ApplyTheme(); Resize(true);
        }
        void DropBannerForOpen()
        {
            if (!bannerOn) return;
            bannerOn = false; bannerTimer?.Stop();
            bannerGrid.BeginAnimation(OpacityProperty, null); bannerGrid.Opacity = 0;
        }

        // ================= equalizer from real sound =================
        void UpdateEq()
        {
            var (l, r) = sound.Peaks();
            double pk = Math.Max(l, r);
            curPeak += (pk - curPeak) * .35;
            if (eq == null || miniMode != "music") return;
            bool playing = media.State.Playing && pk > .001;
            double[] target = playing ? new[] { l * 1.5, pk * 1.9, r * 1.5 } : new[] { .25, .25, .25 };
            int i = 0;
            foreach (Rectangle rect in eq.Children)
            {
                eqVals[i] += (Math.Clamp(target[i], .15, 1) - eqVals[i]) * .45;
                if (rect.RenderTransform is ScaleTransform st) { st.BeginAnimation(ScaleTransform.ScaleYProperty, null); st.ScaleY = eqVals[i]; }
                i++;
            }
        }

        // ================= custom slider =================
        class SliderBar : Grid
        {
            readonly Border fill; readonly Ellipse knob; double val;
            public event Action<double> Changed;
            public SliderBar(double width)
            {
                Width = width; Height = 18; Background = Brushes.Transparent; Cursor = Cursors.Hand;
                Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center });
                fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
                knob = new Ellipse { Width = 12, Height = 12, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
                Children.Add(fill); Children.Add(knob);
                MouseLeftButtonDown += (s, e) => { CaptureMouse(); Set(e.GetPosition(this).X / Width, true); e.Handled = true; };
                MouseMove += (s, e) => { if (IsMouseCaptured) Set(e.GetPosition(this).X / Width, true); };
                MouseLeftButtonUp += (s, e) => ReleaseMouseCapture();
                MouseWheel += (s, e) => Set(val + (e.Delta > 0 ? .02 : -.02), true);
            }
            public bool Dragging => IsMouseCaptured;
            public double Value { get => val; set => Set(value, false); }
            void Set(double v, bool user)
            {
                val = Math.Clamp(v, 0, 1); fill.Width = val * Width; knob.Margin = new Thickness(Math.Max(0, val * Width - 6), 0, 0, 0);
                if (user) Changed?.Invoke(val);
            }
        }

        // ================= music: volume + like =================
        SliderBar volSlider; TextBlock volGlyph, volPct; DateTime volTouched = DateTime.MinValue;
        Border likeBtn; TextBlock likeGlyph;
        FrameworkElement BuildVolumeRow()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            volGlyph = Glyph(G_Vol, 14);
            row.Children.Add(Btn(volGlyph, () => { sound.Muted = !sound.Muted; volTouched = DateTime.UtcNow; SyncVolume(true); }, "Выключить / включить звук", 4, 8));
            volSlider = new SliderBar(220) { Margin = new Thickness(8, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            volSlider.Changed += v => { volTouched = DateTime.UtcNow; sound.Volume = (float)v; volPct.Text = Math.Round(v * 100) + "%"; volGlyph.Text = G_Vol; };
            row.Children.Add(volSlider);
            volPct = T("", 11, null, Dim); volPct.Width = 34; volPct.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(volPct);
            return row;
        }
        float lastVol = -2; bool lastMute;
        void SyncVolume(bool force = false)
        {
            if (!sound.Available) return;
            float v = sound.Volume; bool m = sound.Muted; if (v < 0) return;
            bool changed = Math.Abs(v - lastVol) > .004 || m != lastMute;
            bool first = lastVol < -1;
            lastVol = v; lastMute = m;
            if (volSlider != null && !volSlider.Dragging) { volSlider.Value = v; volPct.Text = Math.Round(v * 100) + "%"; volGlyph.Text = m ? G_Mute : G_Vol; }
            if (!changed || first || force) return;
            if ((DateTime.UtcNow - volTouched).TotalMilliseconds < 600) return;   // our own slider
            if (S.HideWinOsd) Native.HideWindowsVolumeOsd();
            if (S.VolumeOsd) ShowBanner(m ? G_Mute : G_Vol, m ? "Звук выключен" : "Громкость", null, m ? 0 : v, Color.FromRgb(124, 108, 255), 1.6, m ? "" : Math.Round(v * 100) + "%");
        }

        List<LikedSong> likes;
        bool IsLiked() { var st = media.State; return st.Has && likes.Any(x => x.Title == st.Title && x.Artist == st.Artist); }
        void ToggleLike()
        {
            var st = media.State; if (!st.Has) return;
            var ex = likes.FirstOrDefault(x => x.Title == st.Title && x.Artist == st.Artist);
            if (ex != null) { likes.Remove(ex); Toast("Убрано из «Понравилось»"); }
            else { likes.Insert(0, new LikedSong { Title = st.Title, Artist = st.Artist, App = MediaWatcher.AppName(st.App), At = DateTime.Now }); Toast("Добавлено в «Понравилось»"); }
            Store.Save("likes.json", likes); RenderLike(); RenderLikes();
        }
        void RenderLike()
        {
            if (likeGlyph == null) return;
            bool on = IsLiked(); likeGlyph.Text = on ? G_HeartFill : G_Heart;
            likeGlyph.Foreground = on ? new SolidColorBrush(Color.FromRgb(255, 92, 120)) : Ink;
        }

        // ================= lyrics translation =================
        Dictionary<string, List<string>> trCache;
        List<string> trLines; bool trBusy;
        string TrAt(int i) => S.ShowTranslation && trLines != null && i >= 0 && i < trLines.Count ? trLines[i] : null;
        List<string> SourceLines() => lyLines.Count > 0 ? lyLines.Select(l => l.X ?? "").ToList() : lyPlain;
        async Task ToggleTranslation()
        {
            S.ShowTranslation = !S.ShowTranslation; S.Save();
            if (S.ShowTranslation) await EnsureTranslation(true);
            RenderLyrics();
        }
        async Task EnsureTranslation(bool manual)
        {
            if (!S.ShowTranslation || trBusy || lyKey == null) return;
            var src = SourceLines(); if (src.Count == 0) { trLines = null; return; }
            if (trCache.TryGetValue(lyKey, out var cached) && cached.Count == src.Count) { trLines = cached; return; }
            trBusy = true; var key = lyKey;
            if (manual) Toast("Перевожу текст…");
            try
            {
                var tr = await Translator.ToRussian(src);
                if (key != lyKey) return;
                if (tr.Any(x => !string.IsNullOrWhiteSpace(x))) { trLines = tr; trCache[key] = tr; Store.Save("translations.json", trCache); }
                else if (manual) Toast("Не получилось перевести. Проверь интернет.");
            }
            finally { trBusy = false; }
            RenderLyrics();
        }
        FrameworkElement WithTranslation(TextBlock main, int i, bool synced)
        {
            var tr = TrAt(i);
            if (string.IsNullOrWhiteSpace(tr) || tr == main.Text) return main;
            var sp = new StackPanel { Margin = main.Margin, ToolTip = main.ToolTip };
            main.Margin = new Thickness(0);
            var t = T(tr, synced ? 13 : 12, FontWeights.Normal, new SolidColorBrush(Color.FromArgb(200, 200, 225, 255)));
            t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; t.Margin = new Thickness(0, 1, 0, 0);
            sp.Children.Add(main); sp.Children.Add(t);
            return sp;
        }

        // ================= extra pages =================
        void BuildExtraPages()
        {
            pages["apps"] = BuildApps(); pages["shelf"] = BuildShelf(); pages["clip"] = BuildClip();
            pages["notes"] = BuildRichNotes(); pages["calendar"] = BuildCalendar(); pages["chat"] = BuildChat(); pages["monitor"] = BuildMonitor(); pages["phone"] = BuildPhone(); pages["timer"] = BuildTimer(); pages["likes"] = BuildSongs();
            pages["day"] = BuildDay(); pages["control"] = BuildControl(); pages["more"] = BuildMore();
        }
        static TextBlock Hint(string s) { var t = new TextBlock { Text = s, FontSize = 11, Foreground = Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) }; return t; }
        // Rounded input field with hover / focus highlight and a hint shown while empty (hint text goes in Tag)
        static ControlTemplate boxTemplate;
        static ControlTemplate BoxTemplate(Type t)
        {
            var tpl = new ControlTemplate(t);
            var bd = new FrameworkElementFactory(typeof(Border), "bd");
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            bd.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            var grid = new FrameworkElementFactory(typeof(Grid));
            var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            host.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
            host.SetValue(Control.VerticalContentAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
            host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
            var ph = new FrameworkElementFactory(typeof(TextBlock), "ph");
            ph.SetValue(TextBlock.TextProperty, new TemplateBindingExtension(FrameworkElement.TagProperty));
            ph.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)));
            ph.SetValue(UIElement.IsHitTestVisibleProperty, false);
            ph.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            ph.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 10, 0));
            ph.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            ph.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            grid.AppendChild(host); grid.AppendChild(ph);
            bd.AppendChild(grid);
            tpl.VisualTree = bd;
            if (t == typeof(TextBox)) tpl.Triggers.Add(new Trigger { Property = TextBox.TextProperty, Value = "", Setters = { new Setter(UIElement.VisibilityProperty, Visibility.Visible, "ph") } });
            tpl.Triggers.Add(new Trigger { Property = UIElement.IsMouseOverProperty, Value = true, Setters = { new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), "bd"), new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), "bd") } });
            tpl.Triggers.Add(new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true, Setters = { new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(120, 170, 255)), "bd"), new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)), "bd") } });
            return tpl;
        }
        public static void StyleBox(System.Windows.Controls.Primitives.TextBoxBase b)
        {
            b.Template = b is TextBox ? (boxTemplate ??= BoxTemplate(typeof(TextBox))) : BoxTemplate(b.GetType());
            b.Background = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
            b.BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
            b.BorderThickness = new Thickness(1);
            b.Foreground = Ink; b.CaretBrush = Ink; b.SelectionBrush = new SolidColorBrush(Accent);
            if (b.Padding == default) b.Padding = new Thickness(10, 0, 10, 0);
            b.FontSize = 13;
        }
        TextBox MakeBox(double width = double.NaN, bool multi = false, double height = double.NaN, string ph = null)
        {
            var b = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, Tag = ph, MinHeight = 34 };
            StyleBox(b);
            if (!double.IsNaN(width)) b.Width = width;
            if (multi) { b.AcceptsReturn = true; b.TextWrapping = TextWrapping.Wrap; b.VerticalContentAlignment = VerticalAlignment.Top; b.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; b.Padding = new Thickness(10, 8, 10, 8); }
            if (!double.IsNaN(height)) b.Height = height;
            b.PreviewMouseLeftButtonDown += (s, e) => { if (!IsActive) Activate(); };
            b.GotKeyboardFocus += (s, e) => editing = true;
            b.LostKeyboardFocus += (s, e) => editing = false;
            return b;
        }
        static Border Tile(UIElement icon, string name, double width = 76)
        {
            var sp = new StackPanel { Width = width };
            sp.Children.Add(icon);
            var t = T(name, 11); t.HorizontalAlignment = HorizontalAlignment.Center; t.MaxWidth = width - 4; t.Margin = new Thickness(0, 5, 0, 0);
            sp.Children.Add(t);
            var b = new Border { Child = sp, Padding = new Thickness(4, 8, 4, 6), CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 4, 4) };
            b.MouseEnter += (s, e) => b.Background = HoverBg; b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
            return b;
        }
        static Border LetterIcon(string name, double size = 40)
        {
            int h = name.Aggregate(0, (a, c) => a + c * 13) % 360;
            Color Hsl(double hh, double s, double l)
            {
                double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(hh / 60 % 2 - 1)), m = l - c / 2; double r = 0, g = 0, b = 0;
                if (hh < 60) { r = c; g = x; } else if (hh < 120) { r = x; g = c; } else if (hh < 180) { g = c; b = x; } else if (hh < 240) { g = x; b = c; } else if (hh < 300) { r = x; b = c; } else { r = c; b = x; }
                return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
            }
            var t = T((name.Trim().FirstOrDefault() == default ? '•' : char.ToUpper(name.Trim()[0])).ToString(), size * .42, FontWeights.Bold);
            t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
            return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * .24), Background = new LinearGradientBrush(Hsl(h, .7, .58), Hsl((h + 50) % 360, .65, .4), 45), Child = t, HorizontalAlignment = HorizontalAlignment.Center };
        }
        static void Launch(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch (Exception e) { Log.Write("launch " + e.Message); }
        }

        // ---------- shortcuts (sites and programs) ----------
        List<Shortcut> shortcuts; WrapPanel appsWrap; StackPanel appsAdd; TextBox scName, scUrl;
        FrameworkElement BuildApps()
        {
            var p = new StackPanel();
            appsWrap = new WrapPanel(); p.Children.Add(appsWrap);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            bar.Children.Add(TextBtn("+ Сайт", () => { appsAdd.Visibility = appsAdd.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; if (opened) Resize(true); }));
            bar.Children.Add(TextBtn("+ Программа", AddProgram));
            p.Children.Add(bar);
            appsAdd = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
            scName = MakeBox(130, ph: "Название"); scUrl = MakeBox(220, ph: "Адрес, например twitch.tv");
            appsAdd.Children.Add(scName); var gap = new Border { Width = 6 }; appsAdd.Children.Add(gap); appsAdd.Children.Add(scUrl);
            var ok = TextBtn("Добавить", AddSite, true); ok.Margin = new Thickness(6, 0, 0, 0); appsAdd.Children.Add(ok);
            p.Children.Add(appsAdd);
            p.Children.Add(Hint("Слева название, справа адрес сайта, например twitch.tv. Правый клик по ярлыку удаляет его."));
            return p;
        }
        void AddSite()
        {
            var u = scUrl.Text.Trim(); if (u.Length == 0) return;
            if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) u = "https://" + u;
            var n = scName.Text.Trim();
            if (n.Length == 0) { try { n = new Uri(u).Host.Replace("www.", "").Split('.')[0]; n = char.ToUpper(n[0]) + n[1..]; } catch { n = u; } }
            shortcuts.Add(new Shortcut { Name = n, Target = u, IsSite = true }); Store.Save("shortcuts.json", shortcuts);
            scName.Text = scUrl.Text = ""; appsAdd.Visibility = Visibility.Collapsed; Keyboard.ClearFocus(); editing = false; RenderApps(); Toast("Ярлык добавлен");
        }
        void AddProgram()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Выбери программу", Filter = "Программы и ярлыки|*.exe;*.lnk;*.url;*.bat|Все файлы|*.*" };
            pinned = true; UpdatePin();
            if (dlg.ShowDialog() == true)
            {
                shortcuts.Add(new Shortcut { Name = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName), Target = dlg.FileName, IsSite = false });
                Store.Save("shortcuts.json", shortcuts); RenderApps(); Toast("Программа добавлена");
            }
            pinned = false; UpdatePin();
        }
        void RenderApps()
        {
            appsWrap.Children.Clear();
            foreach (var sc in shortcuts.ToList())
            {
                var holder = new Grid { Width = 40, Height = 40, HorizontalAlignment = HorizontalAlignment.Center };
                holder.Children.Add(LetterIcon(sc.Name));
                if (!sc.IsSite) { var bs = IconCache.ForFile(sc.Target); if (bs != null) { holder.Children.Clear(); holder.Children.Add(new Image { Source = bs, Width = 36, Height = 36 }); } }
                else _ = LoadSiteIcon(sc.Target, holder);
                var tile = Tile(holder, sc.Name);
                var item = sc;
                tile.MouseLeftButtonUp += (s, e) => { Launch(item.Target); if (!pinned) Close(true); };
                var cm = new ContextMenu(); var del = new MenuItem { Header = "Удалить ярлык" };
                del.Click += (s, e) => { shortcuts.Remove(item); Store.Save("shortcuts.json", shortcuts); RenderApps(); };
                cm.Items.Add(del); tile.ContextMenu = cm;
                appsWrap.Children.Add(tile);
            }
            if (opened) Resize(true);
        }
        async Task LoadSiteIcon(string url, Grid holder)
        {
            var bs = await IconCache.ForSite(url);
            if (bs == null) return;
            holder.Children.Clear();
            holder.Children.Add(new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromRgb(242, 242, 245)), Child = new Image { Source = bs, Width = 26, Height = 26 } });
        }

        // ---------- shelf (files dropped on the island) ----------
        List<string> shelf; WrapPanel shelfWrap; TextBlock shelfEmpty;
        FrameworkElement BuildShelf()
        {
            var p = new StackPanel();
            shelfEmpty = Hint("Полка пустая. Перетащи файлы прямо на остров, и они появятся здесь. Отсюда их можно перетащить в любую программу или открыть кликом.");
            p.Children.Add(shelfEmpty);
            shelfWrap = new WrapPanel(); p.Children.Add(shelfWrap);
            var clear = TextBtn("Очистить полку", () => { shelf.Clear(); Store.Save("shelf.json", shelf); RenderShelf(); });
            clear.HorizontalAlignment = HorizontalAlignment.Left; clear.Margin = new Thickness(0, 6, 0, 0);
            p.Children.Add(clear);
            return p;
        }
        void SetupDrop()
        {
            isl.AllowDrop = true;
            isl.DragEnter += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; closeTimer.Stop(); Open(); SetTab("shelf"); }
                e.Handled = true;
            };
            isl.DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            isl.Drop += (s, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
                {
                    foreach (var f in files) if (!shelf.Contains(f)) shelf.Add(f);
                    Store.Save("shelf.json", shelf); RenderShelf(); Toast($"На полке: {shelf.Count}");
                    if (PhoneNear) foreach (var f in files) if (File.Exists(f)) SendToPhone(f);
                }
            };
        }
        void RenderShelf()
        {
            shelfWrap.Children.Clear();
            shelf.RemoveAll(f => !File.Exists(f) && !Directory.Exists(f));
            shelfEmpty.Visibility = shelf.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var f in shelf.ToList())
            {
                UIElement icon;
                var bs = Directory.Exists(f) ? null : IconCache.ForFile(f);
                if (bs != null) icon = new Image { Source = bs, Width = 34, Height = 34 };
                else { var g = Glyph(G_Folder, 26); g.Height = 34; icon = g; }
                var name = System.IO.Path.GetFileName(f.TrimEnd('\\')); if (string.IsNullOrEmpty(name)) name = f;
                var tile = Tile(icon, name, 80); tile.ToolTip = f;
                Point down = default; bool dragged = false; var path = f;
                tile.PreviewMouseLeftButtonDown += (s, e) => { down = e.GetPosition(tile); dragged = false; };
                tile.PreviewMouseMove += (s, e) =>
                {
                    if (e.LeftButton != MouseButtonState.Pressed || dragged) return;
                    var p = e.GetPosition(tile);
                    if (Math.Abs(p.X - down.X) + Math.Abs(p.Y - down.Y) < 8) return;
                    dragged = true; pinned = true;
                    try { DragDrop.DoDragDrop(tile, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy | DragDropEffects.Move); } catch { }
                    pinned = false; UpdatePin();
                };
                tile.MouseLeftButtonUp += (s, e) => { if (!dragged) Launch(path); };
                var cm = new ContextMenu();
                var show = new MenuItem { Header = "Показать в папке" }; show.Click += (s, e) => { try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { } };
                var rem = new MenuItem { Header = "Убрать с полки" }; rem.Click += (s, e) => { shelf.Remove(path); Store.Save("shelf.json", shelf); RenderShelf(); };
                cm.Items.Add(show); cm.Items.Add(rem); if (File.Exists(path)) { AddDocTools(cm, path); AddPhoneItem(cm, path); } tile.ContextMenu = cm;
                shelfWrap.Children.Add(tile);
            }
            if (opened) Resize(true);
        }

        // ---------- clipboard history ----------
        List<string> clips; StackPanel clipList; bool ignoreClip;
        FrameworkElement BuildClip()
        {
            var p = new StackPanel();
            p.Children.Add(Hint("Последние скопированные тексты. Клик вставляет текст туда, где ты сейчас печатаешь."));
            clipList = new StackPanel();
            p.Children.Add(new ScrollViewer { Content = clipList, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var clear = TextBtn("Очистить историю", () => { clips.Clear(); Store.Save("clipboard.json", clips); RenderClips(); });
            clear.HorizontalAlignment = HorizontalAlignment.Left; clear.Margin = new Thickness(0, 8, 0, 0);
            p.Children.Add(clear);
            return p;
        }
        void OnClipboardChanged()
        {
            if (ignoreClip) { ignoreClip = false; return; }
            try
            {
                if (!Clipboard.ContainsText()) return;
                var t = Clipboard.GetText(); if (string.IsNullOrWhiteSpace(t) || t.Length > 20000) return;
                clips.Remove(t); clips.Insert(0, t); if (clips.Count > 30) clips.RemoveRange(30, clips.Count - 30);
                Store.Save("clipboard.json", clips); RenderClips();
            }
            catch { }
        }
        void RenderClips()
        {
            if (clipList == null) return;
            clipList.Children.Clear();
            if (clips.Count == 0) clipList.Children.Add(Hint("Пока пусто. Скопируй любой текст (Ctrl + C), и он появится здесь."));
            foreach (var c in clips)
            {
                var text = c.Replace("\r", "").Trim();
                var t = T(text.Length > 220 ? text[..220] + "…" : text, 12); t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxHeight = 36;
                var b = Card(t); b.Padding = new Thickness(10, 6, 10, 6); b.Margin = new Thickness(0, 0, 0, 5); b.Cursor = Cursors.Hand; b.ToolTip = "Вставить";
                var item = c;
                b.MouseEnter += (s, e) => b.Background = HoverBg; b.MouseLeave += (s, e) => b.Background = CardBg;
                b.MouseLeftButtonUp += async (s, e) => await PasteText(item);
                clipList.Children.Add(b);
            }
            if (opened) Resize(true);
        }
        async Task PasteText(string t)
        {
            try { ignoreClip = true; Clipboard.SetText(t); } catch { ignoreClip = false; Toast("Буфер обмена занят, попробуй ещё раз"); return; }
            var target = lastForeign;
            pinned = false; UpdatePin(); Close(true);
            if (target != IntPtr.Zero && Native.IsWindow(target))
            {
                Native.SetForegroundWindow(target);
                await Task.Delay(140);
                Native.SendCtrlV();
            }
            else Toast("Текст скопирован, вставь его через Ctrl + V");
        }

        // ---------- quick notes ----------
        TextBox notesBox; DispatcherTimer notesSave;
        FrameworkElement BuildNotes()
        {
            var p = new StackPanel();
            notesBox = MakeBox(double.NaN, true, 230);
            try { var f = System.IO.Path.Combine(Log.Dir, "notes.txt"); if (File.Exists(f)) notesBox.Text = File.ReadAllText(f); } catch { }
            notesSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            notesSave.Tick += (s, e) => { notesSave.Stop(); try { Directory.CreateDirectory(Log.Dir); File.WriteAllText(System.IO.Path.Combine(Log.Dir, "notes.txt"), notesBox.Text); } catch { } };
            notesBox.TextChanged += (s, e) => { notesSave.Stop(); notesSave.Start(); };
            p.Children.Add(notesBox);
            p.Children.Add(Hint("Заметки сохраняются сами. Пока ты печатаешь, остров не прячется."));
            return p;
        }

        // ---------- timers and alarms ----------
        List<AlarmItem> alarms; StackPanel alarmList; TextBox alText, alMin, alTime;
        FrameworkElement BuildTimer()
        {
            var p = new StackPanel();
            var quick = new WrapPanel();
            foreach (var (label, min) in new[] { ("1 мин", 1), ("5 мин", 5), ("10 мин", 10), ("15 мин", 15), ("30 мин", 30), ("1 час", 60) })
            { var b = TextBtn(label, () => AddAlarm(DateTime.Now.AddMinutes(min), alText.Text)); b.Margin = new Thickness(0, 0, 6, 6); quick.Children.Add(b); }
            p.Children.Add(quick);
            alText = MakeBox(ph: "Что напомнить (можно пусто)"); alText.Margin = new Thickness(0, 4, 0, 6); alText.ToolTip = "Что напомнить";
            p.Children.Add(Hint("Что напомнить (можно пусто):")); p.Children.Add(alText);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 6) };
            alMin = MakeBox(60); alMin.Text = "20";
            row.Children.Add(alMin); var l1 = T(" мин", 12, null, Dim); l1.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(l1);
            var go = TextBtn("Таймер", () => { if (int.TryParse(alMin.Text.Trim(), out var m) && m > 0 && m < 1440) AddAlarm(DateTime.Now.AddMinutes(m), alText.Text); else Toast("Напиши число минут"); }, true);
            go.Margin = new Thickness(8, 0, 18, 0); row.Children.Add(go);
            alTime = MakeBox(70); alTime.Text = DateTime.Now.AddHours(1).ToString("HH:00");
            row.Children.Add(alTime);
            var go2 = TextBtn("Будильник", () =>
            {
                if (TimeSpan.TryParse(alTime.Text.Trim().Replace('.', ':'), CultureInfo.InvariantCulture, out var ts) && ts.TotalHours < 24)
                { var w = DateTime.Today + ts; if (w <= DateTime.Now) w = w.AddDays(1); AddAlarm(w, alText.Text); }
                else Toast("Напиши время, например 07:30");
            }, true);
            go2.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(go2);
            p.Children.Add(row);
            alarmList = new StackPanel(); p.Children.Add(alarmList);
            return p;
        }
        void AddAlarm(DateTime when, string text)
        {
            alarms.Add(new AlarmItem { When = when, Text = string.IsNullOrWhiteSpace(text) ? null : text.Trim() });
            alarms.Sort((a, b) => a.When.CompareTo(b.When)); Store.Save("alarms.json", alarms);
            alText.Text = ""; Keyboard.ClearFocus(); editing = false;
            Toast("Напомню в " + when.ToString("HH:mm")); RenderAlarms();
        }
        void RenderAlarms()
        {
            if (alarmList == null) return;
            alarmList.Children.Clear();
            foreach (var a in alarms)
            {
                var left = a.When - DateTime.Now; if (left < TimeSpan.Zero) left = TimeSpan.Zero;
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
                var item = a;
                var x = Btn(Glyph(G_Close2, 10), () => { alarms.Remove(item); Store.Save("alarms.json", alarms); RenderAlarms(); }, "Отменить", 6, 8);
                DockPanel.SetDock(x, Dock.Right); row.Children.Add(x);
                var when = T(a.When.ToString("HH:mm") + "  ·  через " + (left.TotalHours >= 1 ? $"{(int)left.TotalHours} ч {left.Minutes} мин" : $"{left.Minutes}:{left.Seconds:00}"), 13, FontWeights.SemiBold);
                var sp = new StackPanel(); sp.Children.Add(when); if (a.Text != null) sp.Children.Add(T(a.Text, 11, null, Dim));
                row.Children.Add(sp);
                var c = Card(row); c.Padding = new Thickness(10, 6, 6, 6); c.Margin = new Thickness(0, 0, 0, 5);
                alarmList.Children.Add(c);
            }
            if (opened && tab == "timer") Resize(true);
        }
        async void CheckAlarms()
        {
            var due = alarms.Where(a => a.When <= DateTime.Now).ToList();
            if (due.Count == 0) { if (opened && tab == "timer" && alarms.Count > 0) RenderAlarms(); return; }
            foreach (var a in due) alarms.Remove(a);
            Store.Save("alarms.json", alarms); RenderAlarms();
            foreach (var a in due)
            {
                var msg = a.Text ?? "Время вышло";
                ShowBanner(G_Alarm, "⏰ " + msg, "Напоминание на " + a.When.ToString("HH:mm"), null, Color.FromRgb(255, 170, 60), 12);
                try { tray?.ShowBalloonTip(8000, "Остров Небула", msg, System.Windows.Forms.ToolTipIcon.Info); } catch { }
                for (int i = 0; i < 3; i++) { System.Media.SystemSounds.Exclamation.Play(); await Task.Delay(900); }
            }
        }

        // ---------- liked songs ----------
        StackPanel likesList;
        FrameworkElement BuildLikes()
        {
            var p = new StackPanel();
            likesList = new StackPanel();
            p.Children.Add(new ScrollViewer { Content = likesList, MaxHeight = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return p;
        }
        void RenderLikes()
        {
            if (likesList == null) return;
            likesList.Children.Clear();
            if (likes.Count == 0) likesList.Children.Add(Hint("Пока пусто. Нажми ♡ возле песни во вкладке «Музыка», и она сохранится здесь."));
            foreach (var l in likes)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
                var item = l;
                var btns = new StackPanel { Orientation = Orientation.Horizontal };
                btns.Children.Add(TextBtn("YouTube", () => Launch("https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(item.Title + " " + item.Artist))));
                btns.Children.Add(TextBtn("Яндекс", () => Launch("https://music.yandex.ru/search?text=" + Uri.EscapeDataString(item.Title + " " + item.Artist))));
                btns.Children.Add(Btn(Glyph(G_Close2, 10), () => { likes.Remove(item); Store.Save("likes.json", likes); RenderLikes(); RenderLike(); }, "Убрать", 6, 8));
                DockPanel.SetDock(btns, Dock.Right); row.Children.Add(btns);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(T(l.Title, 13, FontWeights.SemiBold)); sp.Children.Add(T(l.Artist + "  ·  " + l.At.ToString("dd.MM.yyyy"), 11, null, Dim));
                row.Children.Add(sp);
                var c = Card(row); c.Padding = new Thickness(10, 6, 8, 6); c.Margin = new Thickness(0, 0, 0, 5);
                likesList.Children.Add(c);
            }
            if (opened && tab == "likes") Resize(true);
        }

        // ---------- extra settings ----------
        void BuildExtraSettings(StackPanel p)
        {
            FrameworkElement Line(string label, UIElement ctrl)
            {
                var d = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
                DockPanel.SetDock(ctrl, Dock.Right); d.Children.Add(ctrl);
                var l = T(label, 13, FontWeights.SemiBold); l.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(l);
                return d;
            }
            StackPanel Choice(string current, (string id, string label)[] opts, Action<string> set)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var (id, label) in opts) { var b = TextBtn(label, () => { set(id); RebuildSettings(); }, id == current); sp.Children.Add(b); }
                return sp;
            }
            CheckBox Check(bool val, Action<bool> set)
            {
                var c = new CheckBox { IsChecked = val, VerticalAlignment = VerticalAlignment.Center };
                c.Click += (s, e) => { set(c.IsChecked == true); S.Save(); };
                return c;
            }
            p.Children.Add(Line("Тема", Choice(S.Theme, new[] { ("cover", "Цвет обложки"), ("black", "Чёрная"), ("glass", "Стекло") }, v => { S.Theme = v; S.Save(); ApplyTheme(); })));
            p.Children.Add(Line("Положение", Choice(S.Position, new[] { ("left", "Слева"), ("center", "По центру"), ("right", "Справа") }, v => { S.Position = v; S.Save(); PlaceIsland(); })));
            var size = new StackPanel { Orientation = Orientation.Horizontal };
            var sizeT = T(S.Scale + "%", 12, FontWeights.SemiBold); sizeT.VerticalAlignment = VerticalAlignment.Center; sizeT.Margin = new Thickness(0, 0, 8, 0);
            size.Children.Add(sizeT);
            size.Children.Add(TextBtn("−", () => { S.Scale = Math.Max(70, S.Scale - 10); S.Save(); PlaceIsland(); sizeT.Text = S.Scale + "%"; Resize(true); }));
            size.Children.Add(TextBtn("+", () => { S.Scale = Math.Min(140, S.Scale + 10); S.Save(); PlaceIsland(); sizeT.Text = S.Scale + "%"; Resize(true); }));
            p.Children.Add(Line("Размер острова", size));
            p.Children.Add(Line("Горячая клавиша", T(hotkeyText, 12, FontWeights.SemiBold, Dim)));
            p.Children.Add(Line("Прятать в играх и видео на весь экран", Check(S.HideFullscreen, v => S.HideFullscreen = v)));
            p.Children.Add(Line("Показывать громкость и яркость", Check(S.VolumeOsd, v => S.VolumeOsd = v)));
            p.Children.Add(Line("Прятать окно громкости Windows (Windows 10)", Check(S.HideWinOsd, v => S.HideWinOsd = v)));
            p.Children.Add(Line("Сообщения Telegram, Discord, WhatsApp", Check(S.MessageBanners, v => S.MessageBanners = v)));
            BuildMoreSettings(p);
        }
        void RebuildSettings()
        {
            var grid = (Grid)pages["settings"].Parent;
            int i = grid.Children.IndexOf(pages["settings"]);
            grid.Children.Remove(pages["settings"]);
            pages["settings"] = BuildSettings();
            grid.Children.Insert(i, pages["settings"]);
            SetTab("settings");
        }

        // ================= services =================
        bool lastPlugged; int lastBattery = -1; bool warned20, warned10; bool hiddenFs;
        void StartExtraServices()
        {
            likes = Store.Load("likes.json", new List<LikedSong>());
            shortcuts = Store.Load("shortcuts.json", new List<Shortcut> {
                new Shortcut { Name = "YouTube", Target = "https://www.youtube.com", IsSite = true },
                new Shortcut { Name = "ВКонтакте", Target = "https://vk.com", IsSite = true },
                new Shortcut { Name = "Telegram", Target = "https://web.telegram.org", IsSite = true },
                new Shortcut { Name = "Google", Target = "https://www.google.com", IsSite = true } });
            shelf = Store.Load("shelf.json", new List<string>());
            clips = Store.Load("clipboard.json", new List<string>());
            alarms = Store.Load("alarms.json", new List<AlarmItem>());
            trCache = Store.Load("translations.json", new Dictionary<string, List<string>>());
            RenderApps(); RenderShelf(); RenderClips(); RenderAlarms(); RenderLikes(); RenderLike();
            SetupDrop();

            var fast = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            fast.Tick += (s, e) => SyncVolume();
            fast.Start();

            var slow = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            int n = 0;
            slow.Tick += (s, e) =>
            {
                n++;
                CheckAlarms();
                var fg = Native.GetForegroundWindow();
                if (fg != IntPtr.Zero && fg != ownHwnd && (lyrWin == null || fg != new WindowInteropHelper(lyrWin).Handle)) lastForeign = fg;
                bool full = Native.FullscreenActive(ownHwnd);
                bool gm = full && S.GameStats;
                bool fs = full && S.HideFullscreen && !gm;
                if (fs != hiddenFs) { hiddenFs = fs; Visibility = fs ? Visibility.Hidden : Visibility.Visible; }
                if (gm != gameMode) { gameMode = gm; if (gm && opened) Close(true); UpdateMini(true); }
                HistoryTick(); ScheduleTick(); SleepTick();
                if (n % 2 == 0)
                {
                    if (S.MessageBanners) messages.Poll();
                    CheckPower();
                    if (gameMode) { gpuNow = Gpu.Read(); UpdateMini(); }
                }
            };
            slow.Start();

            messages.NewMessages += (app, count) =>
            {
                var col = app == "Telegram" ? Color.FromRgb(42, 171, 238) : app == "Discord" ? Color.FromRgb(88, 101, 242) : Color.FromRgb(37, 211, 102);
                ShowBanner(G_Msg, app, "Новое сообщение · непрочитанных: " + count, null, col, 3.5);
            };
            brightness.Changed += b => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (S.VolumeOsd) ShowBanner(G_Bright, "Яркость", null, b / 100.0, Color.FromRgb(255, 196, 64), 1.6, b + "%");
            }));
            brightness.Start(); brightnessOk = brightness.Ok;
            Closed += (s, e) => brightness.Dispose();
        }
        void CheckPower()
        {
            if (sys.Battery < 0) return;
            if (lastBattery >= 0 && sys.Plugged != lastPlugged)
            {
                if (sys.Plugged) ShowBanner(G_Bolt, "Зарядка подключена", null, sys.Battery / 100.0, Color.FromRgb(52, 199, 89), 3, sys.Battery + "%");
                else ShowBanner(G_Bolt, "Работа от батареи", null, sys.Battery / 100.0, Color.FromRgb(120, 120, 128), 2.5, sys.Battery + "%");
                warned20 = warned10 = false;
            }
            if (!sys.Plugged)
            {
                if (sys.Battery <= 10 && !warned10) { warned10 = warned20 = true; ShowBanner(G_Warn, "Очень мало заряда", "Подключи зарядку", sys.Battery / 100.0, Color.FromRgb(255, 69, 58), 6, sys.Battery + "%"); }
                else if (sys.Battery <= 20 && !warned20) { warned20 = true; ShowBanner(G_Warn, "Мало заряда", "Скоро стоит подключить зарядку", sys.Battery / 100.0, Color.FromRgb(255, 159, 10), 5, sys.Battery + "%"); }
            }
            lastPlugged = sys.Plugged; lastBattery = sys.Battery;
        }
    }
}
