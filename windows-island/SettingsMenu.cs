using System.Linq;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NebulaIsland
{
    // Simple settings: a short menu, each section on its own small page with a «Назад» button.
    public partial class IslandWindow
    {
        string setSub;
        double PageMaxH => Math.Max(220, MaxIslandHeight - 90);

        FrameworkElement BuildSettingsMenu()
        {
            var host = new StackPanel();
            if (setSub == null)
            {
                foreach (var (id, glyph, ttl, sub) in new[] {
                    ("look", "", "Внешний вид", "Тема, место, размер, анимации"),
                    ("notify", "", "Уведомления", "Громкость, сообщения, игры"),
                    ("tabs", "", "Цвета вкладок", "Свой цвет для каждой вкладки"),
                    ("general", "", "Общее", "Город, автозапуск, горячая клавиша"),
                    ("layout", "\uE8A9", "Вкладки", "Какие вкладки видны и в каком порядке"),
                    ("claude", "\uE9D2", "Лимиты Claude", "5-часовой и недельный лимит рядом с островом"),
                    ("check", "\uE9D9", "Проверка и отчёт", "Что работает, отчёт для исправления ошибок"),
                    ("update", "\uE896", "Обновления", "Версия " + AppVersion) })
                {
                    var row = new DockPanel();
                    var chev = Glyph("", 11); chev.Opacity = .6; DockPanel.SetDock(chev, Dock.Right); row.Children.Add(chev);
                    var ic = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Child = Glyph(glyph, 15), Margin = new Thickness(0, 0, 12, 0) };
                    DockPanel.SetDock(ic, Dock.Left); row.Children.Add(ic);
                    var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    tx.Children.Add(T(ttl, 14, FontWeights.SemiBold)); tx.Children.Add(T(sub, 11, null, Dim));
                    row.Children.Add(tx);
                    var sid = id;
                    var b = Btn(row, () => { setSub = sid; RebuildSettings(); }, null, 8, 12, CardBg);
                    b.Margin = new Thickness(0, 0, 0, 6); b.Padding = new Thickness(10, 8, 12, 8);
                    host.Children.Add(b);
                }
                var quit = TextBtn("Закрыть остров", Quit); quit.HorizontalAlignment = HorizontalAlignment.Left; quit.Margin = new Thickness(0, 6, 0, 0);
                host.Children.Add(quit);
                return host;
            }

            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var back = TextBtn("‹ Назад", () => { setSub = null; RebuildSettings(); });
            head.Children.Add(back);
            var title = T(setSub switch { "look" => "Внешний вид", "notify" => "Уведомления", "tabs" => "Цвета вкладок", "layout" => "Вкладки", "claude" => "Лимиты Claude", "check" => "Проверка и отчёт", "update" => "Обновления", _ => "Общее" }, 15, FontWeights.Bold);
            title.VerticalAlignment = VerticalAlignment.Center; title.Margin = new Thickness(6, 0, 0, 0);
            head.Children.Add(title);
            host.Children.Add(head);
            var body = new StackPanel();
            host.Children.Add(new ScrollViewer { Content = body, MaxHeight = PageMaxH, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            FrameworkElement Line(string label, UIElement ctrl, string hint = null)
            {
                var d = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
                DockPanel.SetDock(ctrl, Dock.Right); d.Children.Add(ctrl);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(T(label, 13, FontWeights.SemiBold));
                if (hint != null) { var h = T(hint, 11, null, Dim); h.TextWrapping = TextWrapping.Wrap; h.TextTrimming = TextTrimming.None; sp.Children.Add(h); }
                d.Children.Add(sp); return d;
            }
            CheckBox Check(bool val, Action<bool> set) { var c = new CheckBox { IsChecked = val, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) }; c.Click += (s, e) => { set(c.IsChecked == true); S.Save(); }; return c; }
            StackPanel Choice(string current, (string id, string label)[] opts, Action<string> set)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var (id, label) in opts) sp.Children.Add(TextBtn(label, () => { set(id); RebuildSettings(); }, id == current));
                return sp;
            }

            switch (setSub)
            {
                case "look":
                    FrameworkElement Stepper(Func<string> show, Action<int> step)
                    {
                        var sp = new StackPanel { Orientation = Orientation.Horizontal };
                        var t = T(show(), 13, FontWeights.SemiBold); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 0, 8, 0); t.MinWidth = 46; t.TextAlignment = TextAlignment.Right;
                        sp.Children.Add(t);
                        sp.Children.Add(TextBtn("−", () => { step(-1); S.Save(); t.Text = show(); }));
                        sp.Children.Add(TextBtn("+", () => { step(1); S.Save(); t.Text = show(); }));
                        return sp;
                    }

                    // Каждая группа — в свою карточку-бордербокс (GroupCard)
                    StackPanel g = null;
                    void Grp(string title) { g = new StackPanel(); body.Children.Add(GroupCard(title, g)); }

                    // —— Тема и размер ——
                    Grp("Тема и размер");
                    g.Children.Add(Line("Тема", Choice(S.Theme, new[] { ("cover", "Обложка"), ("black", "Чёрная"), ("glass", "Стекло") }, v => { S.Theme = v; S.Save(); ApplyTheme(); })));
                    g.Children.Add(Line("Где остров", Choice(S.Position, new[] { ("left", "Слева"), ("center", "Центр"), ("right", "Справа") }, v => { S.Position = v; S.Save(); PlaceIsland(); })));
                    g.Children.Add(Line("Остров где угодно", Check(S.Detached, v => { S.Detached = !v; ToggleDetach(); }), "Открепи и перетащи мышкой в любое место"));
                    var size = new StackPanel { Orientation = Orientation.Horizontal };
                    var st = T(S.Scale + "%", 13, FontWeights.SemiBold); st.VerticalAlignment = VerticalAlignment.Center; st.Margin = new Thickness(0, 0, 8, 0); size.Children.Add(st);
                    size.Children.Add(TextBtn("−", () => { S.Scale = Math.Max(70, S.Scale - 10); S.Save(); PlaceIsland(); st.Text = S.Scale + "%"; Resize(true); }));
                    size.Children.Add(TextBtn("+", () => { S.Scale = Math.Min(140, S.Scale + 10); S.Save(); PlaceIsland(); st.Text = S.Scale + "%"; Resize(true); }));
                    g.Children.Add(Line("Размер", size));
                    g.Children.Add(Line("Ширина открытого острова", Stepper(() => Math.Clamp(S.OpenWidth, 440, 720).ToString("0"), d => { S.OpenWidth = Math.Clamp(S.OpenWidth + d * 20, 440, 720); PlaceIsland(); ApplyCompact(); })));

                    // —— Рамка и края ——
                    Grp("Рамка и края");
                    g.Children.Add(Line("Толщина рамки", Stepper(() => S.BorderW + " px", d => { S.BorderW = Math.Clamp(S.BorderW + d * .5, 0, 4); ApplyRim(); })));
                    g.Children.Add(Line("Скругление углов", Stepper(() => S.Radius.ToString("0"), d => { S.Radius = Math.Clamp(S.Radius + d * 4, 4, 40); if (opened) isl.CornerRadius = new CornerRadius(S.Radius); })));
                    g.Children.Add(Line("Светящаяся рамка", Check(S.Glow, v => S.Glow = v), "Светится цветом обложки и пульсирует под музыку"));
                    g.Children.Add(Line("Светлая кромка", Check(S.Rim, v => { S.Rim = v; ApplyRim(); }), "Тонкий блик по краю, остров виден на тёмных обоях"));
                    g.Children.Add(Line("Тень", Check(S.Shadow, v => { S.Shadow = v; ApplyRim(); })));

                    // —— Движение ——
                    Grp("Движение");
                    g.Children.Add(Line("Анимации появления", Check(S.Animations, v => S.Animations = v)));
                    g.Children.Add(Line("Раскрытие", Choice(S.Expand, new[] { ("smooth", "Плавно"), ("spring", "Пружина"), ("drop", "Капля"), ("fast", "Быстро") }, v => { S.Expand = v; S.Save(); })));
                    g.Children.Add(Line("Край танцует под музыку", Check(S.BeatEdge, v => S.BeatEdge = v)));
                    g.Children.Add(Line("Глаза в покое", Check(S.Eyes, v => { S.Eyes = v; UpdateMini(true); }), "Когда ничего не играет, глаза следят за курсором"));

                    // —— Питомец ——
                    Grp("Питомец");
                    g.Children.Add(Line("Показывать питомца", Check(S.Pet, v => { S.Pet = v; UpdateMini(true); }), "Спит, когда тебя нет, просыпается, танцует под музыку и болтает"));
                    var kinds = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
                    foreach (var (id, nm, who) in PetKinds) { var k = id; var b = TextBtn(nm, () => { S.PetKind = k; S.PetName = ""; S.Save(); UpdateMini(true); RebuildSettings(); PetSay("wake"); }, PetKind == id); b.ToolTip = who; b.Margin = new Thickness(0, 0, 6, 6); kinds.Children.Add(b); }
                    g.Children.Add(kinds);
                    g.Children.Add(Hint(PetName + " — " + PetKinds.First(k => k.id == PetKind).who));
                    g.Children.Add(Line("Питомец говорит", Check(S.PetTalk, v => { S.PetTalk = v; if (!v) { petSpeech = null; UpdateMini(true); } }), "Фразы появляются прямо на острове"));
                    g.Children.Add(Line("Как часто", Choice(S.PetChatty, new[] { ("rare", "Редко"), ("normal", "Обычно"), ("often", "Часто") }, v => { S.PetChatty = v; S.Save(); nextChat = DateTime.Now.AddSeconds(20); })));
                    var talkRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                    talkRow.Children.Add(TextBtn("💬 Скажи что-нибудь", () => { Close(true); var c = new[] { "idle", "newyear", "music", "wake" }; PetSay(c[Random.Shared.Next(c.Length)]); }));
                    talkRow.Children.Add(TextBtn("🧸 3D-питомец на экране", () => Pets3D.Toggle(this)));
                    g.Children.Add(talkRow);

                    // —— Новогоднее ——
                    Grp("Новогоднее");
                    g.Children.Add(Line("Новогодний снег", Check(S.NewYear, v => SetNewYear(v)), "Снег на весь экран, сугробы, иней, гирлянда вокруг острова. Мышкой можно раскидать сугроб"));
                    var nyRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) }; nyRow.Children.Add(TextBtn("☃ Слепить снеговика", MakeSnowman)); nyRow.Children.Add(TextBtn("💥 Разрушить", BreakSnowmen)); nyRow.Children.Add(TextBtn("🚜 Вызвать снегоуборщик", CallPlow)); g.Children.Add(nyRow);

                    // —— Шрифт ——
                    Grp("Шрифт");
                    var fonts = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
                    foreach (var f in FontChoices())
                    {
                        var ff = f; var src = f.Source; bool cur = (S.Font ?? "") == src || (string.IsNullOrEmpty(S.Font) && src == "Segoe UI Variable Text");
                        var t = T(f.Source.Contains('#') ? f.Source[(f.Source.IndexOf('#') + 1)..] : f.Source, 12, FontWeights.SemiBold, cur ? Brushes.Black : Ink); t.FontFamily = f;
                        var b = Btn(t, () => { S.Font = src; S.Save(); ApplyFont(); RebuildSettings(); }, null, 0, 8, cur ? Brushes.White : new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)));
                        b.Padding = new Thickness(10, 5, 10, 5); b.Margin = new Thickness(0, 0, 6, 6); fonts.Children.Add(b);
                    }
                    g.Children.Add(fonts);
                    g.Children.Add(Hint("Свои шрифты (.ttf, .otf) положи в папку и открой эту страницу заново."));
                    g.Children.Add(TextBtn("Открыть папку шрифтов", () => { System.IO.Directory.CreateDirectory(FontsDir); Launch(FontsDir); }));
                    break;
                case "notify":
                    body.Children.Add(Line("Громкость и яркость", Check(S.VolumeOsd, v => S.VolumeOsd = v), "Показывать полоску при нажатии клавиш"));
                    body.Children.Add(Line("Прятать окно громкости Windows", Check(S.HideWinOsd, v => S.HideWinOsd = v), "Работает только в Windows 10"));
                    body.Children.Add(Line("Сообщения", Check(S.MessageBanners, v => S.MessageBanners = v), "Telegram, Discord, WhatsApp"));
                    body.Children.Add(Line("Caps Lock и Num Lock", Check(S.LockBanners, v => S.LockBanners = v)));
                    body.Children.Add(Line("Загрузки", Check(S.DownloadBanners, v => S.DownloadBanners = v), "Что скачивается и когда готово"));
                    body.Children.Add(Line("Прятать в играх и видео", Check(S.HideFullscreen, v => S.HideFullscreen = v), "Когда что-то открыто на весь экран"));
                    body.Children.Add(Line("Игровой режим", Check(S.GameStats, v => S.GameStats = v), "В играх показывать CPU, RAM и GPU вместо того, чтобы прятаться"));
                    break;
                case "tabs":
                    body.Children.Add(Hint("Нажми на цвет рядом с вкладкой. ✕ убирает цвет."));
                    foreach (var (id, glyph, label) in AllTabDefs)
                    {
                        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                        var sw = new StackPanel { Orientation = Orientation.Horizontal };
                        var tabId = id; string cur = S.TabColors.TryGetValue(id, out var cc) ? cc : null;
                        var none = Btn(T("✕", 10, FontWeights.Bold, Dim), () => { S.TabColors.Remove(tabId); S.Save(); RebuildSettings(); ApplyTabColors(); }, "Без цвета", 0, 10);
                        none.Width = 20; none.Height = 20; none.Margin = new Thickness(0, 0, 6, 0); sw.Children.Add(none);
                        foreach (var hx in Palette)
                        {
                            var hex = hx;
                            var dot = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Hex(hx)), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand, BorderBrush = Brushes.White, BorderThickness = new Thickness(cur == hx ? 2 : 0) };
                            dot.MouseLeftButtonUp += (s, e) => { S.TabColors[tabId] = hex; S.Save(); RebuildSettings(); ApplyTabColors(); };
                            sw.Children.Add(dot);
                        }
                        DockPanel.SetDock(sw, Dock.Right); row.Children.Add(sw);
                        var lab = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                        lab.Children.Add(Glyph(glyph, 12)); var lt = T(label, 12); lt.Margin = new Thickness(8, 0, 0, 0); lab.Children.Add(lt);
                        row.Children.Add(lab);
                        body.Children.Add(row);
                    }
                    break;
                case "claude":
                    BuildClaudePage(body);
                    break;
                case "layout":
                    BuildLayoutPage(body);
                    break;
                case "check":
                    BuildCheckPage(body);
                    break;
                case "update":
                    BuildUpdatePage(body);
                    break;
                default:
                    cityBox = MakeBox(140); cityBox.Text = S.City;
                    cityBox.KeyDown += async (s, e) => { if (e.Key == Key.Enter) await SetCity(); };
                    var city = new StackPanel { Orientation = Orientation.Horizontal };
                    city.Children.Add(cityBox); var ok = TextBtn("OK", async () => await SetCity()); ok.Margin = new Thickness(6, 0, 0, 0); city.Children.Add(ok);
                    body.Children.Add(Line("Город для погоды", city));
                    autoBox = new CheckBox { IsChecked = Autostart.Get(), VerticalAlignment = VerticalAlignment.Center };
                    autoBox.Click += (s, e) => { autoBox.IsChecked = Autostart.Set(autoBox.IsChecked == true); Toast(autoBox.IsChecked == true ? "Остров будет запускаться вместе с Windows" : "Автозапуск выключен"); };
                    body.Children.Add(Line("Запускать вместе с Windows", autoBox));
                    var brk = new StackPanel { Orientation = Orientation.Horizontal };
                    var bt = T(S.BreakMin + " мин", 13, FontWeights.SemiBold); bt.VerticalAlignment = VerticalAlignment.Center; bt.Margin = new Thickness(0, 0, 8, 0); brk.Children.Add(bt);
                    brk.Children.Add(TextBtn("−", () => { S.BreakMin = Math.Max(1, S.BreakMin - 1); S.Save(); bt.Text = S.BreakMin + " мин"; FocusDraw(); }));
                    brk.Children.Add(TextBtn("+", () => { S.BreakMin = Math.Min(30, S.BreakMin + 1); S.Save(); bt.Text = S.BreakMin + " мин"; FocusDraw(); }));
                    body.Children.Add(Line("Перерыв в фокус-таймере", brk));
                    body.Children.Add(Line("Горячая клавиша", T(hotkeyText, 13, FontWeights.SemiBold, Dim), "Открывает и закрывает остров"));
                    break;
            }
            return host;
        }
    }
}
