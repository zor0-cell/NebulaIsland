using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NebulaIsland
{
    public partial class IslandWindow : Window
    {
        // ---------- look ----------
        const double OpenW = 540, MiniH = 32;
        static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
        static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        static readonly Brush Ink = Brushes.White;
        static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(165, 255, 255, 255));
        // --- Nebula glass theme ---
        static readonly Color Accent = Color.FromRgb(124, 108, 255);   // nebula violet
        static readonly Color Accent2 = Color.FromRgb(86, 170, 255);   // nebula blue
        static readonly Brush AccentBrush = Frozen(new LinearGradientBrush(Accent, Accent2, 45));
        static readonly Brush AccentSoft = new SolidColorBrush(Color.FromArgb(70, 124, 108, 255));
        static readonly Brush CardBg = new SolidColorBrush(Color.FromArgb(86, 20, 18, 44));   // glassy indigo
        static readonly Brush CardLine = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255)); // glass sheen
        static readonly Brush HoverBg = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
        static readonly Brush ActiveBg = new SolidColorBrush(Color.FromArgb(74, 124, 108, 255)); // accent-tinted
        static Brush Frozen(Brush b) { try { b.Freeze(); } catch { } return b; }
        const string G_Play = "", G_Pause = "", G_Prev = "", G_Next = "", G_Music = "", G_Gear = "",
            G_Pin = "", G_Pinned = "", G_Lyrics = "", G_Grid = "", G_Copy = "", G_Edit = "",
            G_Search = "", G_Reset = "", G_Timer = "", G_Plus = "", G_Minus = "";

        // ---------- state ----------
        readonly Settings S = Settings.Load();
        readonly MediaWatcher media = new MediaWatcher();
        readonly LyricsStore lyrics = new LyricsStore();
        readonly SysInfo sys = new SysInfo();
        bool opened, pinned, editing;
        string tab;
        readonly DispatcherTimer closeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        readonly DispatcherTimer peekTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };

        // ---------- elements ----------
        Border isl; Grid miniGrid; StackPanel fullPanel; RectangleGeometry clip;
        GradientStop stop0, stop1;
        Dictionary<string, (Border btn, TextBlock label)> tabBtns = new();
        Dictionary<string, FrameworkElement> pages = new();
        TextBlock pinGlyph;

        public IslandWindow()
        {
            Title = "Остров Небула";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = false;
            Width = OpenW + 40;
            Height = 520;
            FontFamily = UiFont;
            Foreground = Ink;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            PlaceIsland();
            SystemParameters.StaticPropertyChanged += (s, e) => { if (e.PropertyName == nameof(SystemParameters.WorkArea)) PlaceIsland(); };
            tab = System.Array.IndexOf(AllTabs, S.Tab) >= 0 ? S.Tab : "music";

            Content = Build();
            SourceInitialized += (s, e) => { HideFromAltTab(); InitWin32(); };
            Loaded += async (s, e) => { PlaceIsland(); SetTab(tab); UpdateMini(true); Resize(false); await StartServices(); };

            closeTimer.Tick += (s, e) => { closeTimer.Stop(); if (!IsMouseOverIsland()) Close(false); };
            peekTimer.Tick += (s, e) => { peekTimer.Stop(); if (!IsMouseOverIsland()) Close(false); };
            CreateTray();
        }

        void PlaceTopCenter()
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Left + (wa.Width - Width) / 2;
            Top = SystemParameters.PrimaryScreenHeight > 0 ? 0 : wa.Top;
        }

        // ---------- Win32: hide from Alt+Tab, keep on top ----------
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        void HideFromAltTab()
        {
            try
            {
                var h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, -20, (GetWindowLong(h, -20) | 0x80) & ~0x40000);
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                t.Tick += (s, e) => SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
                t.Start();
            }
            catch (Exception e) { Log.Write("alt-tab " + e.Message); }
        }

        // ---------- tray icon ----------
        System.Windows.Forms.NotifyIcon tray;
        void CreateTray()
        {
            try
            {
                var bmp = new System.Drawing.Bitmap(32, 32);
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(System.Drawing.Color.Transparent);
                    using var path = new System.Drawing.Drawing2D.GraphicsPath();
                    path.AddArc(2, 9, 14, 14, 90, 180); path.AddArc(16, 9, 14, 14, 270, 180); path.CloseFigure();
                    g.FillPath(System.Drawing.Brushes.Black, path);
                    using var pen = new System.Drawing.Pen(System.Drawing.Color.White, 2);
                    g.DrawPath(pen, path);
                }
                tray = new System.Windows.Forms.NotifyIcon { Icon = System.Drawing.Icon.FromHandle(bmp.GetHicon()), Text = "Остров Небула", Visible = true };
                var menu = new System.Windows.Forms.ContextMenuStrip();
                menu.Items.Add("Открыть остров", null, (s, e) => Dispatcher.Invoke(() => { pinned = true; UpdatePin(); Open(); }));
                menu.Items.Add("Текст песни в окне", null, (s, e) => Dispatcher.Invoke(OpenLyricsWindow));
                menu.Items.Add("Караоке", null, (s, e) => Dispatcher.Invoke(OpenKaraoke));
                var ny = new System.Windows.Forms.ToolStripMenuItem("❄ Новогодний снег") { Checked = S.NewYear, CheckOnClick = true };
                ny.Click += (s, e) => Dispatcher.Invoke(() => SetNewYear(ny.Checked));
                menu.Items.Add(ny);
                menu.Items.Add("☃ Слепить снеговика", null, (s, e) => Dispatcher.Invoke(MakeSnowman));
                menu.Items.Add("💥 Разрушить снеговиков", null, (s, e) => Dispatcher.Invoke(BreakSnowmen));
                menu.Items.Add("🚜 Вызвать снегоуборщик", null, (s, e) => Dispatcher.Invoke(CallPlow));
                menu.Items.Add("🎅 Позвать Санту", null, (s, e) => Dispatcher.Invoke(CallSanta));
                var auto = new System.Windows.Forms.ToolStripMenuItem("Запускать вместе с Windows") { Checked = Autostart.Get(), CheckOnClick = true };
                auto.Click += (s, e) => { auto.Checked = Autostart.Set(auto.Checked); };
                menu.Items.Add(auto);
                menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                menu.Items.Add("Закрыть остров", null, (s, e) => Dispatcher.Invoke(Quit));
                tray.ContextMenuStrip = menu;
                tray.MouseClick += (s, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) Dispatcher.Invoke(() => { if (opened) { pinned = false; UpdatePin(); Close(true); } else { pinned = true; UpdatePin(); Open(); } }); };
            }
            catch (Exception e) { Log.Write("tray " + e.Message); }
        }
        void Quit() { try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch { } Application.Current.Shutdown(); }

        // ================= UI building =================
        static TextBlock T(string s, double size = 13, FontWeight? w = null, Brush fg = null)
            => new TextBlock { Text = s, FontSize = size, FontWeight = w ?? FontWeights.Normal, Foreground = fg ?? Ink, TextTrimming = TextTrimming.CharacterEllipsis };
        static TextBlock Glyph(string g, double size = 14) => new TextBlock { Text = g, FontFamily = Icons, FontSize = size, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

        static Border Btn(UIElement content, Action click, string tip = null, double pad = 6, double radius = 8, Brush bg = null)
        {
            var b = new Border { Child = content, Padding = new Thickness(pad), CornerRadius = new CornerRadius(radius), Background = bg ?? Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
            var normal = b.Background;
            b.MouseEnter += (s, e) => { if (b.Tag as string != "on") { if (bg != null) b.Opacity = .86; else b.Background = HoverBg; } };
            b.MouseLeave += (s, e) => { if (b.Tag as string != "on") { b.Opacity = 1; b.Background = normal; } };
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click?.Invoke(); };
            return b;
        }
        static Border TextBtn(string text, Action click, bool primary = false)
        {
            var t = T(text, 12, FontWeights.SemiBold, primary ? Brushes.White : Ink);
            var b = Btn(t, click, null, 0, 9, primary ? AccentBrush : new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)));
            b.Padding = new Thickness(11, 5, 11, 5);
            b.BorderBrush = primary ? new SolidColorBrush(Color.FromArgb(120, 150, 170, 255)) : CardLine; b.BorderThickness = new Thickness(1);
            b.Margin = new Thickness(0, 0, 6, 0);
            return b;
        }
        static Border Card(UIElement child) => new Border { Child = child, Background = CardBg, BorderBrush = CardLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 9, 12, 9) };

        UIElement Build()
        {
            var root = new Grid();
            var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            stop0 = new GradientStop(Colors.Black, 0); stop1 = new GradientStop(Colors.Black, .5);
            grad.GradientStops.Add(stop0); grad.GradientStops.Add(stop1); grad.GradientStops.Add(stop2 = new GradientStop(Colors.Black, 1));
            isl = new Border
            {
                Background = grad, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 6, 0, 0), Width = 200, Height = MiniH, CornerRadius = new CornerRadius(MiniH / 2),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)), BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = .45, Color = Colors.Black },
            };
            clip = new RectangleGeometry();
            var inner = new Grid { ClipToBounds = true };
            isl.SizeChanged += (s, e) => { clip.Rect = new Rect(0, 0, Math.Max(0, isl.ActualWidth - 2), Math.Max(0, isl.ActualHeight - 2)); clip.RadiusX = clip.RadiusY = Math.Min(isl.CornerRadius.TopLeft, isl.ActualHeight / 2); };
            inner.Clip = clip;
            isl.Child = inner;

            miniGrid = new Grid { Height = MiniH, VerticalAlignment = VerticalAlignment.Top };
            inner.Children.Add(miniGrid);

            fullPanel = new StackPanel { Width = OpenW, Margin = new Thickness(16, 10, 16, 14), Opacity = 0, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
            fullPanel.Width = OpenW - 32;
            inner.Children.Add(fullPanel);
            inner.Children.Add(BuildBanner());
            fullPanel.Children.Add(BuildTabs());
            var pagesGrid = new Grid();
            pages["music"] = BuildMusic(); pages["lyrics"] = BuildLyrics(); pages["widgets"] = BuildWidgets(); pages["settings"] = BuildSettings(); BuildExtraPages();
            foreach (var p in pages.Values) pagesGrid.Children.Add(p);
            fullPanel.Children.Add(pagesGrid);
            fullPanel.SizeChanged += (s, e) => { if (opened) Resize(true); };

            isl.MouseEnter += (s, e) => HoverEnter();
            isl.MouseLeave += (s, e) => { closeTimer.Stop(); closeTimer.Start(); };
            root.Children.Add(isl);
            return root;
        }

        bool IsMouseOverIsland() => isl.IsMouseOver;

        FrameworkElement BuildTabs() => BuildTabBar();
        FrameworkElement BuildTabsOld()
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10), LastChildFill = false };
            foreach (var (id, g, label) in AllTabDefs)
            {
                var lab = T(label, 12, FontWeights.SemiBold); lab.Margin = new Thickness(6, 0, 0, 0); lab.VerticalAlignment = VerticalAlignment.Center;
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(Glyph(g, 13)); sp.Children.Add(lab);
                var b = Btn(sp, () => SetTab(id), label, 0, 8);
                b.Padding = new Thickness(8, 5, 8, 5); b.Margin = new Thickness(0, 0, 2, 0);
                DockPanel.SetDock(b, Dock.Left);
                row.Children.Add(b);
                tabBtns[id] = (b, lab);
            }
            pinGlyph = Glyph(G_Pin, 13);
            var pin = Btn(pinGlyph, () => { pinned = !pinned; UpdatePin(); }, "Не прятать остров", 6, 8);
            DockPanel.SetDock(pin, Dock.Right);
            row.Children.Add(pin);
            return row;
        }
        void UpdatePin() { pinGlyph.Text = pinned ? G_Pinned : G_Pin; pinGlyph.Opacity = pinned ? 1 : .6; }

        void SetTab(string id)
        {
            tab = id; S.Tab = id; S.Save();
            foreach (var kv in tabBtns)
            {
                bool on = kv.Key == id || (kv.Key == "more" && !InBar(id));
                kv.Value.btn.Tag = on ? "on" : null;
                kv.Value.btn.Background = on ? ActiveBg : Brushes.Transparent;
                kv.Value.label.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                kv.Value.btn.Opacity = on ? 1 : .7;
            }
            foreach (var kv in pages) kv.Value.Visibility = kv.Key == id ? Visibility.Visible : Visibility.Collapsed;
            if (pages.TryGetValue(id, out var shown)) AnimatePage(shown);
            if (id == "more" && searchBox != null) { RenderMoreTiles(); }
            ApplyTabColors();
            if (id == "control") _ = RefreshControl();
            if (id == "likes") RenderHistory();
            if (id == "calendar") RenderCalendarMonth();
            if (id == "chat" && chatList != null) RenderChat();
            if (id == "monitor") Dispatcher.BeginInvoke(new Action(RenderMonitor), DispatcherPriority.Background);
            if (id == "lyrics") Dispatcher.BeginInvoke(new Action(() => ScrollLyrics(true)), DispatcherPriority.Loaded);
            if (opened) Resize(true);
        }

        // ---------- open / close ----------
        void Open()
        {
            if (opened) return;
            DropBannerForOpen();
            opened = true;
            PlayAppear();
            fullPanel.IsHitTestVisible = true;
            miniGrid.IsHitTestVisible = false;
            Fade(miniGrid, 0, 120);
            Fade(fullPanel, 1, 260, 110);
            isl.CornerRadius = new CornerRadius(S.Radius);
            AnimateTint();
            Resize(true);
        }
        void Close(bool force)
        {
            if (!opened) return;
            if (!force && (pinned || editing || IsTyping())) return;
            opened = false;
            fullPanel.IsHitTestVisible = false;
            miniGrid.IsHitTestVisible = true;
            Fade(fullPanel, 0, 100);
            Fade(miniGrid, 1, 220, 150);
            isl.CornerRadius = new CornerRadius(MiniH / 2);
            AnimateTint();
            Resize(true);
        }
        bool IsTyping() => Keyboard.FocusedElement is TextBox tb && IsActive;
        void Peek(string toTab)
        {
            if (toTab != null) SetTab(toTab);
            Open(); closeTimer.Stop(); peekTimer.Stop(); peekTimer.Start();
        }
        static void Fade(UIElement e, double to, int ms, int delay = 0)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { BeginTime = TimeSpan.FromMilliseconds(delay) };
            e.BeginAnimation(OpacityProperty, a);
        }

        double miniW = 200;
        void Resize(bool animate)
        {
            double w, h;
            if (opened)
            {
                fullPanel.Measure(new Size(CurOpenW, double.PositiveInfinity));
                w = CurOpenW; h = fullPanel.DesiredSize.Height + 2;
            }
            else if (bannerOn) { w = BannerW; h = BannerH; }
            else { w = miniW; h = MiniH; }
            h = Math.Min(h, MaxIslandHeight);
            var (ease, ms) = OpenStyle();
            var dur = TimeSpan.FromMilliseconds(animate ? ms : 1);
            isl.BeginAnimation(WidthProperty, new DoubleAnimation(w, dur) { EasingFunction = ease });
            isl.BeginAnimation(HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease });
        }

        void AnimateTint() => ApplyTheme();

        // ================= mini pill =================
        string miniMode = "";
        TextBlock miniText; Border miniArt; StackPanel eq; TextBlock miniTitle;
        void UpdateMini(bool force = false)
        {
            string mode = gameMode ? "game" : media.State.Has ? "music" : focusRunning ? "timer" : "time";
            if (mode != miniMode || force)
            {
                miniMode = mode;
                miniGrid.Children.Clear();
                var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (mode == "music")
                {
                    miniArt = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(6), Background = ArtBrush(), Margin = new Thickness(0, 0, 8, 0) };
                    miniTitle = T(petSpeech ?? media.State.Title, 12, FontWeights.SemiBold); miniTitle.MaxWidth = petSpeech != null ? 420 : 190; miniTitle.VerticalAlignment = VerticalAlignment.Center;
                    eq = MakeEq();
                    if (S.Pet) sp.Children.Add(MakePet());
                    sp.Children.Add(miniArt); sp.Children.Add(miniTitle); sp.Children.Add(eq);
                    miniW = Math.Max(S.Pet ? 334 : 300, Math.Min(560, SpeechWidth() + 60));
                }
                else
                {
                    if (mode == "timer") { var g = Glyph(G_Timer, 12); g.Margin = new Thickness(0, 0, 6, 0); sp.Children.Add(g); }
                    if (mode == "time" && S.Pet) sp.Children.Add(MakePet());
                    else if (mode == "time" && S.Eyes) sp.Children.Add(MakeEyes());
                    miniText = T("", 12, FontWeights.SemiBold); miniText.VerticalAlignment = VerticalAlignment.Center;
                    sp.Children.Add(miniText);
                    if (mode == "game") { var gg = Glyph("\uE7FC", 12); gg.Margin = new Thickness(0, 0, 8, 0); sp.Children.Insert(0, gg); }
                    miniW = (mode == "timer" ? 180 : mode == "game" ? 360 : S.Pet ? 290 : S.Eyes ? 250 : 210) + (mode == "time" && S.NewYear ? 70 : 0);
                    if (mode == "time" && petSpeech != null) miniW = Math.Max(miniW, Math.Min(560, SpeechWidth() + (S.Pet ? 40 : 0)));
                }
                miniGrid.Children.Add(sp);
                if (!opened) Resize(true);
            }
            if (mode == "music") { }
            else if (mode == "game") miniText.Text = GameText();
            else if (mode == "timer") miniText.Text = $"{(focusMode == "focus" ? "Фокус" : "Перерыв")} {focusLeft / 60:00}:{focusLeft % 60:00}";
            else
            {
                var d = DateTime.Now; var ru = new CultureInfo("ru-RU");
                var pt = S.Pet ? (petSpeech ?? PetText()) : null;
                if (pt == null && S.NewYear) pt = NewYearText();
                miniText.Text = pt != null ? pt + "   " + d.ToString("HH:mm") : d.ToString("ddd d MMM", ru) + "   " + d.ToString("HH:mm");
            }
        }
        StackPanel MakeEq()
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0), Height = 12, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < 3; i++)
            {
                var r = new Rectangle { Width = 3, Height = 12, Fill = Ink, RadiusX = 1, RadiusY = 1, Margin = new Thickness(0, 0, 2, 0), VerticalAlignment = VerticalAlignment.Bottom, RenderTransformOrigin = new Point(.5, 1), RenderTransform = new ScaleTransform(1, .3) };
                p.Children.Add(r);
            }
            return p;
        }
        bool eqOn;
        void SetEq(bool on)
        {
            if (eq == null || (on == eqOn && eq.Tag != null)) return;
            eqOn = on; eq.Tag = 1; int i = 0;
            foreach (Rectangle r in eq.Children)
            {
                var st = (ScaleTransform)r.RenderTransform;
                if (on) st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.25, 1, TimeSpan.FromMilliseconds(420)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(i++ * 140), EasingFunction = new SineEase() });
                else { st.BeginAnimation(ScaleTransform.ScaleYProperty, null); st.ScaleY = .3; }
            }
        }
        Brush ArtBrush()
        {
            if (media.State.Art != null) return new ImageBrush(media.State.Art) { Stretch = Stretch.UniformToFill };
            return new LinearGradientBrush(Color.FromRgb(90, 90, 96), Color.FromRgb(30, 30, 34), 45);
        }

        // ================= music page =================
        Border mArt; TextBlock mArtGlyph, mTitle, mArtist, mSrc, mPlay, mT1, mT2, mLyr; Border mSrcPill; Canvas wave; Polyline wavePlayed; Line waveRest; Ellipse knob;
        FrameworkElement mHas, mEmpty;
        FrameworkElement BuildMusic()
        {
            var page = new Grid();
            var has = new StackPanel();
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mArtGlyph = Glyph(G_Music, 26);
            mArt = new Border { Width = 66, Height = 66, CornerRadius = new CornerRadius(12), Child = mArtGlyph, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = .4 } };
            row.Children.Add(mArt);
            var txt = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            mTitle = T("", 16, FontWeights.Bold); mArtist = T("", 12, null, Dim);
            mSrc = T("", 10, FontWeights.Bold);
            var dot = new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromRgb(30, 215, 96)), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            var srcSp = new StackPanel { Orientation = Orientation.Horizontal }; srcSp.Children.Add(dot); srcSp.Children.Add(mSrc);
            mSrcPill = new Border { Child = srcSp, Background = new SolidColorBrush(Color.FromArgb(80, 0, 0, 0)), CornerRadius = new CornerRadius(9), Padding = new Thickness(6, 2, 8, 2), Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            txt.Children.Add(mTitle); txt.Children.Add(mArtist); txt.Children.Add(mSrcPill);
            Grid.SetColumn(txt, 1); row.Children.Add(txt);
            var ctl = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            mPlay = Glyph(G_Pause, 24);
            ctl.Children.Add(Btn(Glyph(G_Prev, 16), () => media.Command("prev"), "Предыдущий", 9, 20));
            ctl.Children.Add(Btn(mPlay, () => { media.Command("play"); RenderPlay(); }, "Пауза / играть", 8, 22));
            ctl.Children.Add(Btn(Glyph(G_Next, 16), () => media.Command("next"), "Следующий", 9, 20));
            likeGlyph = Glyph(G_Heart, 15);
            ctl.Children.Add(likeBtn = Btn(likeGlyph, ToggleLike, "Понравилось", 9, 20));
            Grid.SetColumn(ctl, 2); row.Children.Add(ctl);
            has.Children.Add(row);

            wave = new Canvas { Height = 26, Margin = new Thickness(0, 8, 0, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, ClipToBounds = false };
            wavePlayed = new Polyline { Stroke = Ink, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
            waveRest = new Line { Stroke = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)), StrokeThickness = 2 };
            knob = new Ellipse { Width = 10, Height = 10, Fill = Ink };
            wave.Children.Add(waveRest); wave.Children.Add(wavePlayed); wave.Children.Add(knob);
            wave.MouseLeftButtonDown += (s, e) =>
            {
                var st = media.State; if (st.Dur <= 0) return;
                var x = e.GetPosition(wave).X / Math.Max(1, wave.ActualWidth);
                media.Command("seek", Math.Clamp(x, 0, 1) * st.Dur);
            };
            has.Children.Add(wave);
            var times = new DockPanel();
            mT1 = T("0:00", 11, null, Dim); mT2 = T("", 11, null, Dim);
            DockPanel.SetDock(mT2, Dock.Right); times.Children.Add(mT2); times.Children.Add(mT1);
            has.Children.Add(times);
            has.Children.Add(BuildVolumeRow());
            mLyr = T("", 14, FontWeights.Bold); mLyr.HorizontalAlignment = HorizontalAlignment.Center; mLyr.Margin = new Thickness(0, 6, 0, 0); mLyr.Visibility = Visibility.Collapsed;
            mLyr.Cursor = Cursors.Hand; mLyr.ToolTip = "Открыть текст в отдельном окне";
            mLyr.MouseLeftButtonUp += (s, e) => OpenLyricsWindow();
            has.Children.Add(mLyr);
            mHas = has;
            var empty = new StackPanel { Margin = new Thickness(0, 10, 0, 10) };
            var e1 = T("Сейчас ничего не играет", 14, FontWeights.SemiBold); e1.HorizontalAlignment = HorizontalAlignment.Center;
            var e2 = T("Включи музыку в Spotify, Яндекс Музыке, ВК или в браузере.", 12, null, Dim); e2.HorizontalAlignment = HorizontalAlignment.Center; e2.Margin = new Thickness(0, 4, 0, 0);
            empty.Children.Add(e1); empty.Children.Add(e2);
            mEmpty = empty;
            page.Children.Add(has); page.Children.Add(empty);
            return page;
        }
        void RenderMusic()
        {
            var st = media.State;
            mHas.Visibility = st.Has ? Visibility.Visible : Visibility.Collapsed;
            mEmpty.Visibility = st.Has ? Visibility.Collapsed : Visibility.Visible;
            if (!st.Has) return;
            mTitle.Text = st.Title; mArtist.Text = st.Artist; mSrc.Text = "Играет в " + MediaWatcher.AppName(st.App);
            mArt.Background = ArtBrush(); mArtGlyph.Visibility = st.Art == null ? Visibility.Visible : Visibility.Collapsed;
            RenderPlay();
        }
        void RenderPlay() { mPlay.Text = media.State.Playing ? G_Pause : G_Play; }
        static string Fmt(double s) => s > 0 && !double.IsInfinity(s) ? $"{(int)s / 60}:{(int)s % 60:00}" : "0:00";
        void DrawWave()
        {
            if (!opened || tab != "music" || !media.State.Has) return;
            double w = wave.ActualWidth, h = wave.ActualHeight; if (w <= 0) return;
            var st = media.State; double pos = st.Now, p = st.Dur > 0 ? pos / st.Dur : 0, px = Math.Clamp(p * w, 0, w), mid = h / 2;
            double amp = h * .45 * (st.Playing ? Math.Max(.12, Math.Min(1, curPeak * 1.4)) : .06), T0 = Environment.TickCount64 / 1000.0;
            var pts = new PointCollection();
            for (double x = 0; x <= px; x += 2) pts.Add(new Point(x, mid + Math.Sin(x / 6 - T0 * 9) * amp));
            if (pts.Count == 0) pts.Add(new Point(0, mid));
            wavePlayed.Points = pts;
            waveRest.X1 = px; waveRest.X2 = w; waveRest.Y1 = waveRest.Y2 = mid;
            Canvas.SetLeft(knob, Math.Max(0, px - 5)); Canvas.SetTop(knob, mid - 5);
            mT1.Text = Fmt(pos); mT2.Text = st.Dur > 0 ? "-" + Fmt(st.Dur - pos) : "";
        }

        // ================= lyrics page =================
        List<LyricLine> lyLines = new(); List<string> lyPlain = new(); string lyKey; double lyOff; int lyIdx = -2; string lyStatus = "";
        HashSet<string> lyTried = new();
        StackPanel lyList; ScrollViewer lyScroll; TextBlock lyHead, lyStatusT, lyEmpty; FrameworkElement lyBar, lySync, lyEditor; TextBox lyBox;
        FrameworkElement BuildLyrics()
        {
            var page = new StackPanel();
            var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            lyHead = T("", 12, null, Dim); lyHead.MaxWidth = 170; lyHead.VerticalAlignment = VerticalAlignment.Center; lyHead.Margin = new Thickness(0, 0, 8, 0);
            bar.Children.Add(lyHead);
            bar.Children.Add(TextBtn("В окно", OpenLyricsWindow, true));
            bar.Children.Add(TextBtn("Караоке", OpenKaraoke, true));
            bar.Children.Add(TextBtn("Найти", () => _ = FetchLyrics(true)));
            bar.Children.Add(TextBtn("Изменить", StartEdit));
            bar.Children.Add(TextBtn("Копировать", () => { var t = lyLines.Count > 0 ? string.Join("\n", lyLines.Select(l => l.X)) : string.Join("\n", lyPlain); if (t.Length > 0) { try { Clipboard.SetText(t); Toast("Текст скопирован"); } catch { } } }));
            bar.Children.Add(TextBtn("Перевод", async () => await ToggleTranslation()));
            var sync = new StackPanel { Orientation = Orientation.Horizontal };
            sync.Children.Add(TextBtn("−0,5 с", () => { lyOff -= .5; lyIdx = -2; }));
            sync.Children.Add(TextBtn("+0,5 с", () => { lyOff += .5; lyIdx = -2; }));
            lySync = sync; bar.Children.Add(sync);
            lyBar = bar; page.Children.Add(bar);
            lyStatusT = T("", 12, null, Dim); lyStatusT.Margin = new Thickness(0, 0, 0, 6); page.Children.Add(lyStatusT);
            lyEmpty = T("", 13, null, Dim); lyEmpty.TextWrapping = TextWrapping.Wrap; lyEmpty.Margin = new Thickness(0, 6, 0, 10); page.Children.Add(lyEmpty);
            lyList = new StackPanel();
            lyScroll = new ScrollViewer { Content = lyList, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Padding = new Thickness(0, 0, 0, 30) };
            page.Children.Add(lyScroll);
            lyBox = new TextBox
            {
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 260, FontSize = 14, Padding = new Thickness(10, 8, 10, 8),
                Background = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), Foreground = Ink, CaretBrush = Ink, BorderBrush = CardLine, BorderThickness = new Thickness(1),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, SelectionBrush = new SolidColorBrush(Accent)
            };
            StyleBox(lyBox); lyBox.Padding = new Thickness(10, 8, 10, 8); lyBox.VerticalContentAlignment = VerticalAlignment.Top; lyBox.Tag = "Вставь сюда текст песни";
            var edBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            edBar.Children.Add(TextBtn("Сохранить", SaveEdit, true));
            edBar.Children.Add(TextBtn("Отмена", () => { editing = false; RenderLyrics(); }));
            var hint = T("Можно с метками времени [01:23.45], тогда строки будут подсвечиваться.", 11, null, Dim); hint.VerticalAlignment = VerticalAlignment.Center; hint.TextWrapping = TextWrapping.Wrap; hint.MaxWidth = 300;
            edBar.Children.Add(hint);
            var ed = new StackPanel(); ed.Children.Add(lyBox); ed.Children.Add(edBar);
            lyEditor = ed; page.Children.Add(ed);
            return page;
        }
        void StartEdit()
        {
            if (!media.State.Has) return;
            lyBox.Text = lyrics.Get(media.State.Key) ?? "";
            editing = true; RenderLyrics();
            Activate(); lyBox.Focus(); Keyboard.Focus(lyBox);
        }
        void SaveEdit()
        {
            lyrics.Set(media.State.Key, lyBox.Text.Trim());
            editing = false; lyStatus = ""; LoadLyrics(); Toast(lyBox.Text.Trim().Length > 0 ? "Текст сохранён" : "Текст удалён");
        }
        void LoadLyrics()
        {
            var st = media.State; var key = st.Has ? st.Key : null;
            if (key != lyKey) { lyKey = key; lyOff = 0; lyStatus = ""; editing = false; trLines = null; }
            var raw = key != null ? lyrics.Get(key) ?? "" : "";
            lyLines = LyricsStore.ParseSynced(raw);
            lyPlain = lyLines.Count == 0 && raw.Trim().Length > 0 ? raw.Trim().Split('\n').Select(x => x.TrimEnd('\r')).ToList() : new List<string>();
            lyIdx = -2; RenderLyrics();
            if (S.ShowTranslation && raw.Length > 0) _ = EnsureTranslation(false);
            if (key != null && raw.Length == 0 && !lyTried.Contains(key)) _ = FetchLyrics(false);
        }
        async Task FetchLyrics(bool manual)
        {
            var st = media.State; if (!st.Has) return;
            var key = st.Key; lyTried.Add(key); lyStatus = "Ищу текст…"; RenderLyrics();
            var txt = await LyricsStore.Find(st.Title, st.Artist);
            if (lyKey != key) return;
            if (!string.IsNullOrWhiteSpace(txt)) { lyrics.Set(key, txt); lyStatus = ""; LoadLyrics(); }
            else { lyStatus = "Текст не найден. Вставь его сам кнопкой «Изменить»."; RenderLyrics(); }
        }
        void RenderLyrics()
        {
            var st = media.State; bool has = lyLines.Count > 0 || lyPlain.Count > 0;
            lyHead.Text = st.Has ? $"{st.Title} · {st.Artist}" : "Ничего не играет";
            lySync.Visibility = lyLines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            lyStatusT.Text = lyStatus; lyStatusT.Visibility = lyStatus.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            lyEditor.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
            lyScroll.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
            lyEmpty.Visibility = !has && !editing && lyStatus.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            lyEmpty.Text = st.Has ? "Текста пока нет. Нажми «Найти» или вставь свой через «Изменить»." : "Включи музыку, и здесь появится текст песни.";
            lyList.Children.Clear();
            if (lyLines.Count > 0)
                for (int li = 0; li < lyLines.Count; li++)
                {
                    var l = lyLines[li];
                    var tb = T(string.IsNullOrEmpty(l.X) ? "♪" : l.X, 16, FontWeights.Bold); tb.TextWrapping = TextWrapping.Wrap; tb.TextTrimming = TextTrimming.None; tb.Margin = new Thickness(0, 3, 0, 3);
                    tb.ToolTip = "Двойной клик: эта строка звучит сейчас";
                    var line = l;
                    var el = WithTranslation(tb, li, true); el.Opacity = .4;
                    el.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) { lyOff = line.T - media.State.Now; lyIdx = -2; } };
                    lyList.Children.Add(el);
                }
            else
                for (int li = 0; li < lyPlain.Count; li++) { var x = lyPlain[li]; var tb = T(x.Length == 0 ? " " : x, 15); tb.TextWrapping = TextWrapping.Wrap; tb.TextTrimming = TextTrimming.None; tb.Margin = new Thickness(0, 2, 0, 2); lyList.Children.Add(WithTranslation(tb, li, false)); }
            mLyr.Visibility = lyLines.Count > 0 && st.Has ? Visibility.Visible : Visibility.Collapsed;
            lyIdx = -2;
            PushLyricsWindow();
        }

        // ---------- separate lyrics window ----------
        LyricsWindow lyrWin;
        void OpenLyricsWindow()
        {
            if (lyrWin == null)
            {
                lyrWin = new LyricsWindow(S);
                lyrWin.LineChosen = i => { if (i >= 0 && i < lyLines.Count) { lyOff = lyLines[i].T - media.State.Now; lyIdx = -2; } };
                lyrWin.Closed += (s, e) => { lyrWin = null; S.LyrOpen = false; S.Save(); };
                lyrWin.Show();
            }
            else { if (lyrWin.WindowState == WindowState.Minimized) lyrWin.WindowState = WindowState.Normal; lyrWin.Activate(); }
            S.LyrOpen = true; S.Save();
            PushLyricsWindow();
            if (!pinned) Close(true);
        }
        void PushLyricsWindow()
        {
            PushKaraoke();
            if (lyrWin == null) return;
            var st = media.State;
            string emptyText = !st.Has ? "Включи музыку, и здесь появится текст песни."
                : lyStatus.Length > 0 ? lyStatus : "Текста пока нет. В острове: вкладка «Текст» → «Найти» или «Изменить».";
            lyrWin.SetContent(st.Has ? st.Title : "", st.Has ? st.Artist : "", lyLines, lyPlain, emptyText, S.ShowTranslation ? trLines : null);
            lyrWin.SetTint(st.Has && st.Tint.HasValue ? st.Tint.Value : Color.FromRgb(42, 42, 46));
        }
        void LyricsTick()
        {
            if (lyLines.Count == 0 || !media.State.Has) return;
            double t = media.State.Now + lyOff + .2; int i = -1;
            for (int k = 0; k < lyLines.Count; k++) { if (lyLines[k].T <= t) i = k; else break; }
            if (i == lyIdx) return;
            lyIdx = i;
            mLyr.Text = i >= 0 ? (string.IsNullOrEmpty(lyLines[i].X) ? "♪" : lyLines[i].X) : "♪";
            lyrWin?.SetIndex(i);
            for (int k = 0; k < lyList.Children.Count; k++) ((FrameworkElement)lyList.Children[k]).Opacity = k == i ? 1 : k < i ? .62 : .4;
            ScrollLyrics(false);
        }
        void ScrollLyrics(bool now)
        {
            if (lyIdx < 0 || lyIdx >= lyList.Children.Count || tab != "lyrics") return;
            var el = (FrameworkElement)lyList.Children[lyIdx];
            try
            {
                var y = el.TransformToAncestor(lyList).Transform(new Point(0, 0)).Y;
                lyScroll.ScrollToVerticalOffset(Math.Max(0, y - lyScroll.ViewportHeight / 2 + el.ActualHeight / 2));
            }
            catch { }
        }

        // ================= widgets page =================
        TextBlock ftTime, ftTitle, ftSub, ftGo; Path ftArc; bool focusRunning; string focusMode = "focus"; int focusLeft; DispatcherTimer focusTimer;
        StackPanel calBox; string calKey; TextBlock wxIcon, wxTemp, wxDesc, wxCity; StackPanel sysRows;
        FrameworkElement BuildWidgets()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition());
            g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition());

            // focus timer
            var ring = new Grid { Width = 58, Height = 58 };
            ring.Children.Add(new Ellipse { Stroke = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), StrokeThickness = 3 });
            ftArc = new Path { Stroke = new SolidColorBrush(Accent), StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            ring.Children.Add(ftArc);
            ftTime = T("25:00", 12, FontWeights.SemiBold); ftTime.HorizontalAlignment = HorizontalAlignment.Center; ftTime.VerticalAlignment = VerticalAlignment.Center;
            ring.Children.Add(ftTime);
            var ftInfo = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            ftTitle = T("Фокус", 13, FontWeights.Bold); ftSub = T("", 11, null, Dim);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            ftGo = Glyph(G_Play, 10); ftGo.Foreground = Brushes.Black;
            Border Round(UIElement c, Action a, bool white = false) { var b = Btn(c, a, null, 0, 12, white ? Brushes.White : new SolidColorBrush(Color.FromArgb(34, 255, 255, 255))); b.Width = 24; b.Height = 24; b.Margin = new Thickness(0, 0, 6, 0); if (c is FrameworkElement fe) { fe.HorizontalAlignment = HorizontalAlignment.Center; fe.VerticalAlignment = VerticalAlignment.Center; } return b; }
            btns.Children.Add(Round(ftGo, FocusToggle, true));
            btns.Children.Add(Round(Glyph(G_Minus, 10), () => FocusAdjust(-5)));
            btns.Children.Add(Round(Glyph(G_Plus, 10), () => FocusAdjust(5)));
            btns.Children.Add(Round(Glyph(G_Reset, 10), FocusReset));
            ftInfo.Children.Add(ftTitle); ftInfo.Children.Add(ftSub); ftInfo.Children.Add(btns);
            var ftRow = new StackPanel { Orientation = Orientation.Horizontal }; ftRow.Children.Add(ring); ftRow.Children.Add(ftInfo);
            var c1 = Card(ftRow); c1.Margin = new Thickness(0, 0, 4, 4); g.Children.Add(c1);

            calBox = new StackPanel();
            var c2 = Card(calBox); c2.Margin = new Thickness(4, 0, 0, 4); Grid.SetColumn(c2, 1); g.Children.Add(c2);

            var wx = new StackPanel();
            var wh = new DockPanel { Margin = new Thickness(0, 0, 0, 6) }; wxCity = T(S.City, 11, FontWeights.SemiBold, Dim); DockPanel.SetDock(wxCity, Dock.Right); wh.Children.Add(wxCity); wh.Children.Add(T("Погода", 11, FontWeights.SemiBold, Dim));
            var wrow = new StackPanel { Orientation = Orientation.Horizontal };
            wxIcon = T("·", 28); wxIcon.Width = 38; wxIcon.FontFamily = new FontFamily("Segoe UI Symbol"); wxIcon.VerticalAlignment = VerticalAlignment.Center;
            var wcol = new StackPanel { Margin = new Thickness(6, 0, 0, 0) }; wxTemp = T("--°", 26, FontWeights.Light); wxDesc = T("Загружаю…", 11, null, Dim);
            wcol.Children.Add(wxTemp); wcol.Children.Add(wxDesc); wrow.Children.Add(wxIcon); wrow.Children.Add(wcol);
            wx.Children.Add(wh); wx.Children.Add(wrow);
            var c3 = Card(wx); c3.Margin = new Thickness(0, 4, 4, 0); Grid.SetRow(c3, 1); g.Children.Add(c3);

            var sp = new StackPanel(); sp.Children.Add(new TextBlock { Text = "Система", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Dim, Margin = new Thickness(0, 0, 0, 6) });
            sysRows = new StackPanel(); sp.Children.Add(sysRows);
            var c4 = Card(sp); c4.Margin = new Thickness(4, 4, 0, 0); Grid.SetRow(c4, 1); Grid.SetColumn(c4, 1); g.Children.Add(c4);
            focusLeft = S.FocusMin * 60;
            return g;
        }
        int FocusDur() => (focusMode == "focus" ? S.FocusMin : S.BreakMin) * 60;
        void FocusDraw()
        {
            ftTime.Text = $"{focusLeft / 60:00}:{focusLeft % 60:00}";
            ftTitle.Text = focusMode == "focus" ? "Фокус" : "Перерыв";
            ftSub.Text = $"{S.FocusMin} + {S.BreakMin} мин";
            ftGo.Text = focusRunning ? G_Pause : G_Play;
            double frac = Math.Clamp(focusLeft / (double)Math.Max(1, FocusDur()), 0.0001, 0.9999), r = 27.5, c = 29;
            double a = frac * 2 * Math.PI;
            var end = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
            var fig = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false };
            fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, frac > .5, SweepDirection.Clockwise, true));
            ftArc.Data = new PathGeometry(new[] { fig });
            UpdateMini();
        }
        void FocusToggle()
        {
            if (focusTimer == null)
            {
                focusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                focusTimer.Tick += (s, e) =>
                {
                    focusLeft--;
                    if (focusLeft <= 0)
                    {
                        System.Media.SystemSounds.Exclamation.Play();
                        focusMode = focusMode == "focus" ? "break" : "focus"; focusLeft = FocusDur();
                        Toast(focusMode == "break" ? $"Фокус окончен, перерыв {S.BreakMin} мин" : "Перерыв окончен, снова фокус");
                        Peek("widgets");
                    }
                    FocusDraw();
                };
            }
            focusRunning = !focusRunning;
            if (focusRunning) focusTimer.Start(); else focusTimer.Stop();
            FocusDraw();
        }
        void FocusAdjust(int d) { S.FocusMin = Math.Clamp(S.FocusMin + d, 5, 120); S.Save(); if (!focusRunning && focusMode == "focus") focusLeft = FocusDur(); FocusDraw(); }
        void FocusReset() { focusRunning = false; focusTimer?.Stop(); focusMode = "focus"; focusLeft = FocusDur(); FocusDraw(); }

        static int IsoWeek(DateTime d) => ISOWeek.GetWeekOfYear(d);
        void RenderCalendar()
        {
            var d = DateTime.Today; var k = d.ToString("yyyyMMdd"); if (k == calKey) return; calKey = k;
            var ru = new CultureInfo("ru-RU");
            calBox.Children.Clear();
            var head = new DockPanel();
            var n = T(d.Day.ToString(), 30, FontWeights.SemiBold); n.Margin = new Thickness(0, -4, 8, 0);
            var dd = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            dd.Children.Add(T(d.ToString("ddd", ru).ToUpper(ru), 11, FontWeights.Bold));
            dd.Children.Add(T(d.ToString("MMM", ru).ToUpper(ru).TrimEnd('.'), 11, null, Dim));
            var wk = T("Неделя " + IsoWeek(d), 11, FontWeights.Bold, new SolidColorBrush(Color.FromRgb(156, 194, 255))); wk.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(wk, Dock.Right); head.Children.Add(wk); head.Children.Add(n); head.Children.Add(dd);
            calBox.Children.Add(head);
            var row = new UniformGrid { Columns = 7, Margin = new Thickness(0, 8, 0, 0) };
            var mon = d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
            string[] L = { "П", "В", "С", "Ч", "П", "С", "В" };
            for (int i = 0; i < 7; i++)
            {
                var x = mon.AddDays(i); bool today = x == d;
                var cell = new StackPanel();
                var a = T(L[i], 9, null, today ? Ink : Dim); a.HorizontalAlignment = HorizontalAlignment.Center;
                var b = T(x.Day.ToString(), 11, today ? FontWeights.Bold : FontWeights.Normal); b.HorizontalAlignment = HorizontalAlignment.Center;
                cell.Children.Add(a); cell.Children.Add(b);
                row.Children.Add(new Border { Child = cell, CornerRadius = new CornerRadius(8), Padding = new Thickness(0, 3, 0, 3), Background = today ? new SolidColorBrush(Accent) : Brushes.Transparent });
            }
            calBox.Children.Add(row);
        }

        static (string, string) Wmo(int c, bool day)
        {
            if (c == 0) return (day ? "☀" : "☾", "Ясно"); if (c <= 2) return ("⛅", "Переменная облачность"); if (c == 3) return ("☁", "Пасмурно");
            if (c <= 48) return ("≋", "Туман"); if (c <= 57) return ("☂", "Морось"); if (c <= 67) return ("☂", "Дождь"); if (c <= 77) return ("❄", "Снег");
            if (c <= 82) return ("☔", "Ливень"); if (c <= 86) return ("❄", "Снегопад"); return ("⚡", "Гроза");
        }
        async Task LoadWeather()
        {
            wxCity.Text = S.City;
            var url = string.Format(CultureInfo.InvariantCulture, "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&current=temperature_2m,weather_code,wind_speed_10m,is_day&timezone=auto&wind_speed_unit=ms", S.Lat, S.Lon);
            using var d = await Net.GetJson(url);
            try
            {
                var c = d.RootElement.GetProperty("current");
                var (ic, ds) = Wmo(c.GetProperty("weather_code").GetInt32(), c.GetProperty("is_day").GetInt32() == 1);
                int t = (int)Math.Round(c.GetProperty("temperature_2m").GetDouble());
                wxIcon.Text = ic; wxTemp.Text = (t > 0 ? "+" : "") + t + "°"; wxDesc.Text = $"{ds} · {Math.Round(c.GetProperty("wind_speed_10m").GetDouble())} м/с";
            }
            catch { wxDesc.Text = "Нет связи с сервером погоды"; }
        }

        void RenderSys()
        {
            sysRows.Children.Clear();
            void Row(string k, double? v, string val)
            {
                var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
                g.Children.Add(T(k, 11, null, Dim));
                if (v.HasValue)
                {
                    var bar = new Grid { Height = 4, VerticalAlignment = VerticalAlignment.Center };
                    bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)) });
                    var fill = new Border { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Background = new LinearGradientBrush(Accent, Color.FromRgb(125, 211, 252), 0) };
                    bar.Children.Add(fill);
                    bar.Loaded += (s, e) => fill.Width = bar.ActualWidth * Math.Clamp(v.Value, 0, 1);
                    bar.SizeChanged += (s, e) => fill.Width = bar.ActualWidth * Math.Clamp(v.Value, 0, 1);
                    Grid.SetColumn(bar, 1); g.Children.Add(bar);
                }
                var vt = T(val, 11); vt.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(vt, 2); g.Children.Add(vt);
                sysRows.Children.Add(g);
            }
            Row("CPU", sys.Cpu / 100, Math.Round(sys.Cpu) + "%");
            Row("RAM", sys.RamPct / 100, sys.RamUsedGb.ToString("0.0") + " ГБ");
            Row("Сеть ↓", null, SysInfo.Speed(sys.Down));
            Row("Сеть ↑", null, SysInfo.Speed(sys.Up));
            if (sys.Battery >= 0) Row("Батарея", sys.Battery / 100.0, (sys.Plugged ? "⚡" : "") + sys.Battery + "%");
        }

        // ================= settings page =================
        TextBox cityBox; CheckBox autoBox;
        FrameworkElement BuildSettings() => BuildSettingsMenu();
        FrameworkElement BuildSettingsOld()
        {
            var p = new StackPanel();
            FrameworkElement Line(string label, UIElement ctrl)
            {
                var d = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
                if (ctrl != null) { DockPanel.SetDock(ctrl, Dock.Right); d.Children.Add(ctrl); }
                var l = T(label, 13, FontWeights.SemiBold); l.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(l);
                return d;
            }
            cityBox = new TextBox { Text = S.City, Width = 150, FontSize = 13, Padding = new Thickness(6, 3, 6, 3), Background = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), Foreground = Ink, CaretBrush = Ink, BorderBrush = CardLine, VerticalContentAlignment = VerticalAlignment.Center };
            cityBox.GotKeyboardFocus += (s, e) => editing = true;
            cityBox.LostKeyboardFocus += (s, e) => editing = false;
            cityBox.KeyDown += async (s, e) => { if (e.Key == Key.Enter) await SetCity(); };
            cityBox.PreviewMouseLeftButtonDown += (s, e) => { Activate(); };
            var citySp = new StackPanel { Orientation = Orientation.Horizontal };
            citySp.Children.Add(cityBox); var ok = TextBtn("OK", async () => await SetCity()); ok.Margin = new Thickness(6, 0, 0, 0); citySp.Children.Add(ok);
            p.Children.Add(Line("Город для погоды", citySp));
            autoBox = new CheckBox { IsChecked = Autostart.Get(), VerticalAlignment = VerticalAlignment.Center };
            autoBox.Click += (s, e) => { autoBox.IsChecked = Autostart.Set(autoBox.IsChecked == true); Toast(autoBox.IsChecked == true ? "Остров будет запускаться вместе с Windows" : "Автозапуск выключен"); };
            p.Children.Add(Line("Запускать вместе с Windows", autoBox));
            var focusSp = new StackPanel { Orientation = Orientation.Horizontal };
            focusSp.Children.Add(TextBtn("Перерыв −", () => { S.BreakMin = Math.Max(1, S.BreakMin - 1); S.Save(); FocusDraw(); }));
            focusSp.Children.Add(TextBtn("Перерыв +", () => { S.BreakMin = Math.Min(30, S.BreakMin + 1); S.Save(); FocusDraw(); }));
            p.Children.Add(Line("Перерыв в фокус-таймере", focusSp));
            var note = T("Остров прячется, когда убираешь мышку. Булавка вверху справа оставляет его открытым. Значок острова есть справа внизу, возле часов.", 11, null, Dim);
            note.TextWrapping = TextWrapping.Wrap; note.TextTrimming = TextTrimming.None; note.Margin = new Thickness(0, 8, 0, 10);
            p.Children.Add(note);
            var quit = TextBtn("Закрыть остров", Quit); quit.HorizontalAlignment = HorizontalAlignment.Left;
            BuildExtraSettings(p);
            quit.Margin = new Thickness(0, 10, 0, 0);
            p.Children.Add(quit);
            return new ScrollViewer { Content = p, MaxHeight = 470, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }
        async Task SetCity()
        {
            var q = cityBox.Text.Trim(); if (q.Length == 0) return;
            using var d = await Net.GetJson("https://geocoding-api.open-meteo.com/v1/search?count=1&language=ru&name=" + Uri.EscapeDataString(q));
            try
            {
                var r = d.RootElement.GetProperty("results")[0];
                S.City = r.GetProperty("name").GetString(); S.Lat = r.GetProperty("latitude").GetDouble(); S.Lon = r.GetProperty("longitude").GetDouble(); S.Save();
                cityBox.Text = S.City; editing = false; Keyboard.ClearFocus(); Toast("Город: " + S.City); await LoadWeather();
            }
            catch { Toast("Город не найден"); }
        }

        // ================= toast =================
        Popup toastPop; TextBlock toastText; DispatcherTimer toastTimer;
        void Toast(string msg)
        {
            if (toastPop == null)
            {
                toastText = T("", 12, FontWeights.SemiBold);
                toastPop = new Popup { AllowsTransparency = true, Placement = PlacementMode.Bottom, PlacementTarget = isl, StaysOpen = true, Child = new Border { Child = toastText, Background = new SolidColorBrush(Color.FromArgb(230, 20, 20, 22)), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 8, 0, 0) } };
                toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
                toastTimer.Tick += (s, e) => { toastTimer.Stop(); toastPop.IsOpen = false; };
            }
            toastText.Text = msg; toastPop.HorizontalOffset = 0; toastPop.IsOpen = false; toastPop.IsOpen = true;
            toastTimer.Stop(); toastTimer.Start();
        }

        // ================= services =================
        async Task StartServices()
        {
            media.TrackChanged += () => Dispatcher.Invoke(() =>
            {
                RenderMusic(); UpdateMini(true); AnimateTint(); LoadLyrics(); RenderLike();
                if (media.State.Has) Peek(tab == "widgets" || tab == "settings" ? "music" : null);
            });
            media.ArtReady += () => Dispatcher.Invoke(() => { RenderMusic(); UpdateMini(true); AnimateTint(); PushLyricsWindow(); });
            media.Updated += () => Dispatcher.Invoke(() => { RenderPlay(); UpdateMini(); });
            RenderMusic(); RenderLyrics(); RenderCalendar(); FocusDraw(); sys.Sample(); RenderSys();

            var mediaTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            bool busy = false;
            mediaTimer.Tick += async (s, e) => { if (busy) return; busy = true; try { await media.Poll(); } finally { busy = false; } };
            mediaTimer.Start();
            var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            int n = 0;
            clock.Tick += (s, e) => { UpdateMini(); RenderCalendar(); if (++n % 2 == 0) { sys.Sample(); if (opened && tab == "widgets") RenderSys(); } };
            clock.Start();
            var wxTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(20) };
            wxTimer.Tick += async (s, e) => await LoadWeather();
            wxTimer.Start();
            CompositionTarget.Rendering += (s, e) => { UpdateEq(); UpdateGlow(); DrawWave(); LyricsTick(); KaraokeTick(); UpdateEyes(); UpdatePet(); UpdateBeatEdge(); UpdateIslandGarland(); PlaceClaudePill(); };
            StartExtraServices();
            StartMoreServices();
            StartImprove();
            if (S.LyrOpen) OpenLyricsWindow();
            await media.Start();
            await media.Poll();
            await LoadWeather();
        }
    }
}
