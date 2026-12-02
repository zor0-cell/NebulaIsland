using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace NebulaIsland
{
    public partial class IslandWindow
    {
        static readonly CultureInfo Ru = new CultureInfo("ru-RU");
        static readonly string[] Palette = { "#E5484D", "#F76B15", "#FFC53D", "#30A46C", "#12A594", "#3E63DD", "#8E4EC6", "#D6409F" };
        static Color Hex(string h) => (Color)ColorConverter.ConvertFromString(h);

        // ================= look: appear animation, glow, tab colours =================
        Rectangle shimmer; bool glowWasOn;
        void PlayAppear()
        {
            if (!S.Animations) return;
            try
            {
                isl.RenderTransformOrigin = new Point(.5, 0);
                var sc = new ScaleTransform(.94, .94); isl.RenderTransform = sc;
                var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .5 };
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(.94, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease });
                sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.94, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease });
                if (shimmer == null && isl.Child is Grid inner)
                {
                    var br = new LinearGradientBrush { StartPoint = new Point(0, .5), EndPoint = new Point(1, .5) };
                    br.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
                    br.GradientStops.Add(new GradientStop(Color.FromArgb(46, 255, 255, 255), .5));
                    br.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
                    shimmer = new Rectangle { Fill = br, Width = 180, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = new TranslateTransform(-200, 0) };
                    inner.Children.Add(shimmer);
                }
                if (shimmer != null)
                    ((TranslateTransform)shimmer.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-200, CurOpenW + 40, TimeSpan.FromMilliseconds(900)) { BeginTime = TimeSpan.FromMilliseconds(120), EasingFunction = new SineEase() });
            }
            catch { }
        }
        void UpdateGlow()
        {
            if (isl.Effect is not DropShadowEffect fx) return;
            if (!S.Glow || !media.State.Has)
            {
                if (glowWasOn) { fx.Color = Colors.Black; fx.BlurRadius = 18; fx.ShadowDepth = 4; glowWasOn = false; ApplyRim(); }
                return;
            }
            glowWasOn = true;
            var c = media.State.Tint ?? Accent;
            var bright = Color.FromRgb((byte)Math.Min(255, c.R * 1.5 + 30), (byte)Math.Min(255, c.G * 1.5 + 30), (byte)Math.Min(255, c.B * 1.5 + 30));
            double p = media.State.Playing ? Math.Min(1, curPeak * 1.5) : 0;
            fx.Color = bright; fx.ShadowDepth = 0; fx.BlurRadius = 16 + p * 34; fx.Opacity = .45 + p * .5;
            isl.BorderBrush = new SolidColorBrush(Color.FromArgb((byte)(70 + p * 150), bright.R, bright.G, bright.B));
        }
        Color? TabColorFor(string t) => S.TabColors != null && S.TabColors.TryGetValue(t, out var h) && !string.IsNullOrEmpty(h) ? Hex(h) : null;
        void ApplyTabColors()
        {
            foreach (var kv in tabBtns)
            {
                var c = TabColorFor(kv.Key);
                bool on = kv.Key == tab || (kv.Key == "more" && !InBar(tab));
                if (on) kv.Value.btn.Background = c.HasValue ? new SolidColorBrush(Color.FromArgb(150, c.Value.R, c.Value.G, c.Value.B)) : ActiveBg;
            }
            if (opened) ApplyTheme();
        }

        // ================= game mode pill =================
        bool gameMode; (int load, int temp)? gpuNow;
        string GameText()
        {
            var t = $"CPU {sys.Cpu:0}%  ·  RAM {sys.RamUsedGb:0.0} ГБ";
            if (gpuNow.HasValue) t += $"  ·  GPU {gpuNow.Value.load}%  {gpuNow.Value.temp}°C";
            return t;
        }

        // ================= listening history =================
        List<PlayRecord> history; string histKey; int histSec; bool histSaved;
        void HistoryTick()
        {
            var st = media.State;
            if (!st.Has || !st.Playing) return;
            if (st.Key != histKey) { histKey = st.Key; histSec = 0; histSaved = false; }
            if (++histSec >= 30 && !histSaved)
            {
                histSaved = true;
                history.Add(new PlayRecord { Title = st.Title, Artist = st.Artist, App = MediaWatcher.AppName(st.App), At = DateTime.Now });
                if (history.Count > 3000) history.RemoveRange(0, history.Count - 3000);
                Store.Save("history.json", history);
                if (opened && tab == "likes" && songsMode != "likes") RenderHistory();
            }
        }
        string songsMode = "likes"; FrameworkElement likesHost; StackPanel histList; ScrollViewer histScroll; StackPanel songsBar;
        FrameworkElement BuildSongs()
        {
            var p = new StackPanel();
            songsBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            p.Children.Add(songsBar);
            likesHost = BuildLikes(); p.Children.Add(likesHost);
            histList = new StackPanel();
            histScroll = new ScrollViewer { Content = histList, MaxHeight = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
            p.Children.Add(histScroll);
            RenderSongsBar();
            return p;
        }
        void RenderSongsBar()
        {
            songsBar.Children.Clear();
            foreach (var (id, label) in new[] { ("likes", "♡ Понравилось"), ("today", "Сегодня"), ("week", "За неделю") })
                songsBar.Children.Add(TextBtn(label, () => { songsMode = id; RenderSongsBar(); likesHost.Visibility = id == "likes" ? Visibility.Visible : Visibility.Collapsed; histScroll.Visibility = id == "likes" ? Visibility.Collapsed : Visibility.Visible; RenderHistory(); if (opened) Resize(true); }, songsMode == id));
        }
        void RenderHistory()
        {
            if (histList == null || history == null) return;
            histList.Children.Clear();
            if (songsMode == "today")
            {
                var today = history.Where(h => h.At.Date == DateTime.Today).OrderByDescending(h => h.At).ToList();
                histList.Children.Add(Hint(today.Count == 0 ? "Сегодня ты ещё ничего не слушал. Песня попадает сюда, если играла хотя бы 30 секунд." : $"Сегодня: {today.Count} песен"));
                foreach (var h in today)
                {
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                    var tm = T(h.At.ToString("HH:mm"), 12, FontWeights.SemiBold, Dim); tm.Width = 44; DockPanel.SetDock(tm, Dock.Left); row.Children.Add(tm);
                    row.Children.Add(T(h.Title + "  ·  " + h.Artist, 12));
                    histList.Children.Add(row);
                }
            }
            else if (songsMode == "week")
            {
                var since = DateTime.Today.AddDays(-6);
                var week = history.Where(h => h.At >= since).ToList();
                var top = week.GroupBy(h => h.Title + "\u0001" + h.Artist).Select(g => (t: g.First().Title, a: g.First().Artist, n: g.Count())).OrderByDescending(x => x.n).Take(15).ToList();
                histList.Children.Add(Hint(week.Count == 0 ? "За неделю пока пусто." : $"За неделю: {week.Count} прослушиваний, {week.Select(h => h.Title + h.Artist).Distinct().Count()} разных песен. Самые частые:"));
                int i = 1;
                foreach (var x in top)
                {
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                    var n = T(x.n + " раз", 12, FontWeights.SemiBold, Dim); DockPanel.SetDock(n, Dock.Right); row.Children.Add(n);
                    var num = T(i++ + ".", 12, FontWeights.Bold); num.Width = 24; DockPanel.SetDock(num, Dock.Left); row.Children.Add(num);
                    row.Children.Add(T(x.t + "  ·  " + x.a, 12));
                    histList.Children.Add(row);
                }
            }
            if (opened && tab == "likes") Resize(true);
        }

        // ================= control centre =================
        Border wifiTile, btTile, caffTile, themeTile; TextBlock wifiState, btState, caffState, themeState, recText, sleepText, brightPct; StackPanel devicesPanel; DateTime? sleepAt;
        SliderBar brightSlider; bool caffeineOn; int pendingBright = -1; bool brightRunning;
        FrameworkElement BuildControl()
        {
            var p = new StackPanel();
            var tiles = new UniformGrid { Columns = 3 };
            Border MakeTile(string glyph, string label, out TextBlock state, Action click)
            {
                var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var g = Glyph(glyph, 18); g.Margin = new Thickness(0, 0, 0, 4); sp.Children.Add(g);
                var l = T(label, 11, FontWeights.SemiBold); l.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(l);
                state = T("", 10, null, Dim); state.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(state);
                var b = Btn(sp, click, label, 6, 16, CardBg); b.Margin = new Thickness(0, 0, 8, 8); b.Height = 78;
                tiles.Children.Add(b); return b;
            }
            wifiTile = MakeTile("", "Wi-Fi", out wifiState, async () => await ToggleRadio("wifi"));
            btTile = MakeTile("", "Bluetooth", out btState, async () => await ToggleRadio("bt"));
            MakeTile("", "Не беспокоить", out var dnd, () => Launch("ms-settings:quiethours")); dnd.Text = "открыть";
            MakeTile("", "Ночной свет", out var nl, () => Launch("ms-settings:nightlight")); nl.Text = "открыть";
            caffTile = MakeTile("☕", "Не гаснуть", out caffState, () => { caffeineOn = !caffeineOn; SysControl.Caffeine(caffeineOn); PaintToggle(caffTile, caffState, caffeineOn, caffeineOn ? "вкл" : "выкл"); Toast(caffeineOn ? "ПК и экран не будут гаснуть" : "Обычный режим сна"); });
            themeTile = MakeTile("🌓", "Тема Windows", out themeState, () => { bool light = !SysControl.IsWindowsLight(); SysControl.SetWindowsTheme(light); themeState.Text = light ? "светлая" : "тёмная"; Toast(light ? "Windows: светлая тема" : "Windows: тёмная тема"); });
            PaintToggle(caffTile, caffState, caffeineOn, caffeineOn ? "вкл" : "выкл");
            themeState.Text = SysControl.IsWindowsLight() ? "светлая" : "тёмная";
            p.Children.Add(GroupCard("Быстрые настройки", tiles));

            var hwnd = Hwnd();
            bool hasBright = Brightness.Supported(hwnd);
            var av = new StackPanel();
            if (hasBright)
            {
                brightPct = T("", 12, null, Dim); brightPct.VerticalAlignment = VerticalAlignment.Center; brightPct.MinWidth = 40; brightPct.TextAlignment = TextAlignment.Right;
                brightSlider = new SliderBar(210) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
                int cur = Brightness.Get(hwnd); if (cur >= 0) { brightSlider.Value = cur / 100.0; brightPct.Text = cur + "%"; }
                brightSlider.Changed += v => { int pct = (int)Math.Round(v * 100); brightPct.Text = pct + "%"; SetBrightnessThrottled(pct); };
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 6) };
                var g = Glyph("", 16); g.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(g, Dock.Left); row.Children.Add(g);
                DockPanel.SetDock(brightPct, Dock.Right); row.Children.Add(brightPct);
                DockPanel.SetDock(brightSlider, Dock.Right); row.Children.Add(brightSlider);
                var lab = T("Яркость", 13, FontWeights.SemiBold); lab.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(lab);
                av.Children.Add(row);
            }
            if (sound.Available)
            {
                var vpct = T("", 12, null, Dim); vpct.VerticalAlignment = VerticalAlignment.Center; vpct.MinWidth = 40; vpct.TextAlignment = TextAlignment.Right;
                var vs = new SliderBar(210) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
                float cv = sound.Volume; if (cv >= 0) { vs.Value = cv; vpct.Text = Math.Round(cv * 100) + "%"; }
                vs.Changed += v => { sound.Volume = (float)v; vpct.Text = Math.Round(v * 100) + "%"; };
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 6) };
                var g = Glyph("", 16); g.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(g, Dock.Left); row.Children.Add(g);
                DockPanel.SetDock(vpct, Dock.Right); row.Children.Add(vpct);
                DockPanel.SetDock(vs, Dock.Right); row.Children.Add(vs);
                var lab = T("Громкость", 13, FontWeights.SemiBold); lab.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(lab);
                av.Children.Add(row);
            }

            if (hasBright || sound.Available) p.Children.Add(GroupCard("Экран и звук", av));

            devicesPanel = new StackPanel();
            p.Children.Add(GroupCard("Звук выводится на", devicesPanel));

            var acts = new UniformGrid { Columns = 3 };
            Border ActionTile(string icon, string label, Action click)
            {
                var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var g = IconImg(icon, 28); g.Margin = new Thickness(0, 0, 0, 6); sp.Children.Add(g);
                var l = T(label, 11, FontWeights.SemiBold); l.HorizontalAlignment = HorizontalAlignment.Center; l.TextAlignment = TextAlignment.Center; l.TextWrapping = TextWrapping.Wrap; sp.Children.Add(l);
                var b = Btn(sp, click, label, 6, 14, CardBg); b.Height = 74; b.Margin = new Thickness(0, 0, 8, 8); b.BorderBrush = CardLine; b.BorderThickness = new Thickness(1);
                acts.Children.Add(b); return b;
            }
            ActionTile("screenshot", "Скриншот", async () => await TakeScreenshot());
            recText = T("Голосовая заметка", 11, FontWeights.SemiBold); recText.HorizontalAlignment = HorizontalAlignment.Center; recText.TextAlignment = TextAlignment.Center; recText.TextWrapping = TextWrapping.Wrap;
            var recSp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var recG = IconImg("mic", 28); recG.Margin = new Thickness(0, 0, 0, 6); recSp.Children.Add(recG); recSp.Children.Add(recText);
            var rec = Btn(recSp, ToggleRecording, "Записать голос", 6, 14, CardBg); rec.Height = 74; rec.Margin = new Thickness(0, 0, 8, 8); rec.BorderBrush = CardLine; rec.BorderThickness = new Thickness(1);
            acts.Children.Add(rec);
            ActionTile("snip", "Скриншот области", () => Launch("ms-screenclip:"));
            ActionTile("record", "Запись экрана", () => { SysControl.ToggleRecord(); Toast("Win+Alt+R · запись Game Bar (ещё раз — стоп)"); });
            ActionTile("desktop", "Рабочий стол", SysControl.ShowDesktop);
            ActionTile("snowman", "Снеговик", MakeSnowman);
            ActionTile("boom", "Разрушить", BreakSnowmen);
            ActionTile("plow", "Убрать снег", CallPlow);
            p.Children.Add(GroupCard("Быстрые действия", acts));

            var sleepBox = new StackPanel();
            var sl = new WrapPanel();
            foreach (var (label, min) in new[] { ("Выкл", 0), ("15 мин", 15), ("30 мин", 30), ("45 мин", 45), ("1 час", 60) })
                sl.Children.Add(TextBtn(label, () => { sleepAt = min == 0 ? null : DateTime.Now.AddMinutes(min); RenderSleep(); Toast(min == 0 ? "Таймер сна выключен" : $"Музыка остановится через {min} мин"); }));
            sleepBox.Children.Add(sl);
            sleepText = T("", 12, null, Dim); sleepText.Margin = new Thickness(0, 6, 0, 0); sleepBox.Children.Add(sleepText);
            p.Children.Add(GroupCard("Таймер сна для музыки", sleepBox));

            var pw = new WrapPanel();
            pw.Children.Add(TextBtn("🌙 Сон", SysControl.Sleep));
            pw.Children.Add(TextBtn("🔒 Блокировка", () => SysControl.LockWorkStation()));
            pw.Children.Add(DangerBtn("🔁 Перезагрузка", "Точно? нажми ещё раз", SysControl.Restart));
            pw.Children.Add(DangerBtn("⏻ Выключение", "Точно? нажми ещё раз", SysControl.Shutdown));
            p.Children.Add(GroupCard("Питание", pw));
            return new ScrollViewer { Content = p, MaxHeight = PageMaxH, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }
        static TextBlock Section(string s) { var t = T(s, 12, FontWeights.Bold, Dim); t.Margin = new Thickness(0, 10, 0, 6); return t; }
        Border GroupCard(string title, UIElement body)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            head.Children.Add(new Border { Width = 4, Height = 15, CornerRadius = new CornerRadius(2), Background = AccentBrush, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
            var tt = T(title, 13, FontWeights.SemiBold); tt.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(tt);
            var inner = new StackPanel();
            inner.Children.Add(head); inner.Children.Add(body);
            return new Border { Child = inner, Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)), BorderBrush = CardLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 13, 14, 13), Margin = new Thickness(0, 0, 0, 10) };
        }
        // Colour icons bundled into the exe (Resource) — Twemoji set, CC-BY 4.0.
        static readonly Dictionary<string, ImageSource> iconCache = new();
        static ImageSource IconSrc(string name)
        {
            if (iconCache.TryGetValue(name, out var s)) return s;
            ImageSource r = null;
            try
            {
                using var st = typeof(IslandWindow).Assembly.GetManifestResourceStream($"icons.{name}.png");
                if (st != null) { var b = new System.Windows.Media.Imaging.BitmapImage(); b.BeginInit(); b.StreamSource = st; b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; b.EndInit(); b.Freeze(); r = b; }
            }
            catch { }
            iconCache[name] = r; return r;
        }
        static Image IconImg(string name, double size)
        {
            var im = new Image { Source = IconSrc(name), Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
            return im;
        }
        void PaintToggle(Border tile, TextBlock state, bool on, string text) { if (state != null) state.Text = text; if (tile != null) tile.Background = on ? new SolidColorBrush(Color.FromArgb(200, Accent.R, Accent.G, Accent.B)) : CardBg; }
        IntPtr Hwnd() => new System.Windows.Interop.WindowInteropHelper(this).Handle;
        void SetBrightnessThrottled(int pct)
        {
            pendingBright = pct;
            if (brightRunning) return;
            brightRunning = true; var h = Hwnd();
            Task.Run(async () => { while (true) { int p = pendingBright; pendingBright = -1; if (p < 0) break; Brightness.Set(h, p); await Task.Delay(80); } brightRunning = false; });
        }
        Border DangerBtn(string label, string confirm, Action act)
        {
            var t = T(label, 12, FontWeights.SemiBold, Ink);
            bool armed = false; System.Windows.Threading.DispatcherTimer tm = null;
            var b = Btn(t, () =>
            {
                if (!armed)
                {
                    armed = true; t.Text = confirm; t.Foreground = new SolidColorBrush(Color.FromRgb(255, 107, 107));
                    tm = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                    tm.Tick += (s, e) => { tm.Stop(); armed = false; t.Text = label; t.Foreground = Ink; }; tm.Start();
                    return;
                }
                tm?.Stop(); armed = false; act();
            }, null, 0, 9, new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)));
            b.Padding = new Thickness(11, 5, 11, 5); b.BorderBrush = CardLine; b.BorderThickness = new Thickness(1); b.Margin = new Thickness(0, 0, 6, 6);
            return b;
        }
        async Task RefreshControl()
        {
            var st = await Radios.States();
            void Paint(Border tile, TextBlock state, string k)
            {
                bool has = st.TryGetValue(k, out var on);
                state.Text = !has ? "нет" : on ? "включён" : "выключен";
                tile.Background = has && on ? new SolidColorBrush(Color.FromArgb(200, Accent.R, Accent.G, Accent.B)) : CardBg;
            }
            Paint(wifiTile, wifiState, "wifi"); Paint(btTile, btState, "bt");
            PaintToggle(caffTile, caffState, caffeineOn, caffeineOn ? "вкл" : "выкл");
            if (themeState != null) themeState.Text = SysControl.IsWindowsLight() ? "светлая" : "тёмная";
            if (brightSlider != null && !brightSlider.Dragging) { int cb = Brightness.Get(Hwnd()); if (cb >= 0) { brightSlider.Value = cb / 100.0; if (brightPct != null) brightPct.Text = cb + "%"; } }
            devicesPanel.Children.Clear();
            var list = AudioDevices.List();
            if (list.Count == 0) devicesPanel.Children.Add(Hint("Не удалось получить список устройств."));
            var wrap = new WrapPanel();
            foreach (var d in list)
            {
                var dev = d;
                var b = TextBtn((d.Default ? "✓ " : "") + d.Name, async () => { if (AudioDevices.SetDefault(dev.Id)) Toast("Звук: " + dev.Name); else Toast("Не получилось переключить"); await RefreshControl(); }, d.Default);
                b.Margin = new Thickness(0, 0, 6, 6); wrap.Children.Add(b);
            }
            devicesPanel.Children.Add(wrap);
            RenderSleep();
            if (opened && tab == "control") Resize(true);
        }
        async Task ToggleRadio(string k)
        {
            var st = await Radios.States();
            if (!st.TryGetValue(k, out var on)) { Toast(k == "wifi" ? "Wi-Fi не найден" : "Bluetooth не найден"); return; }
            if (!await Radios.Set(k, !on)) Toast("Windows не разрешила переключить. Открой настройки Windows → Конфиденциальность → Радио.");
            await Task.Delay(400); await RefreshControl();
        }
        async Task TakeScreenshot()
        {
            pinned = false; UpdatePin(); Close(true);
            var vis = Visibility; Visibility = Visibility.Hidden; lyrWin?.Hide();
            await Task.Delay(350);
            ignoreClip = true;
            var f = Screenshot.Take();
            Visibility = vis; lyrWin?.Show();
            if (f == null) { ignoreClip = false; Toast("Не получилось сделать скриншот"); return; }
            shelf.Add(f); Store.Save("shelf.json", shelf); RenderShelf();
            ShowBanner("", "Скриншот сохранён", "Он на полке и в буфере обмена", null, Color.FromRgb(52, 199, 89), 2.6);
        }
        System.Windows.Threading.DispatcherTimer recTimer;
        void ToggleRecording()
        {
            if (!VoiceRecorder.Recording)
            {
                var err = VoiceRecorder.Start();
                if (err != null) { Toast("Микрофон недоступен: " + err); return; }
                recTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                recTimer.Tick -= RecTick; recTimer.Tick += RecTick; recTimer.Start();
                pinned = true; UpdatePin(); RecTick(null, null);
            }
            else
            {
                recTimer?.Stop();
                var err = VoiceRecorder.Stop(out var file);
                recText.Text = "Голосовая заметка"; pinned = false; UpdatePin();
                if (err != null || file == null) { Toast("Не получилось сохранить: " + err); return; }
                shelf.Add(file); Store.Save("shelf.json", shelf); RenderShelf();
                Toast("Заметка сохранена и лежит на полке");
            }
        }
        void RecTick(object s, EventArgs e) { var t = DateTime.Now - VoiceRecorder.Started; recText.Text = $"⏹ Стоп · {(int)t.TotalMinutes}:{t.Seconds:00}"; }
        void RenderSleep()
        {
            if (sleepText == null) return;
            if (sleepAt == null) { sleepText.Text = "Музыка остановится сама через выбранное время."; return; }
            var left = sleepAt.Value - DateTime.Now;
            sleepText.Text = $"🌙 Музыка остановится в {sleepAt:HH:mm} (через {Math.Max(0, (int)Math.Ceiling(left.TotalMinutes))} мин)";
        }
        void SleepTick()
        {
            if (sleepAt == null) return;
            if (DateTime.Now >= sleepAt)
            {
                sleepAt = null;
                if (media.State.Playing) media.Command("play");
                ShowBanner("", "Таймер сна", "Музыка остановлена. Спокойной ночи!", null, Color.FromRgb(94, 92, 230), 4);
            }
            if (opened && tab == "control") RenderSleep();
        }

        // ================= day: weather for 7 days, rates, counters, schedule =================
        StackPanel wx7, ratesBox, countersList, schedList; TextBlock rainText; DateTime rainWarned = DateTime.MinValue;
        List<ScheduleItem> schedule; List<CounterItem> counters; readonly HashSet<string> fired = new();
        TextBox schTime, schText, cntName, cntDate; CheckBox schDaily;
        FrameworkElement BuildDay()
        {
            var p = new StackPanel();
            p.Children.Add(Section("Погода сейчас"));
            wxNow = new StackPanel(); p.Children.Add(wxNow);
            p.Children.Add(Section("Погода на 7 дней"));
            wx7 = new StackPanel(); p.Children.Add(wx7);
            rainText = T("", 12, FontWeights.SemiBold); rainText.Margin = new Thickness(0, 4, 0, 0); rainText.TextWrapping = TextWrapping.Wrap; p.Children.Add(rainText);

            p.Children.Add(Section("Курсы"));
            ratesBox = new StackPanel(); p.Children.Add(ratesBox);

            p.Children.Add(Section("Расписание на сегодня"));
            schedList = new StackPanel(); p.Children.Add(schedList);
            var add = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            schTime = MakeBox(64); schTime.Text = DateTime.Now.AddHours(1).ToString("HH:00"); add.Children.Add(schTime);
            schText = MakeBox(190, ph: "Что за дело"); schText.Margin = new Thickness(6, 0, 6, 0); add.Children.Add(schText);
            schDaily = new CheckBox { Content = T("каждый день", 11, null, Dim), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }; add.Children.Add(schDaily);
            add.Children.Add(TextBtn("Добавить", AddSchedule, true));
            p.Children.Add(add);
            p.Children.Add(Hint("Слева время (например 18:30), справа дело. Остров напомнит за 10 минут и в само время."));

            p.Children.Add(Section("Счётчик дней"));
            countersList = new StackPanel(); p.Children.Add(countersList);
            var add2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            cntName = MakeBox(170, ph: "Например, день рождения"); add2.Children.Add(cntName);
            cntDate = MakeBox(100); cntDate.Margin = new Thickness(6, 0, 6, 0); cntDate.Text = "31.12"; add2.Children.Add(cntDate);
            add2.Children.Add(TextBtn("Добавить", AddCounter, true));
            p.Children.Add(add2);
            p.Children.Add(Hint("Название (например «день рождения») и дата: 15.03 — каждый год, 01.06.2027 — один раз."));
            return new ScrollViewer { Content = p, MaxHeight = PageMaxH, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }
        async Task LoadDayWeather()
        {
            var url = string.Format(CultureInfo.InvariantCulture, "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max&hourly=precipitation_probability&timezone=auto&forecast_days=7", S.Lat, S.Lon);
            using var d = await Net.GetJson(url);
            wx7.Children.Clear();
            try
            {
                var dl = d.RootElement.GetProperty("daily");
                var grid = new UniformGrid { Columns = 7 };
                var times = dl.GetProperty("time").EnumerateArray().Select(x => DateTime.Parse(x.GetString(), CultureInfo.InvariantCulture)).ToList();
                for (int i = 0; i < times.Count && i < 7; i++)
                {
                    var (ic, _) = Wmo(dl.GetProperty("weather_code")[i].GetInt32(), true);
                    var sp = new StackPanel();
                    void Add(string s, double size, Brush b = null, FontWeight? w = null) { var t = T(s, size, w, b); t.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(t); }
                    Add(i == 0 ? "Сег." : times[i].ToString("ddd", Ru), 11, Dim);
                    var icon = T(ic, 20); icon.FontFamily = new FontFamily("Segoe UI Symbol"); icon.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(icon);
                    Add(Math.Round(dl.GetProperty("temperature_2m_max")[i].GetDouble()) + "°", 13, null, FontWeights.SemiBold);
                    Add(Math.Round(dl.GetProperty("temperature_2m_min")[i].GetDouble()) + "°", 11, Dim);
                    var pr = dl.GetProperty("precipitation_probability_max")[i];
                    if (pr.ValueKind == JsonValueKind.Number && pr.GetInt32() >= 40) Add("☂ " + pr.GetInt32() + "%", 10, new SolidColorBrush(Color.FromRgb(125, 190, 255)));
                    grid.Children.Add(sp);
                }
                wx7.Children.Add(Card(grid));
                var hr = d.RootElement.GetProperty("hourly");
                var ht = hr.GetProperty("time").EnumerateArray().Select(x => DateTime.Parse(x.GetString(), CultureInfo.InvariantCulture)).ToList();
                var hp = hr.GetProperty("precipitation_probability");
                int start = ht.FindIndex(t => t > DateTime.Now.AddHours(-1)); int max = 0;
                for (int i = Math.Max(0, start); i < ht.Count && i < start + 3; i++) if (hp[i].ValueKind == JsonValueKind.Number) max = Math.Max(max, hp[i].GetInt32());
                rainText.Text = max >= 60 ? $"☔ Скоро дождь: вероятность {max}% в ближайшие 3 часа" : max >= 30 ? $"Возможен дождь: {max}% в ближайшие 3 часа" : "Ближайшие 3 часа без дождя";
                if (max >= 60 && (DateTime.Now - rainWarned).TotalHours > 3) { rainWarned = DateTime.Now; ShowBanner("", "Скоро дождь", $"Вероятность {max}% в ближайшие 3 часа", null, Color.FromRgb(90, 160, 255), 5); }
            }
            catch { wx7.Children.Add(Hint("Нет связи с сервером погоды.")); }
            if (opened && tab == "day") Resize(true);
        }
        async Task LoadRates()
        {
            ratesBox.Children.Clear();
            var row = new WrapPanel();
            void Chip(string a, string b) { var sp = new StackPanel { Margin = new Thickness(0, 0, 16, 4) }; sp.Children.Add(T(a, 11, FontWeights.SemiBold, Dim)); sp.Children.Add(T(b, 14, FontWeights.SemiBold)); row.Children.Add(sp); }
            using (var d = await Net.GetJson("https://open.er-api.com/v6/latest/USD"))
            {
                try
                {
                    var r = d.RootElement.GetProperty("rates"); double rub = r.GetProperty("RUB").GetDouble();
                    Chip("Доллар", rub.ToString("0.00", Ru) + " ₽");
                    Chip("Евро", (rub / r.GetProperty("EUR").GetDouble()).ToString("0.00", Ru) + " ₽");
                    Chip("Юань", (rub / r.GetProperty("CNY").GetDouble()).ToString("0.00", Ru) + " ₽");
                }
                catch { }
            }
            using (var d = await Net.GetJson("https://api.coingecko.com/api/v3/simple/price?ids=bitcoin,ethereum,the-open-network&vs_currencies=usd"))
            {
                try
                {
                    var r = d.RootElement;
                    Chip("Bitcoin", "$" + r.GetProperty("bitcoin").GetProperty("usd").GetDouble().ToString("N0", Ru));
                    Chip("Ethereum", "$" + r.GetProperty("ethereum").GetProperty("usd").GetDouble().ToString("N0", Ru));
                    Chip("TON", "$" + r.GetProperty("the-open-network").GetProperty("usd").GetDouble().ToString("0.00", Ru));
                }
                catch { }
            }
            ratesBox.Children.Add(row.Children.Count > 0 ? Card(row) : Hint("Нет связи с сервером курсов."));
        }
        void AddSchedule()
        {
            if (!TimeSpan.TryParse(schTime.Text.Trim().Replace('.', ':'), CultureInfo.InvariantCulture, out var ts) || ts.TotalHours >= 24) { Toast("Напиши время, например 18:30"); return; }
            if (schText.Text.Trim().Length == 0) { Toast("Напиши, что за дело"); return; }
            schedule.Add(new ScheduleItem { Time = ts.ToString(@"hh\:mm"), Text = schText.Text.Trim(), Daily = schDaily.IsChecked == true, Date = DateTime.Today.ToString("yyyy-MM-dd") });
            Store.Save("schedule.json", schedule); schText.Text = ""; Keyboard.ClearFocus(); editing = false; RenderSchedule(); Toast("Дело добавлено");
        }
        IEnumerable<ScheduleItem> TodayItems() => schedule.Where(s => s.Daily || s.Date == DateTime.Today.ToString("yyyy-MM-dd")).OrderBy(s => s.Time);
        void RenderSchedule()
        {
            schedList.Children.Clear();
            schedule.RemoveAll(s => !s.Daily && string.Compare(s.Date, DateTime.Today.ToString("yyyy-MM-dd"), StringComparison.Ordinal) < 0);
            var items = TodayItems().ToList();
            if (items.Count == 0) schedList.Children.Add(Hint("На сегодня дел нет."));
            foreach (var s in items)
            {
                var it = s; bool past = string.Compare(s.Time, DateTime.Now.ToString("HH:mm"), StringComparison.Ordinal) < 0;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4), Opacity = past ? .5 : 1 };
                var x = Btn(Glyph(G_Close2, 10), () => { schedule.Remove(it); Store.Save("schedule.json", schedule); RenderSchedule(); }, "Удалить", 5, 8);
                DockPanel.SetDock(x, Dock.Right); row.Children.Add(x);
                var tm = T(s.Time, 13, FontWeights.Bold); tm.Width = 50; DockPanel.SetDock(tm, Dock.Left); row.Children.Add(tm);
                row.Children.Add(T(s.Text + (s.Daily ? "  ·  каждый день" : ""), 13));
                schedList.Children.Add(row);
            }
            if (opened && tab == "day") Resize(true);
        }
        void ScheduleTick()
        {
            var now = DateTime.Now; var day = now.ToString("yyyy-MM-dd");
            foreach (var s in TodayItems())
            {
                if (!TimeSpan.TryParse(s.Time, CultureInfo.InvariantCulture, out var ts)) continue;
                var at = DateTime.Today + ts;
                string k1 = day + "|pre|" + s.Time + s.Text, k2 = day + "|now|" + s.Time + s.Text;
                if (now >= at.AddMinutes(-10) && now < at.AddMinutes(-9) && fired.Add(k1))
                    ShowBanner("", "Через 10 минут: " + s.Text, "В " + s.Time, null, Color.FromRgb(255, 170, 60), 6);
                if (now >= at && now < at.AddMinutes(1) && fired.Add(k2))
                {
                    ShowBanner("", "Сейчас: " + s.Text, "По расписанию на " + s.Time, null, Color.FromRgb(255, 120, 60), 10);
                    System.Media.SystemSounds.Exclamation.Play();
                    try { tray?.ShowBalloonTip(6000, "Остров Небула", s.Text, System.Windows.Forms.ToolTipIcon.Info); } catch { }
                }
            }
        }
        void AddCounter()
        {
            var name = cntName.Text.Trim(); var ds = cntDate.Text.Trim();
            if (name.Length == 0) { Toast("Напиши название"); return; }
            bool yearly = ds.Count(c => c == '.') == 1;
            if (!DateTime.TryParseExact(yearly ? ds + "." + DateTime.Today.Year : ds, new[] { "d.M.yyyy", "dd.MM.yyyy" }, Ru, DateTimeStyles.None, out var dt)) { Toast("Дата в виде 15.03 или 01.06.2027"); return; }
            counters.Add(new CounterItem { Name = name, Date = dt, Yearly = yearly });
            Store.Save("counters.json", counters); cntName.Text = ""; Keyboard.ClearFocus(); editing = false; RenderCounters();
        }
        void RenderCounters()
        {
            countersList.Children.Clear();
            if (counters.Count == 0) countersList.Children.Add(Hint("Пока нет счётчиков."));
            foreach (var c in counters.ToList())
            {
                var next = c.Date.Date;
                if (c.Yearly) { next = new DateTime(DateTime.Today.Year, c.Date.Month, Math.Min(c.Date.Day, DateTime.DaysInMonth(DateTime.Today.Year, c.Date.Month))); if (next < DateTime.Today) next = next.AddYears(1); }
                int days = (next - DateTime.Today).Days;
                string Days(int n) { int a = Math.Abs(n) % 100, b = a % 10; return n + (a > 10 && a < 20 ? " дней" : b == 1 ? " день" : b >= 2 && b <= 4 ? " дня" : " дней"); }
                var text = days == 0 ? $"{c.Name} — сегодня! 🎉" : days > 0 ? $"До «{c.Name}» — {Days(days)}" : $"«{c.Name}» был {Days(-days)} назад";
                var it = c;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var x = Btn(Glyph(G_Close2, 10), () => { counters.Remove(it); Store.Save("counters.json", counters); RenderCounters(); }, "Удалить", 5, 8);
                DockPanel.SetDock(x, Dock.Right); row.Children.Add(x);
                var dd = T(next.ToString("d MMM", Ru), 11, null, Dim); dd.Margin = new Thickness(8, 0, 4, 0); dd.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(dd, Dock.Right); row.Children.Add(dd);
                row.Children.Add(T(text, 13, FontWeights.SemiBold));
                countersList.Children.Add(row);
            }
            if (opened && tab == "day") Resize(true);
        }

        // ================= karaoke =================
        KaraokeWindow karaoke;
        void OpenKaraoke()
        {
            if (karaoke == null)
            {
                karaoke = new KaraokeWindow();
                karaoke.Closed += (s, e) => karaoke = null;
                karaoke.Show();
            }
            else karaoke.Activate();
            PushKaraoke();
            if (!pinned) Close(true);
        }
        void PushKaraoke()
        {
            if (karaoke == null) return;
            var st = media.State;
            karaoke.SetTrack(st.Has ? st.Title : "", st.Has ? st.Artist : "", lyLines, lyPlain.Count > 0);
            karaoke.SetTint(st.Has && st.Tint.HasValue ? st.Tint.Value : Color.FromRgb(42, 42, 50));
        }
        void KaraokeTick() { if (karaoke != null && media.State.Has) karaoke.Tick(media.State.Now + lyOff + .15); }

        // ================= more settings =================
        void BuildMoreSettings(StackPanel p)
        {
            CheckBox Check(bool val, Action<bool> set) { var c = new CheckBox { IsChecked = val, VerticalAlignment = VerticalAlignment.Center }; c.Click += (s, e) => { set(c.IsChecked == true); S.Save(); }; return c; }
            FrameworkElement Line(string label, UIElement ctrl)
            {
                var d = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
                DockPanel.SetDock(ctrl, Dock.Right); d.Children.Add(ctrl);
                var l = T(label, 13, FontWeights.SemiBold); l.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(l); return d;
            }
            p.Children.Add(Line("Анимации появления", Check(S.Animations, v => S.Animations = v)));
            p.Children.Add(Line("Светящаяся рамка под музыку", Check(S.Glow, v => S.Glow = v)));
            p.Children.Add(Line("В играх показывать CPU, RAM и GPU", Check(S.GameStats, v => S.GameStats = v)));
            p.Children.Add(Section("Цвета вкладок"));
            foreach (var (id, glyph, label) in AllTabDefs)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var sw = new StackPanel { Orientation = Orientation.Horizontal };
                var tabId = id;
                string cur = S.TabColors != null && S.TabColors.TryGetValue(id, out var cc) ? cc : null;
                var none = Btn(T("✕", 10, FontWeights.Bold, Dim), () => { S.TabColors.Remove(tabId); S.Save(); RebuildSettings(); ApplyTabColors(); }, "Без цвета", 0, 9);
                none.Width = 18; none.Height = 18; none.Margin = new Thickness(0, 0, 5, 0); sw.Children.Add(none);
                foreach (var h in Palette)
                {
                    var hex = h;
                    var dot = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(Hex(h)), Margin = new Thickness(0, 0, 5, 0), Cursor = Cursors.Hand,
                        BorderBrush = Brushes.White, BorderThickness = new Thickness(cur == h ? 2 : 0) };
                    dot.MouseLeftButtonUp += (s, e) => { S.TabColors[tabId] = hex; S.Save(); RebuildSettings(); ApplyTabColors(); };
                    sw.Children.Add(dot);
                }
                DockPanel.SetDock(sw, Dock.Right); row.Children.Add(sw);
                var lab = new StackPanel { Orientation = Orientation.Horizontal };
                lab.Children.Add(Glyph(glyph, 12)); var lt = T(label, 12); lt.Margin = new Thickness(8, 0, 0, 0); lab.Children.Add(lt);
                row.Children.Add(lab);
                p.Children.Add(row);
            }
        }

        // ================= start =================
        void StartMoreServices()
        {
            history = Store.Load("history.json", new List<PlayRecord>());
            schedule = Store.Load("schedule.json", new List<ScheduleItem>());
            counters = Store.Load("counters.json", new List<CounterItem>());
            S.TabColors ??= new Dictionary<string, string>();
            RenderSchedule(); RenderCounters(); RenderHistory(); ApplyTabColors();
            _ = LoadDayWeather(); _ = LoadRates(); _ = RefreshControl();
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
            t.Tick += async (s, e) => { await LoadDayWeather(); await LoadRates(); RenderCounters(); };
            t.Start();
        }
    }
}
