using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NebulaIsland
{
    public partial class IslandWindow
    {
        public const string AppVersion = "1.12.0";
        static readonly string[] DefaultBar = { "music", "lyrics", "widgets", "day", "control" };
        double CurOpenW => S.Compact ? 420 : Math.Clamp(S.OpenWidth, 440, 720);

        // ================= tab bar: chosen tabs + «Ещё» + settings =================
        DockPanel tabRow;
        List<string> BarTabs()
        {
            var bar = (S.TabBar ?? new List<string>()).Where(t => AllTabs.Contains(t) && t != "settings" && t != "more").Distinct().ToList();
            if (bar.Count == 0) bar = DefaultBar.ToList();
            return bar;
        }
        bool InBar(string id) => id == "settings" || id == "more" || BarTabs().Contains(id);
        (string id, string glyph, string label) Def(string id) =>
            id == "more" ? ("more", "", "Ещё") : AllTabDefs.FirstOrDefault(d => d.id == id);

        FrameworkElement BuildTabBar()
        {
            tabRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10), LastChildFill = false };
            RenderTabBar();
            return tabRow;
        }
        void RenderTabBar()
        {
            tabRow.Children.Clear(); tabBtns.Clear();
            var ids = BarTabs(); ids.Add("more"); ids.Add("settings");
            foreach (var id in ids)
            {
                var (_, g, label) = Def(id);
                var lab = T(label, 12, FontWeights.SemiBold); lab.Margin = new Thickness(6, 0, 0, 0); lab.VerticalAlignment = VerticalAlignment.Center;
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(Glyph(g, 13)); sp.Children.Add(lab);
                var tid = id;
                var b = Btn(sp, () => SetTab(tid), label, 0, 8);
                b.Padding = new Thickness(8, 5, 8, 5); b.Margin = new Thickness(0, 0, 2, 0);
                DockPanel.SetDock(b, Dock.Left);
                tabRow.Children.Add(b);
                tabBtns[id] = (b, lab);
            }
            pinGlyph = Glyph(pinned ? "" : "", 13);
            var pin = Btn(pinGlyph, () => { pinned = !pinned; UpdatePin(); }, "Не прятать остров", 6, 8);
            DockPanel.SetDock(pin, Dock.Right);
            tabRow.Children.Add(pin);
            UpdatePin();
            if (tab != null && pages.ContainsKey(tab)) SetTab(tab);
        }

        // ================= smooth page change =================
        void AnimatePage(FrameworkElement page)
        {
            if (!S.Animations || page == null) return;
            var tt = new TranslateTransform(0, 10); page.RenderTransform = tt;
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(230)));
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        // ================= «Ещё»: other tabs + search =================
        TextBox searchBox; StackPanel searchResults; WrapPanel moreTiles;
        FrameworkElement BuildMore()
        {
            var p = new StackPanel();
            searchBox = MakeBox(ph: "🔍  Поиск по острову…"); searchBox.ToolTip = "Поиск по заметкам, песням, ярлыкам, делам и буферу";
            searchBox.TextChanged += (s, e) => RenderSearch();
            var hintRow = new Grid();
            hintRow.Children.Add(searchBox);
            p.Children.Add(hintRow);
            searchResults = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            p.Children.Add(new ScrollViewer { Content = searchResults, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            moreTiles = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            p.Children.Add(moreTiles);
            RenderMoreTiles();
            return p;
        }
        void RenderMoreTiles()
        {
            if (moreTiles == null) return;
            moreTiles.Children.Clear();
            foreach (var (id, g, label) in AllTabDefs.Where(d => !InBar(d.id)))
            {
                var ic = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)), Child = Glyph(g, 17), HorizontalAlignment = HorizontalAlignment.Center };
                var c = TabColorFor(id); if (c.HasValue) ic.Background = new SolidColorBrush(Color.FromArgb(200, c.Value.R, c.Value.G, c.Value.B));
                var tile = Tile(ic, label); var tid = id;
                tile.MouseLeftButtonUp += (s, e) => SetTab(tid);
                moreTiles.Children.Add(tile);
            }
        }
        void RenderSearch()
        {
            searchResults.Children.Clear();
            var q = searchBox.Text.Trim();
            moreTiles.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (q.Length < 2) { if (opened) Resize(true); return; }
            bool Has(string s) => s != null && s.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;
            var found = new List<(string kind, string text, Action go)>();
            foreach (var sc in shortcuts.Where(x => Has(x.Name) || Has(x.Target))) { var it = sc; found.Add(("Ярлык", sc.Name, () => Launch(it.Target))); }
            foreach (var l in NotesPlain().Split('\n').Where(Has).Take(5)) found.Add(("Заметка", l.Trim(), () => SetTab("notes")));
            foreach (var s in schedule.Where(x => Has(x.Text))) found.Add(("Дело", s.Time + "  " + s.Text, () => SetTab("day")));
            foreach (var c in counters.Where(x => Has(x.Name))) found.Add(("Счётчик", c.Name, () => SetTab("day")));
            foreach (var l in likes.Where(x => Has(x.Title) || Has(x.Artist))) { var it = l; found.Add(("♡ Песня", l.Title + " · " + l.Artist, () => Launch("https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(it.Title + " " + it.Artist)))); }
            foreach (var g in history.Where(x => Has(x.Title) || Has(x.Artist)).GroupBy(x => x.Title + x.Artist).Take(8)) { var it = g.First(); found.Add(("История", it.Title + " · " + it.Artist, () => Launch("https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(it.Title + " " + it.Artist)))); }
            foreach (var f in shelf.Where(x => Has(Path.GetFileName(x)))) { var it = f; found.Add(("Полка", Path.GetFileName(f), () => Launch(it))); }
            foreach (var c in clips.Where(Has).Take(6)) { var it = c; found.Add(("Буфер", c.Replace("\r", "").Replace("\n", " ").Trim(), async () => await PasteText(it))); }
            if (found.Count == 0) searchResults.Children.Add(Hint("Ничего не нашлось."));
            foreach (var (kind, text, go) in found.Take(30))
            {
                var row = new DockPanel();
                var k = T(kind, 11, FontWeights.SemiBold, Dim); k.Width = 74; DockPanel.SetDock(k, Dock.Left); row.Children.Add(k);
                row.Children.Add(T(text.Length > 90 ? text[..90] + "…" : text, 13));
                var b = Btn(row, go, null, 6, 8); b.Margin = new Thickness(0, 0, 0, 2);
                searchResults.Children.Add(b);
            }
            if (opened) Resize(true);
        }

        // ================= gestures on the island =================
        DispatcherTimer hoverTimer; bool wheelUsed;
        void HoverEnter()
        {
            closeTimer.Stop(); peekTimer.Stop();
            if (opened) return;
            hoverTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
            hoverTimer.Tick -= HoverTick; hoverTimer.Tick += HoverTick;
            wheelUsed = false; hoverTimer.Stop(); hoverTimer.Start();
        }
        void HoverTick(object s, EventArgs e) { hoverTimer.Stop(); if (isl.IsMouseOver && !wheelUsed && !(bannerOn && bannerAction != null) && !(S.Detached && Mouse.LeftButton == MouseButtonState.Pressed)) Open(); }
        void SetupGestures()
        {
            isl.MouseLeave += (s, e) => { hoverTimer?.Stop(); wheelUsed = false; };
            isl.PreviewMouseWheel += (s, e) =>
            {
                if (opened) return;
                wheelUsed = true; hoverTimer?.Stop(); e.Handled = true;
                var v = sound.Volume; if (v < 0) return;
                sound.Volume = (float)Math.Clamp(v + (e.Delta > 0 ? .02 : -.02), 0, 1);
                volTouched = DateTime.MinValue; lastVol = -3;   // force the volume banner
                SyncVolume(); var nv = sound.Volume;
                ShowBanner(G_Vol, "Громкость", null, nv, Color.FromRgb(124, 108, 255), 1.4, Math.Round(nv * 100) + "%");
            };
            isl.MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle && media.State.Has) { media.Command("play"); RenderPlay(); Toast(media.State.Playing ? "Играет" : "Пауза"); e.Handled = true; } };
            isl.MouseRightButtonUp += (s, e) => { e.Handled = true; ShowIslandMenu(); };
        }
        void ShowIslandMenu()
        {
            var m = new ContextMenu();
            MenuItem It(string h, Action a, bool enabled = true) { var i = new MenuItem { Header = h, IsEnabled = enabled }; i.Click += (s, e) => a(); m.Items.Add(i); return i; }
            bool mus = media.State.Has;
            It(opened ? "Спрятать остров" : "Открыть остров", () => { if (opened) { pinned = false; UpdatePin(); Close(true); } else { pinned = true; UpdatePin(); Open(); } });
            m.Items.Add(new Separator());
            It(mus && media.State.Playing ? "Пауза" : "Играть", () => media.Command("play"), mus);
            It("Следующая песня", () => media.Command("next"), mus);
            It("Предыдущая песня", () => media.Command("prev"), mus);
            It("Текст песни в окне", OpenLyricsWindow, mus);
            It("Караоке", OpenKaraoke, mus);
            m.Items.Add(new Separator());
            It("Скриншот", async () => await TakeScreenshot());
            It(S.Detached ? "Вернуть остров наверх" : "Открепить и перетащить", ToggleDetach);
            var c = It("Компактный режим", () => { S.Compact = !S.Compact; S.Save(); ApplyCompact(); }); c.IsCheckable = true; c.IsChecked = S.Compact;
            It("Настройки", () => { if (S.Compact) { S.Compact = false; S.Save(); ApplyCompact(); } pinned = true; UpdatePin(); Open(); SetTab("settings"); });
            It("Закрыть остров", Quit);
            m.PlacementTarget = isl; m.IsOpen = true;
        }

        // ================= compact mode =================
        void ApplyCompact()
        {
            fullPanel.Width = CurOpenW - 32;
            tabRow.Visibility = S.Compact ? Visibility.Collapsed : Visibility.Visible;
            if (volSlider?.Parent is FrameworkElement vr) vr.Visibility = S.Compact ? Visibility.Collapsed : Visibility.Visible;
            if (S.Compact) SetTab("music");
            if (opened) Resize(true);
        }

        // ================= typing anywhere opens search =================
        void SetupTypeToSearch()
        {
            PreviewTextInput += (s, e) =>
            {
                if (!opened || S.Compact || Keyboard.FocusedElement is TextBox || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
                SetTab("more"); searchBox.Focus(); searchBox.Text += e.Text; searchBox.CaretIndex = searchBox.Text.Length; e.Handled = true;
            };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && opened && !S.Compact) { SetTab("more"); searchBox.Focus(); e.Handled = true; } };
        }

        // ================= self-check and report =================
        bool clipListenerOk; bool brightnessOk;
        async Task<List<(string name, bool ok, string note)>> RunChecks()
        {
            var r = new List<(string, bool, string)>();
            void Add(string n, bool ok, string note = "") => r.Add((n, ok, note));
            Add("Музыка из Windows", media.Ready, media.Ready ? (media.State.Has ? "сейчас: " + media.State.Title : "ничего не играет") : "Windows не отдаёт данные о музыке");
            Add("Громкость", sound.Available, sound.Available ? Math.Round(sound.Volume * 100) + "%" : "звуковое устройство не найдено");
            var devs = AudioDevices.List(); Add("Колонки и наушники", devs.Count > 0, devs.Count + " шт.");
            var radios = await Radios.States();
            Add("Wi-Fi", radios.ContainsKey("wifi"), radios.TryGetValue("wifi", out var w) ? (w ? "включён" : "выключен") : "не найден или нет доступа");
            Add("Bluetooth", radios.ContainsKey("bt"), radios.TryGetValue("bt", out var b) ? (b ? "включён" : "выключен") : "не найден или нет доступа");
            Add("Горячая клавиша", hotkeyText != "не назначена", hotkeyText);
            Add("История буфера", clipListenerOk, clipListenerOk ? "" : "Windows не разрешила следить за буфером");
            Add("Автозапуск", true, Autostart.Get() ? "включён" : "выключен");
            Add("Батарея", true, sys.Battery >= 0 ? sys.Battery + "%" : "нет (компьютер без батареи)");
            Add("Яркость", brightnessOk, brightnessOk ? "" : "только на встроенном экране ноутбука");
            var gpu = Gpu.Read(); Add("Видеокарта NVIDIA", gpu.HasValue, gpu.HasValue ? $"{gpu.Value.load}% {gpu.Value.temp}°C" : "нет или не NVIDIA");
            Add("Микрофон", MicOk(), "");
            async Task Net(string n, string url) { using var d = await NebulaIsland.Net.GetJson(url); Add(n, d != null, d != null ? "" : "нет связи"); }
            await Net("Интернет: погода", string.Format(System.Globalization.CultureInfo.InvariantCulture, "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&current=temperature_2m", S.Lat, S.Lon));
            await Net("Интернет: тексты песен", "https://lrclib.net/api/search?q=hello");
            await Net("Интернет: курсы", "https://open.er-api.com/v6/latest/USD");
            await Net("Интернет: перевод", "https://translate.googleapis.com/translate_a/single?client=gtx&sl=en&tl=ru&dt=t&q=hello");
            return r;
        }
        static bool MicOk()
        {
            try { var e = VoiceRecorder.Start(); if (e != null) return false; VoiceRecorder.Stop(out var f); if (f != null) File.Delete(f); return true; } catch { return false; }
        }
        async Task SaveReport(List<(string name, bool ok, string note)> checks)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("ОТЧЁТ «ОСТРОВ НЕБУЛА» " + AppVersion + "  ·  " + DateTime.Now.ToString("dd.MM.yyyy HH:mm"));
                sb.AppendLine("Windows: " + RuntimeInformation.OSDescription + "  ·  .NET " + Environment.Version);
                sb.AppendLine($"Экран: {SystemParameters.PrimaryScreenWidth}x{SystemParameters.PrimaryScreenHeight} (в точках WPF), масштаб острова {S.Scale}%");
                sb.AppendLine();
                sb.AppendLine("ПРОВЕРКА:");
                foreach (var c in checks ?? await RunChecks()) sb.AppendLine((c.ok ? "  [OK]  " : "  [!!]  ") + c.name + (string.IsNullOrEmpty(c.note) ? "" : " — " + c.note));
                sb.AppendLine();
                var s2 = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(S)); s2.Lat = Math.Round(s2.Lat); s2.Lon = Math.Round(s2.Lon);
                sb.AppendLine("НАСТРОЙКИ:"); sb.AppendLine(JsonSerializer.Serialize(s2));
                sb.AppendLine();
                sb.AppendLine("ПОСЛЕДНИЕ ЗАПИСИ ЖУРНАЛА:");
                if (File.Exists(Log.FilePath)) foreach (var l in File.ReadAllLines(Log.FilePath).TakeLast(150)) sb.AppendLine(l);
                var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "Отчёт Остров Небула.txt");
                File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
                Process.Start("explorer.exe", "/select,\"" + file + "\"");
                Toast("Отчёт сохранён на рабочий стол");
            }
            catch (Exception e) { Toast("Не получилось сохранить отчёт: " + e.Message); }
        }

        // ================= updates from GitHub Releases =================
        static bool Newer(string a, string b)
        {
            Version P(string s) { s = (s ?? "").TrimStart('v', 'V'); return Version.TryParse(s, out var v) ? v : new Version(0, 0); }
            return P(a) > P(b);
        }
        async Task<string> CheckUpdate(bool install)
        {
            var repo = (S.UpdateRepo ?? "").Trim().Trim('/');
            if (repo.StartsWith("https://github.com/")) repo = repo["https://github.com/".Length..];
            if (!repo.Contains('/')) return "Обновления не настроены: нужен адрес GitHub вида «имя/репозиторий».";
            using var d = await Net.GetJson($"https://api.github.com/repos/{repo}/releases/latest");
            if (d == null) return "Не удалось связаться с GitHub.";
            var tag = d.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            S.LastUpdateCheck = DateTime.Now; S.Save();
            if (!Newer(tag, AppVersion)) return "У тебя последняя версия (" + AppVersion + ").";
            string url = null;
            foreach (var a in d.RootElement.GetProperty("assets").EnumerateArray())
            {
                var n = a.GetProperty("name").GetString() ?? "";
                if (n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { url = a.GetProperty("browser_download_url").GetString(); break; }
            }
            if (url == null) return $"Есть версия {tag}, но в ней нет файла программы.";
            if (!install) return $"Есть новая версия {tag}. Нажми «Обновить».";
            try
            {
                var exe = Environment.ProcessPath; var dir = Path.GetDirectoryName(exe);
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(5) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("NebulaIsland/" + AppVersion);
                var bytes = await http.GetByteArrayAsync(url);
                var fresh = Path.Combine(dir, "NebulaIsland.new.exe");
                if (url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    using var zip = new ZipArchive(new MemoryStream(bytes));
                    var e = zip.Entries.FirstOrDefault(x => x.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
                    if (e == null) return "В архиве обновления нет программы.";
                    e.ExtractToFile(fresh, true);
                }
                else File.WriteAllBytes(fresh, bytes);
                var old = Path.Combine(dir, "NebulaIsland.old.exe");
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                File.Move(fresh, exe);
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
                Quit();
                return "Обновляю…";
            }
            catch (Exception e) { Log.Write("update " + e); return "Не получилось обновить: " + e.Message; }
        }
        static void CleanupOldVersion()
        {
            try { var old = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath), "NebulaIsland.old.exe"); if (File.Exists(old)) File.Delete(old); } catch { }
        }

        // ================= start =================
        void StartImprove()
        {
            CleanupOldVersion();
            S.TabBar ??= DefaultBar.ToList();
            SetupGestures(); SetupTypeToSearch();
            ApplyCompact();
            Start7();
            StartClaudeUsage();
            StartPhoneServer(); RenderPhone(); StartNotifyWatcher(); StartPetTalk();
            if (S.NewYear) SetNewYear(true);
            if (!string.IsNullOrWhiteSpace(S.UpdateRepo) && (DateTime.Now - S.LastUpdateCheck).TotalHours > 20)
                _ = Task.Run(async () => { await Task.Delay(15000); var msg = await Dispatcher.InvokeAsync(() => CheckUpdate(false)).Task.Unwrap(); if (msg.StartsWith("Есть новая")) Dispatcher.Invoke(() => ShowBanner("", "Доступно обновление", "Настройки → Обновления", null, Color.FromRgb(52, 199, 89), 6)); });
        }
    }
}
