using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Path = System.IO.Path;
using System.Windows.Threading;

namespace NebulaIsland
{
    public class CalEvent { public string Title { get; set; } public DateTime Start { get; set; } public DateTime End { get; set; } public bool AllDay { get; set; } public string Source { get; set; } }
    public class ChatMsg { public string Role { get; set; } public string Text { get; set; } }

    public partial class IslandWindow
    {
        [DllImport("user32.dll")] static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        // ================= Caps Lock / Num Lock =================
        int lastCaps = -1, lastNum = -1;
        void CheckLocks()
        {
            int caps = GetKeyState(0x14) & 1, num = GetKeyState(0x90) & 1;
            if (lastCaps >= 0 && caps != lastCaps && S.LockBanners) ShowBanner("", caps == 1 ? "Caps Lock включён" : "Caps Lock выключен", null, null, caps == 1 ? Color.FromRgb(255, 159, 10) : Color.FromRgb(120, 120, 128), 1.4);
            if (lastNum >= 0 && num != lastNum && S.LockBanners) ShowBanner("", num == 1 ? "Num Lock включён" : "Num Lock выключен", null, null, Color.FromRgb(120, 120, 128), 1.4);
            lastCaps = caps; lastNum = num;
        }

        // ================= downloads =================
        string downloadsDir; readonly Dictionary<string, (long size, DateTime at)> dl = new();
        Action bannerAction;
        static readonly string[] TempExt = { ".crdownload", ".part", ".download", ".opdownload" };
        void InitDownloads()
        {
            try
            {
                if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p) == 0) { downloadsDir = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); }
            }
            catch { }
            downloadsDir ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
        void CheckDownloads()
        {
            if (!S.DownloadBanners || downloadsDir == null || !Directory.Exists(downloadsDir)) return;
            try
            {
                var temps = Directory.EnumerateFiles(downloadsDir).Where(f => TempExt.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))).ToList();
                foreach (var t in temps)
                {
                    long size; try { size = new FileInfo(t).Length; } catch { continue; }
                    double speed = 0;
                    if (dl.TryGetValue(t, out var prev)) speed = Math.Max(0, (size - prev.size) / Math.Max(.5, (DateTime.Now - prev.at).TotalSeconds));
                    dl[t] = (size, DateTime.Now);
                    var name = Path.GetFileNameWithoutExtension(t);
                    if (name.StartsWith("Unconfirmed", StringComparison.OrdinalIgnoreCase)) name = "файл";
                    if (!opened) ShowBanner("", "Скачивается: " + name, MB(size) + (speed > 0 ? "  ·  " + SysInfo.Speed(speed) : ""), null, Color.FromRgb(124, 108, 255), 2.5);
                }
                foreach (var gone in dl.Keys.Where(k => !temps.Contains(k)).ToList())
                {
                    dl.Remove(gone);
                    var done = new DirectoryInfo(downloadsDir).EnumerateFiles().Where(f => !TempExt.Contains(f.Extension.ToLowerInvariant()) && (DateTime.Now - f.LastWriteTime).TotalSeconds < 30)
                        .OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
                    if (done == null) continue;
                    var path = done.FullName;
                    if (!shelf.Contains(path)) { shelf.Add(path); Store.Save("shelf.json", shelf); RenderShelf(); }
                    bannerAction = () => Launch(path);
                    ShowBanner("", "Загружено: " + done.Name, MB(done.Length) + "  ·  нажми, чтобы открыть. Файл на полке.", null, Color.FromRgb(52, 199, 89), 6);
                }
            }
            catch { }
        }
        static string MB(long b) => b > 1 << 30 ? (b / 1073741824.0).ToString("0.0") + " ГБ" : b > 1 << 20 ? (b / 1048576.0).ToString("0.0") + " МБ" : Math.Max(1, b / 1024) + " КБ";

        // ================= calendar: own events + iCal (Google, Outlook) =================
        List<CalEvent> calOwn, calSub = new(); List<string> calUrls; DateTime calMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), calDay = DateTime.Today;
        UniformGrid calGrid; TextBlock calTitle; StackPanel calDayList; TextBox evTitle, evTime, evDur, icsUrl; StackPanel icsList;
        IEnumerable<CalEvent> AllEvents() => calOwn.Concat(calSub);
        FrameworkElement BuildCalendar()
        {
            var p = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var nav = new StackPanel { Orientation = Orientation.Horizontal };
            nav.Children.Add(Btn(Glyph("", 11), () => { calMonth = calMonth.AddMonths(-1); RenderCalendarMonth(); }, "Назад", 6, 8));
            nav.Children.Add(TextBtn("Сегодня", () => { calMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); calDay = DateTime.Today; RenderCalendarMonth(); }));
            nav.Children.Add(Btn(Glyph("", 11), () => { calMonth = calMonth.AddMonths(1); RenderCalendarMonth(); }, "Вперёд", 6, 8));
            DockPanel.SetDock(nav, Dock.Right); head.Children.Add(nav);
            calTitle = T("", 15, FontWeights.Bold); calTitle.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(calTitle);
            p.Children.Add(head);
            var wd = new UniformGrid { Columns = 7 };
            foreach (var d in new[] { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" }) { var t = T(d, 10, FontWeights.SemiBold, Dim); t.HorizontalAlignment = HorizontalAlignment.Center; wd.Children.Add(t); }
            p.Children.Add(wd);
            calGrid = new UniformGrid { Columns = 7, Rows = 6 }; p.Children.Add(calGrid);
            calDayList = new StackPanel { Margin = new Thickness(0, 8, 0, 0) }; p.Children.Add(calDayList);
            var add = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            evTitle = MakeBox(200, ph: "Название события"); evTime = MakeBox(64, ph: "18:30"); evTime.ToolTip = "Время, например 18:30. Пусто — на весь день"; evDur = MakeBox(46); evDur.Text = "60"; evDur.ToolTip = "Длительность, минут";
            add.Children.Add(evTitle); evTime.Margin = new Thickness(6, 0, 0, 0); add.Children.Add(evTime); evDur.Margin = new Thickness(6, 0, 0, 0); add.Children.Add(evDur);
            var mn = T(" мин", 11, null, Dim); mn.VerticalAlignment = VerticalAlignment.Center; add.Children.Add(mn);
            var ok = TextBtn("+ Событие", AddEvent, true); ok.Margin = new Thickness(6, 0, 0, 0); add.Children.Add(ok);
            p.Children.Add(add);
            p.Children.Add(Hint("Выбери день, впиши название, время (пусто — весь день) и длительность."));
            p.Children.Add(Section("Google и Outlook"));
            p.Children.Add(Hint("Google: Настройки календаря → «Секретный адрес в формате iCal». Outlook: Настройки → Календарь → Общие календари → Опубликовать → ссылка ICS. Вставь ссылку сюда."));
            var sub = new StackPanel { Orientation = Orientation.Horizontal };
            icsUrl = MakeBox(330, ph: "Ссылка iCal (https://…)"); sub.Children.Add(icsUrl);
            var addUrl = TextBtn("Подключить", async () => { var u = icsUrl.Text.Trim(); if (!u.StartsWith("http") && !u.StartsWith("webcal")) { Toast("Нужна ссылка, начинается с https://"); return; } calUrls.Add(u.Replace("webcal://", "https://")); Store.Save("calendars.json", calUrls); icsUrl.Text = ""; Keyboard.ClearFocus(); editing = false; await LoadIcs(); RenderIcsList(); });
            addUrl.Margin = new Thickness(6, 0, 0, 0); sub.Children.Add(addUrl);
            p.Children.Add(sub);
            icsList = new StackPanel { Margin = new Thickness(0, 4, 0, 0) }; p.Children.Add(icsList);
            return new ScrollViewer { Content = p, MaxHeight = PageMaxH, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }
        void RenderCalendarMonth()
        {
            if (calGrid == null) return;
            calTitle.Text = Ru.TextInfo.ToTitleCase(calMonth.ToString("MMMM yyyy", Ru));
            calGrid.Children.Clear();
            var start = calMonth.AddDays(-(((int)calMonth.DayOfWeek + 6) % 7));
            var evs = AllEvents().ToList();
            for (int i = 0; i < 42; i++)
            {
                var d = start.AddDays(i);
                bool inMonth = d.Month == calMonth.Month, today = d == DateTime.Today, sel = d == calDay;
                int count = evs.Count(e => e.Start.Date <= d && e.End.Date >= d && !(e.End.Date == d && e.End.TimeOfDay == TimeSpan.Zero && e.End.Date > e.Start.Date));
                var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var n = T(d.Day.ToString(), 12, today ? FontWeights.Bold : FontWeights.Normal, inMonth ? Ink : Dim); n.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(n);
                var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 5 };
                for (int k = 0; k < Math.Min(3, count); k++) dots.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = new SolidColorBrush(Color.FromRgb(125, 190, 255)), Margin = new Thickness(1, 0, 1, 0) });
                sp.Children.Add(dots);
                var day = d;
                var b = Btn(sp, () => { calDay = day; if (day.Month != calMonth.Month) calMonth = new DateTime(day.Year, day.Month, 1); RenderCalendarMonth(); }, null, 3, 8,
                    sel ? new SolidColorBrush(Color.FromArgb(150, Accent.R, Accent.G, Accent.B)) : today ? new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)) : Brushes.Transparent);
                b.Margin = new Thickness(1); calGrid.Children.Add(b);
            }
            calDayList.Children.Clear();
            calDayList.Children.Add(T(Ru.TextInfo.ToTitleCase(calDay.ToString("dddd, d MMMM", Ru)), 13, FontWeights.SemiBold));
            var list = evs.Where(e => e.Start.Date <= calDay && e.End.Date >= calDay && !(e.End.Date == calDay && e.End.TimeOfDay == TimeSpan.Zero && e.End.Date > e.Start.Date)).OrderBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start).ToList();
            if (list.Count == 0) calDayList.Children.Add(Hint("Событий нет."));
            foreach (var e in list)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
                if (e.Source == null) { var it = e; var x = Btn(Glyph(G_Close2, 10), () => { calOwn.Remove(it); Store.Save("events.json", calOwn); RenderCalendarMonth(); }, "Удалить", 5, 8); DockPanel.SetDock(x, Dock.Right); row.Children.Add(x); }
                var tm = T(e.AllDay ? "весь день" : e.Start.ToString("HH:mm") + "–" + e.End.ToString("HH:mm"), 11, FontWeights.SemiBold, Dim); tm.Width = 84; DockPanel.SetDock(tm, Dock.Left); row.Children.Add(tm);
                row.Children.Add(T(e.Title + (e.Source != null ? "  ·  " + e.Source : ""), 13));
                calDayList.Children.Add(row);
            }
            if (opened && tab == "calendar") Resize(true);
        }
        void AddEvent()
        {
            var title = evTitle.Text.Trim(); if (title.Length == 0) { Toast("Напиши название события"); return; }
            var ev = new CalEvent { Title = title };
            var ts = evTime.Text.Trim().Replace('.', ':');
            if (ts.Length == 0) { ev.AllDay = true; ev.Start = calDay; ev.End = calDay.AddDays(1); }
            else if (TimeSpan.TryParse(ts, CultureInfo.InvariantCulture, out var t) && t.TotalHours < 24)
            { ev.Start = calDay + t; ev.End = ev.Start.AddMinutes(int.TryParse(evDur.Text.Trim(), out var m) && m > 0 ? m : 60); }
            else { Toast("Время в виде 18:30 или оставь пустым"); return; }
            calOwn.Add(ev); Store.Save("events.json", calOwn); evTitle.Text = ""; Keyboard.ClearFocus(); editing = false; RenderCalendarMonth(); Toast("Событие добавлено");
        }
        void RenderIcsList()
        {
            icsList.Children.Clear();
            foreach (var u in calUrls.ToList())
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
                var uu = u; var x = Btn(Glyph(G_Close2, 10), () => { calUrls.Remove(uu); Store.Save("calendars.json", calUrls); _ = LoadIcs(); RenderIcsList(); }, "Отключить", 5, 8);
                DockPanel.SetDock(x, Dock.Right); row.Children.Add(x);
                string host; try { host = new Uri(u).Host; } catch { host = u; }
                row.Children.Add(T("📅 " + host + "  ·  " + calSub.Count(e => e.Source == host) + " событий", 12, null, Dim));
                icsList.Children.Add(row);
            }
        }
        static readonly HttpClient icsHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        async Task LoadIcs()
        {
            var all = new List<CalEvent>();
            foreach (var u in calUrls.ToList())
            {
                try
                {
                    var text = await icsHttp.GetStringAsync(u);
                    string host; try { host = new Uri(u).Host; } catch { host = "календарь"; }
                    all.AddRange(ParseIcs(text, host));
                }
                catch (Exception e) { Log.Write("ics " + e.Message); }
            }
            calSub = all; RenderCalendarMonth(); RenderIcsList();
        }
        static List<CalEvent> ParseIcs(string text, string source)
        {
            var res = new List<CalEvent>();
            var lines = new List<string>();
            foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
                if ((raw.StartsWith(" ") || raw.StartsWith("\t")) && lines.Count > 0) lines[^1] += raw[1..]; else lines.Add(raw);
            Dictionary<string, string> cur = null;
            foreach (var l in lines)
            {
                if (l == "BEGIN:VEVENT") cur = new Dictionary<string, string>();
                else if (l == "END:VEVENT" && cur != null)
                {
                    try { res.AddRange(Expand(cur, source)); } catch { }
                    cur = null;
                }
                else if (cur != null)
                {
                    int c = l.IndexOf(':'); if (c < 0) continue;
                    var key = l[..c]; var val = l[(c + 1)..];
                    var name = key.Split(';')[0];
                    if (name is "DTSTART" or "DTEND" or "SUMMARY" or "RRULE") cur[name] = val; if (name is "DTSTART" or "DTEND") cur[name + "P"] = key;
                }
            }
            return res;
        }
        static DateTime ParseIcsDate(string v, out bool allDay)
        {
            allDay = v.Length == 8;
            if (allDay) return DateTime.ParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture);
            bool utc = v.EndsWith("Z"); v = v.TrimEnd('Z');
            var d = DateTime.ParseExact(v, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
            return utc ? DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime() : d;
        }
        static IEnumerable<CalEvent> Expand(Dictionary<string, string> e, string source)
        {
            if (!e.TryGetValue("DTSTART", out var ds)) yield break;
            var start = ParseIcsDate(ds, out var allDay);
            var end = e.TryGetValue("DTEND", out var de) ? ParseIcsDate(de, out _) : allDay ? start.AddDays(1) : start.AddHours(1);
            var title = (e.TryGetValue("SUMMARY", out var s) ? s : "Событие").Replace("\\,", ",").Replace("\\n", " ").Replace("\\;", ";");
            var len = end - start;
            DateTime from = DateTime.Today.AddDays(-45), to = DateTime.Today.AddDays(120);
            if (!e.TryGetValue("RRULE", out var rr))
            {
                if (end >= from && start <= to) yield return new CalEvent { Title = title, Start = start, End = end, AllDay = allDay, Source = source };
                yield break;
            }
            var parts = rr.Split(';').Select(x => x.Split('=')).Where(x => x.Length == 2).ToDictionary(x => x[0], x => x[1]);
            parts.TryGetValue("FREQ", out var freq);
            int interval = parts.TryGetValue("INTERVAL", out var iv) && int.TryParse(iv, out var ivv) ? ivv : 1;
            int count = parts.TryGetValue("COUNT", out var cnt) && int.TryParse(cnt, out var cv) ? cv : int.MaxValue;
            DateTime until = parts.TryGetValue("UNTIL", out var un) ? ParseIcsDate(un.Length >= 15 ? un[..15] + (un.EndsWith("Z") ? "Z" : "") : un[..8], out _) : DateTime.MaxValue;
            var cur = start; int n = 0;
            while (n < count && cur <= until && cur <= to && n < 2000)
            {
                if (cur + len >= from) yield return new CalEvent { Title = title, Start = cur, End = cur + len, AllDay = allDay, Source = source };
                n++;
                cur = freq switch { "DAILY" => cur.AddDays(interval), "WEEKLY" => cur.AddDays(7 * interval), "MONTHLY" => cur.AddMonths(interval), "YEARLY" => cur.AddYears(interval), _ => DateTime.MaxValue };
                if (cur == DateTime.MaxValue) break;
            }
        }
        void CalendarTick()
        {
            var now = DateTime.Now; var day = now.ToString("yyyy-MM-dd");
            foreach (var e in AllEvents().Where(x => !x.AllDay && x.Start.Date == DateTime.Today))
            {
                string k = day + "|cal|" + e.Start.ToString("HHmm") + e.Title;
                if (now >= e.Start.AddMinutes(-10) && now < e.Start.AddMinutes(-9) && fired.Add(k))
                    ShowBanner("", "Через 10 минут: " + e.Title, e.Start.ToString("HH:mm") + (e.Source != null ? "  ·  " + e.Source : ""), null, Color.FromRgb(255, 170, 60), 7);
            }
        }

        // ================= AI chat (Groq or OpenRouter, your own free key) =================
        List<ChatMsg> chat = new(); StackPanel chatList; ScrollViewer chatScroll; TextBox chatInput; TextBlock chatModel; bool chatBusy;
        static readonly HttpClient aiHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        (string url, string model, string name) AiProvider() => S.AiProvider switch
        {
            "openrouter" => ("https://openrouter.ai/api/v1/chat/completions", string.IsNullOrWhiteSpace(S.AiModel) ? "meta-llama/llama-3.3-70b-instruct:free" : S.AiModel, "OpenRouter"),
            "groq" => ("https://api.groq.com/openai/v1/chat/completions", string.IsNullOrWhiteSpace(S.AiModel) ? "llama-3.3-70b-versatile" : S.AiModel, "Groq"),
            _ => ("https://generativelanguage.googleapis.com/v1beta/openai/chat/completions", string.IsNullOrWhiteSpace(S.AiModel) ? "gemini-2.5-flash" : S.AiModel, "Gemini"),
        };
        string AiKey
        {
            get { try { return string.IsNullOrEmpty(S.AiKeyEnc) ? "" : Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(S.AiKeyEnc), null, System.Security.Cryptography.DataProtectionScope.CurrentUser)); } catch { return ""; } }
            set { S.AiKeyEnc = string.IsNullOrEmpty(value) ? "" : Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, System.Security.Cryptography.DataProtectionScope.CurrentUser)); S.Save(); }
        }
        FrameworkElement BuildChat()
        {
            var p = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var bt = new StackPanel { Orientation = Orientation.Horizontal };
            bt.Children.Add(TextBtn("Ключ", ShowKeyDialog)); bt.Children.Add(TextBtn("Новый чат", () => { chat.Clear(); RenderChat(); }));
            DockPanel.SetDock(bt, Dock.Right); head.Children.Add(bt);
            chatModel = T("", 11, FontWeights.SemiBold, Dim); chatModel.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(chatModel);
            p.Children.Add(head);
            chatList = new StackPanel();
            chatScroll = new ScrollViewer { Content = chatList, MaxHeight = Math.Min(320, PageMaxH - 60), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            p.Children.Add(chatScroll);
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var send = TextBtn("➤", async () => await SendChat(), true); send.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(send, Dock.Right); row.Children.Add(send);
            chatInput = MakeBox(ph: "Спроси что угодно…"); chatInput.KeyDown += async (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; await SendChat(); } };
            row.Children.Add(chatInput);
            p.Children.Add(row);
            RenderChat();
            return p;
        }
        void RenderChat()
        {
            var (_, model, name) = AiProvider();
            chatModel.Text = name + " · " + model;
            chatList.Children.Clear();
            if (string.IsNullOrEmpty(AiKey))
            {
                chatList.Children.Add(Hint("Чтобы спрашивать ИИ, нужен бесплатный ключ. Gemini: зайди на aistudio.google.com → Get API key → Create API key. Ещё можно Groq (console.groq.com) или OpenRouter (openrouter.ai). Потом нажми «Ключ», выбери сервис и вставь ключ. Ключ хранится только на этом компьютере в зашифрованном виде."));
                return;
            }
            if (chat.Count == 0) chatList.Children.Add(Hint("Спроси что угодно. Enter — отправить. Ответ можно выделить и скопировать."));
            foreach (var m in chat)
            {
                bool me = m.Role == "user";
                var tb = new TextBox { Text = m.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Ink, FontSize = 13, SelectionBrush = new SolidColorBrush(Accent), Padding = new Thickness(0) };
                var bubble = new Border { Child = tb, Padding = new Thickness(11, 7, 11, 7), CornerRadius = new CornerRadius(12), Margin = new Thickness(me ? 60 : 0, 0, me ? 0 : 40, 6),
                    Background = me ? new SolidColorBrush(Color.FromArgb(170, Accent.R, Accent.G, Accent.B)) : CardBg, HorizontalAlignment = me ? HorizontalAlignment.Right : HorizontalAlignment.Left };
                chatList.Children.Add(bubble);
            }
            if (chatBusy) chatList.Children.Add(Hint("Думаю…"));
            chatScroll.ScrollToEnd();
            if (opened && tab == "chat") Resize(true);
        }
        async Task SendChat()
        {
            var q = chatInput.Text.Trim(); if (q.Length == 0 || chatBusy) return;
            var key = AiKey; if (string.IsNullOrEmpty(key)) { ShowKeyDialog(); return; }
            chat.Add(new ChatMsg { Role = "user", Text = q }); chatInput.Text = ""; chatBusy = true; RenderChat();
            var (url, model, _) = AiProvider();
            try
            {
                var msgs = new List<object> { new { role = "system", content = "Ты дружелюбный помощник. Отвечай коротко и по делу на языке вопроса." } };
                msgs.AddRange(chat.TakeLast(12).Select(m => (object)new { role = m.Role, content = m.Text }));
                var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(JsonSerializer.Serialize(new { model, messages = msgs, temperature = 0.7 }), Encoding.UTF8, "application/json") };
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
                if (S.AiProvider == "openrouter") req.Headers.Add("X-Title", "Nebula Island");
                using var r = await aiHttp.SendAsync(req);
                var body = await r.Content.ReadAsStringAsync();
                using var d0 = JsonDocument.Parse(body);
                var root = d0.RootElement.ValueKind == JsonValueKind.Array && d0.RootElement.GetArrayLength() > 0 ? d0.RootElement[0] : d0.RootElement;
                string ans = r.IsSuccessStatusCode ? root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()
                    : "Ошибка: " + (root.TryGetProperty("error", out var er) && er.TryGetProperty("message", out var em) ? em.GetString() : r.StatusCode.ToString());
                chat.Add(new ChatMsg { Role = "assistant", Text = ans?.Trim() ?? "" });
            }
            catch (Exception e) { chat.Add(new ChatMsg { Role = "assistant", Text = "Не получилось связаться: " + e.Message }); }
            chatBusy = false; RenderChat();
        }
        void ShowKeyDialog()
        {
            chatList.Children.Clear();
            chatList.Children.Add(Hint(S.AiProvider == "groq" ? "Ключ Groq: console.groq.com → API Keys." : S.AiProvider == "openrouter" ? "Ключ OpenRouter: openrouter.ai → Keys." : "Ключ Gemini: aistudio.google.com → Get API key → Create API key. Модель можно не трогать."));
            var prov = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            prov.Children.Add(TextBtn("Gemini", () => { S.AiProvider = "gemini"; S.AiModel = ""; S.Save(); ShowKeyDialog(); }, S.AiProvider != "openrouter" && S.AiProvider != "groq"));
            prov.Children.Add(TextBtn("Groq", () => { S.AiProvider = "groq"; S.AiModel = ""; S.Save(); ShowKeyDialog(); }, S.AiProvider == "groq"));
            prov.Children.Add(TextBtn("OpenRouter", () => { S.AiProvider = "openrouter"; S.AiModel = ""; S.Save(); ShowKeyDialog(); }, S.AiProvider == "openrouter"));
            chatList.Children.Add(prov);
            var key = MakeBox(ph: "Вставь ключ сюда"); key.ToolTip = "Ключ"; chatList.Children.Add(key);
            var model = MakeBox(ph: "Модель"); model.Text = AiProvider().model; model.Margin = new Thickness(0, 6, 0, 0); model.ToolTip = "Модель"; chatList.Children.Add(model);
            var ok = TextBtn("Сохранить", () => { if (key.Text.Trim().Length > 0) AiKey = key.Text.Trim(); S.AiModel = model.Text.Trim(); S.Save(); Keyboard.ClearFocus(); editing = false; Toast("Сохранено"); RenderChat(); }, true);
            ok.Margin = new Thickness(0, 8, 0, 0); ok.HorizontalAlignment = HorizontalAlignment.Left; chatList.Children.Add(ok);
            if (opened) Resize(true);
        }

        // ================= monitor =================
        UniformGrid monGrid;
        FrameworkElement BuildMonitor()
        {
            var p = new StackPanel();
            monGrid = new UniformGrid { Columns = 2 }; p.Children.Add(monGrid);
            var gm = new CheckBox { IsChecked = S.GameStats, VerticalAlignment = VerticalAlignment.Center };
            gm.Click += (s, e) => { S.GameStats = gm.IsChecked == true; S.Save(); };
            var d = new DockPanel { Margin = new Thickness(0, 8, 0, 0) }; DockPanel.SetDock(gm, Dock.Right); d.Children.Add(gm);
            d.Children.Add(T("Мониторинг в игре (таблетка показывает нагрузку)", 12, FontWeights.SemiBold)); p.Children.Add(d);
            return p;
        }
        void RenderMonitor()
        {
            if (monGrid == null || tab != "monitor" || !opened) return;
            monGrid.Children.Clear();
            void Card2(string glyph, string name, string value, double? frac, Color col)
            {
                var sp = new StackPanel();
                var h = new StackPanel { Orientation = Orientation.Horizontal };
                var g = Glyph(glyph, 13); g.Foreground = new SolidColorBrush(col); h.Children.Add(g);
                var n = T(name, 11, FontWeights.SemiBold, Dim); n.Margin = new Thickness(7, 0, 0, 0); h.Children.Add(n);
                sp.Children.Add(h);
                var v = T(value, 18, FontWeights.SemiBold); v.Margin = new Thickness(0, 4, 0, 4); sp.Children.Add(v);
                var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) };
                var fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(col), HorizontalAlignment = HorizontalAlignment.Left };
                track.Child = fill; track.SizeChanged += (s, e) => fill.Width = track.ActualWidth * Math.Clamp(frac ?? 0, 0, 1);
                if (frac.HasValue) sp.Children.Add(track);
                var c = Card(sp); c.Margin = new Thickness(0, 0, 6, 6); monGrid.Children.Add(c);
            }
            Card2("", "Процессор", Math.Round(sys.Cpu) + "%", sys.Cpu / 100, Color.FromRgb(124, 108, 255));
            Card2("", "Память", sys.RamUsedGb.ToString("0.0") + " ГБ  ·  " + Math.Round(sys.RamPct) + "%", sys.RamPct / 100, Color.FromRgb(255, 170, 60));
            var g = Gpu.Read();
            Card2("", "Видеокарта", g.HasValue ? $"{g.Value.load}%  ·  {g.Value.temp}°C" : "нет данных", g.HasValue ? g.Value.load / 100.0 : null, Color.FromRgb(255, 92, 120));
            try
            {
                var drv = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                double used = 1 - (double)drv.AvailableFreeSpace / drv.TotalSize;
                Card2("", "Диск " + drv.Name.TrimEnd('\\'), MB(drv.TotalSize - drv.AvailableFreeSpace) + " из " + MB(drv.TotalSize), used, Color.FromRgb(52, 199, 89));
            }
            catch { }
            Card2("", "Приём", SysInfo.Speed(sys.Down), null, Color.FromRgb(125, 211, 252));
            Card2("", "Отправка", SysInfo.Speed(sys.Up), null, Color.FromRgb(167, 139, 250));
        }

        // ================= rich notes =================
        RichTextBox notesRtb; TextBlock notesCount; DispatcherTimer rtbSave;
        string NotesPlain() => notesRtb != null ? new TextRange(notesRtb.Document.ContentStart, notesRtb.Document.ContentEnd).Text : notesBox?.Text ?? "";
        FrameworkElement BuildRichNotes()
        {
            var p = new StackPanel();
            var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            Border Fmt(string label, Action a, string tip, FontWeight? w = null, bool italic = false, TextDecorationCollection deco = null)
            {
                var t = T(label, 13, w ?? FontWeights.SemiBold); if (italic) t.FontStyle = FontStyles.Italic; if (deco != null) t.TextDecorations = deco;
                var b = Btn(t, () => { a(); notesRtb.Focus(); }, tip, 0, 7, new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)));
                b.Width = 30; b.Height = 28; t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; b.Margin = new Thickness(0, 0, 4, 0);
                bar.Children.Add(b); return b;
            }
            Fmt("Ж", () => EditingCommands.ToggleBold.Execute(null, notesRtb), "Жирный (Ctrl+B)", FontWeights.Bold);
            Fmt("К", () => EditingCommands.ToggleItalic.Execute(null, notesRtb), "Курсив (Ctrl+I)", null, true);
            Fmt("Ч", () => EditingCommands.ToggleUnderline.Execute(null, notesRtb), "Подчёркнутый (Ctrl+U)", null, false, TextDecorations.Underline);
            Fmt("З", ToggleStrike, "Зачёркнутый", null, false, TextDecorations.Strikethrough);
            Fmt("•", () => EditingCommands.ToggleBullets.Execute(null, notesRtb), "Список");
            Fmt("1.", () => EditingCommands.ToggleNumbering.Execute(null, notesRtb), "Нумерованный список");
            Fmt("↶", () => notesRtb.Undo(), "Отменить (Ctrl+Z)");
            Fmt("↷", () => notesRtb.Redo(), "Вернуть (Ctrl+Y)");
            Fmt("✕", () => { var sel = notesRtb.Selection; sel.ClearAllProperties(); }, "Убрать оформление");
            p.Children.Add(bar);
            notesRtb = new RichTextBox
            {
                Height = 230, Padding = new Thickness(10, 8, 10, 8), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, AcceptsTab = true
            };
            StyleBox(notesRtb); notesRtb.FontSize = 14;
            notesRtb.Document.PagePadding = new Thickness(0); notesRtb.Document.FontFamily = FontFamily;
            LoadRichNotes();
            notesRtb.PreviewMouseLeftButtonDown += (s, e) => { if (!IsActive) Activate(); };
            notesRtb.GotKeyboardFocus += (s, e) => editing = true;
            notesRtb.LostKeyboardFocus += (s, e) => editing = false;
            rtbSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            rtbSave.Tick += (s, e) => { rtbSave.Stop(); SaveRichNotes(); };
            notesRtb.TextChanged += (s, e) => { rtbSave.Stop(); rtbSave.Start(); UpdateNotesCount(); };
            p.Children.Add(notesRtb);
            var bottom = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var acts = new StackPanel { Orientation = Orientation.Horizontal };
            acts.Children.Add(TextBtn("Копировать", () => { try { ignoreClip = true; Clipboard.SetText(NotesPlain().Trim()); Toast("Скопировано"); } catch { } }));
            acts.Children.Add(TextBtn("Очистить", () => { notesRtb.Document.Blocks.Clear(); SaveRichNotes(); }));
            DockPanel.SetDock(acts, Dock.Right); bottom.Children.Add(acts);
            notesCount = T("", 11, null, Dim); notesCount.VerticalAlignment = VerticalAlignment.Center; bottom.Children.Add(notesCount);
            p.Children.Add(bottom);
            UpdateNotesCount();
            return p;
        }
        void ToggleStrike()
        {
            var sel = notesRtb.Selection;
            var cur = sel.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
            bool has = cur != null && cur.Any(d => d.Location == TextDecorationLocation.Strikethrough);
            sel.ApplyPropertyValue(Inline.TextDecorationsProperty, has ? new TextDecorationCollection() : TextDecorations.Strikethrough);
        }
        void UpdateNotesCount()
        {
            var t = NotesPlain();
            int words = t.Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length;
            notesCount.Text = $"Слов: {words}  ·  Символов: {t.Replace("\r", "").Replace("\n", "").Length}";
        }
        string RtfPath => Path.Combine(Log.Dir, "notes.rtf");
        void LoadRichNotes()
        {
            try
            {
                var range = new TextRange(notesRtb.Document.ContentStart, notesRtb.Document.ContentEnd);
                if (File.Exists(RtfPath)) { using var fs = File.OpenRead(RtfPath); range.Load(fs, DataFormats.Rtf); }
                else { var txt = Path.Combine(Log.Dir, "notes.txt"); if (File.Exists(txt)) range.Text = File.ReadAllText(txt); }
                range.ApplyPropertyValue(TextElement.ForegroundProperty, Ink);
            }
            catch (Exception e) { Log.Write("notes load " + e.Message); }
        }
        void SaveRichNotes()
        {
            try { Directory.CreateDirectory(Log.Dir); using var fs = File.Create(RtfPath); new TextRange(notesRtb.Document.ContentStart, notesRtb.Document.ContentEnd).Save(fs, DataFormats.Rtf); }
            catch (Exception e) { Log.Write("notes save " + e.Message); }
        }

        // ================= detailed weather (in «День») =================
        StackPanel wxNow;
        async Task LoadWeatherDetails()
        {
            if (wxNow == null) return;
            var url = string.Format(CultureInfo.InvariantCulture, "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&current=temperature_2m,apparent_temperature,relative_humidity_2m,pressure_msl,wind_speed_10m,wind_direction_10m,uv_index,weather_code,is_day&daily=sunrise,sunset,uv_index_max&hourly=temperature_2m,weather_code&forecast_days=2&timezone=auto&wind_speed_unit=ms", S.Lat, S.Lon);
            using var d = await Net.GetJson(url);
            wxNow.Children.Clear();
            try
            {
                var c = d.RootElement.GetProperty("current"); var dl = d.RootElement.GetProperty("daily");
                var (ic, ds) = Wmo(c.GetProperty("weather_code").GetInt32(), c.GetProperty("is_day").GetInt32() == 1);
                int temp = (int)Math.Round(c.GetProperty("temperature_2m").GetDouble()), feels = (int)Math.Round(c.GetProperty("apparent_temperature").GetDouble());
                double dir = c.GetProperty("wind_direction_10m").GetDouble();
                string[] dirs = { "С", "СВ", "В", "ЮВ", "Ю", "ЮЗ", "З", "СЗ" };
                var top = new DockPanel();
                var big = new StackPanel { Orientation = Orientation.Horizontal };
                var i1 = T(ic, 36); i1.FontFamily = new FontFamily("Segoe UI Symbol"); big.Children.Add(i1);
                var tcol = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
                tcol.Children.Add(T((temp > 0 ? "+" : "") + temp + "°", 30, FontWeights.Light));
                tcol.Children.Add(T($"{ds} · ощущается {(feels > 0 ? "+" : "")}{feels}°  ·  {S.City}", 11, null, Dim));
                big.Children.Add(tcol); top.Children.Add(big);
                var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 8, 0, 0) };
                void Cell(string k, string v) { var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 6) }; sp.Children.Add(T(k, 10, FontWeights.SemiBold, Dim)); sp.Children.Add(T(v, 13, FontWeights.SemiBold)); grid.Children.Add(sp); }
                Cell("Ветер", Math.Round(c.GetProperty("wind_speed_10m").GetDouble()) + " м/с, " + dirs[(int)Math.Round(dir / 45) % 8]);
                Cell("Влажность", c.GetProperty("relative_humidity_2m").GetInt32() + "%");
                Cell("Давление", Math.Round(c.GetProperty("pressure_msl").GetDouble() * .750062) + " мм");
                double uv = c.GetProperty("uv_index").GetDouble();
                Cell("Ультрафиолет", Math.Round(uv) + (uv >= 6 ? " · высокий" : uv >= 3 ? " · средний" : " · низкий"));
                Cell("Восход", DateTime.Parse(dl.GetProperty("sunrise")[0].GetString(), CultureInfo.InvariantCulture).ToString("HH:mm"));
                Cell("Закат", DateTime.Parse(dl.GetProperty("sunset")[0].GetString(), CultureInfo.InvariantCulture).ToString("HH:mm"));
                var hourly = new UniformGrid { Columns = 8, Margin = new Thickness(0, 4, 0, 0) };
                var hr = d.RootElement.GetProperty("hourly"); var ht = hr.GetProperty("time").EnumerateArray().Select(x => DateTime.Parse(x.GetString(), CultureInfo.InvariantCulture)).ToList();
                int st = Math.Max(0, ht.FindIndex(x => x >= DateTime.Now.AddMinutes(-30)));
                for (int i = st; i < ht.Count && i < st + 16; i += 2)
                {
                    var sp = new StackPanel();
                    var h1 = T(ht[i].ToString("HH:mm"), 10, null, Dim); h1.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(h1);
                    var hi = T(Wmo(hr.GetProperty("weather_code")[i].GetInt32(), ht[i].Hour is > 6 and < 20).Item1, 16); hi.FontFamily = new FontFamily("Segoe UI Symbol"); hi.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(hi);
                    var h2 = T(Math.Round(hr.GetProperty("temperature_2m")[i].GetDouble()) + "°", 12, FontWeights.SemiBold); h2.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(h2);
                    hourly.Children.Add(sp);
                }
                var all = new StackPanel(); all.Children.Add(top); all.Children.Add(grid); all.Children.Add(hourly);
                wxNow.Children.Add(Card(all));
            }
            catch { wxNow.Children.Add(Hint("Нет связи с сервером погоды.")); }
        }

        // ================= look: fonts, rim, shadow, opening style =================
        static string FontsDir => Path.Combine(Log.Dir, "Fonts");
        List<FontFamily> FontChoices()
        {
            var list = new List<FontFamily>();
            foreach (var n in new[] { "Segoe UI Variable Text", "Segoe UI", "Bahnschrift", "Calibri", "Arial", "Verdana", "Georgia", "Consolas", "Comic Sans MS" })
                if (Fonts.SystemFontFamilies.Any(f => f.Source == n)) list.Add(new FontFamily(n));
            try { Directory.CreateDirectory(FontsDir); list.AddRange(Fonts.GetFontFamilies(new Uri(FontsDir + "\\"))); } catch { }
            return list;
        }
        void ApplyFont()
        {
            if (string.IsNullOrEmpty(S.Font)) { FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); return; }
            var f = FontChoices().FirstOrDefault(x => x.Source == S.Font || x.ToString() == S.Font);
            FontFamily = f ?? new FontFamily("Segoe UI Variable Text, Segoe UI");
        }
        void ApplyRim()
        {
            if (glowWasOn) return;
            if (S.Rim)
            {
                var br = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                br.GradientStops.Add(new GradientStop(Color.FromArgb(120, 255, 255, 255), 0)); br.GradientStops.Add(new GradientStop(Color.FromArgb(20, 255, 255, 255), .5)); br.GradientStops.Add(new GradientStop(Color.FromArgb(50, 255, 255, 255), 1));
                isl.BorderBrush = br;
            }
            else isl.BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
            isl.BorderThickness = new Thickness(Math.Clamp(S.BorderW, 0, 4));
            if (isl.Effect is System.Windows.Media.Effects.DropShadowEffect fx) fx.Opacity = S.Shadow ? .45 : 0;
        }
        (IEasingFunction ease, int ms) OpenStyle() => S.Expand switch
        {
            "spring" => (new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 5 }, 650),
            "drop" => (new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .7 }, 460),
            "fast" => (new QuadraticEase { EasingMode = EasingMode.EaseOut }, 170),
            _ => (new CubicEase { EasingMode = EasingMode.EaseOut }, 380),
        };

        // ================= detach and drag anywhere =================
        void SetupDetach()
        {
            isl.MouseLeftButtonDown += (s, e) =>
            {
                if (!S.Detached || opened) return;
                hoverTimer?.Stop();
                try { DragMove(); } catch { }
                S.DetX = Left; S.DetY = Top; S.Save();
            };
        }
        void ToggleDetach()
        {
            S.Detached = !S.Detached;
            if (S.Detached) { S.DetX = Left; S.DetY = Top + 80; Toast("Остров откреплён: зажми его мышкой и перетащи"); }
            else Toast("Остров вернулся наверх");
            S.Save(); PlaceIsland();
        }

        // ================= idle eyes that follow the cursor =================
        Canvas eyes; Ellipse pupilL, pupilR; ScaleTransform blink; DateTime nextBlink = DateTime.Now.AddSeconds(3);
        UIElement MakeEyes()
        {
            eyes = new Canvas { Width = 34, Height = 14, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(.5, .5) };
            blink = new ScaleTransform(1, 1); eyes.RenderTransform = blink;
            for (int i = 0; i < 2; i++)
            {
                var e = new Ellipse { Width = 13, Height = 13, Fill = Brushes.White }; Canvas.SetLeft(e, i * 18); eyes.Children.Add(e);
            }
            pupilL = new Ellipse { Width = 6, Height = 6, Fill = Brushes.Black }; pupilR = new Ellipse { Width = 6, Height = 6, Fill = Brushes.Black };
            eyes.Children.Add(pupilL); eyes.Children.Add(pupilR);
            return eyes;
        }
        void UpdateEyes()
        {
            if (eyes == null || miniMode != "time" || opened || !eyes.IsVisible) return;
            GetCursorPos(out var cp);
            var src = PresentationSource.FromVisual(eyes); if (src == null) return;
            var center = eyes.PointToScreen(new Point(17, 7));
            double dx = cp.X - center.X, dy = cp.Y - center.Y, len = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            double ox = dx / len * Math.Min(3.2, len / 40), oy = dy / len * Math.Min(3.2, len / 40);
            Canvas.SetLeft(pupilL, 3.5 + ox); Canvas.SetTop(pupilL, 3.5 + oy);
            Canvas.SetLeft(pupilR, 21.5 + ox); Canvas.SetTop(pupilR, 3.5 + oy);
            if (DateTime.Now > nextBlink)
            {
                nextBlink = DateTime.Now.AddSeconds(2.5 + new Random().NextDouble() * 4);
                blink.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, .1, TimeSpan.FromMilliseconds(90)) { AutoReverse = true });
            }
        }

        // ================= edge dancing to the beat =================
        Canvas beatCanvas; Polyline beatLine;
        void SetupBeatEdge()
        {
            if (Content is not Grid root) return;
            beatCanvas = new Canvas { IsHitTestVisible = false };
            beatLine = new Polyline { StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 1.5 } };
            beatCanvas.Children.Add(beatLine);
            root.Children.Add(beatCanvas);
        }
        // Wave that runs around the whole outline of the island (all four sides and the rounded corners)
        void UpdateBeatEdge()
        {
            if (beatLine == null) return;
            bool on = S.BeatEdge && media.State.Has && media.State.Playing && Visibility == Visibility.Visible && isl.ActualWidth > 0;
            if (!on) { if (beatLine.Points.Count > 0) beatLine.Points = new PointCollection(); return; }
            GeneralTransform gt;
            try { gt = isl.TransformToAncestor((Visual)beatCanvas.Parent); } catch { return; }
            double w = isl.ActualWidth, h = isl.ActualHeight;
            double r = Math.Min(isl.CornerRadius.TopLeft, Math.Min(w, h) / 2);
            // walk the rounded rectangle: point + outward normal
            var path = new List<(Point p, Vector n)>();
            void Edge(Point a, Point b, Vector n) { double len = (b - a).Length; int k = Math.Max(1, (int)(len / 4)); for (int i = 0; i < k; i++) path.Add((a + (b - a) * (i / (double)k), n)); }
            void Arc(Point c, double a0, double a1) { int k = Math.Max(4, (int)(r * Math.Abs(a1 - a0) / 4)); for (int i = 0; i < k; i++) { double a = a0 + (a1 - a0) * i / k; var n = new Vector(Math.Cos(a), Math.Sin(a)); path.Add((c + n * r, n)); } }
            Edge(new Point(r, 0), new Point(w - r, 0), new Vector(0, -1));
            Arc(new Point(w - r, r), -Math.PI / 2, 0);
            Edge(new Point(w, r), new Point(w, h - r), new Vector(1, 0));
            Arc(new Point(w - r, h - r), 0, Math.PI / 2);
            Edge(new Point(w - r, h), new Point(r, h), new Vector(0, 1));
            Arc(new Point(r, h - r), Math.PI / 2, Math.PI);
            Edge(new Point(0, h - r), new Point(0, r), new Vector(-1, 0));
            Arc(new Point(r, r), Math.PI, Math.PI * 1.5);
            if (path.Count < 8) return;

            var c = media.State.Tint ?? Accent;
            var col = Color.FromRgb((byte)Math.Min(255, c.R * 1.5 + 40), (byte)Math.Min(255, c.G * 1.5 + 40), (byte)Math.Min(255, c.B * 1.5 + 40));
            double pk = Math.Min(1, curPeak * 1.6);
            beatLine.Stroke = new SolidColorBrush(Color.FromArgb((byte)(110 + pk * 145), col.R, col.G, col.B));
            beatLine.StrokeThickness = 1.8 + pk * 1.4;
            double t = Environment.TickCount64 / 1000.0, amp = .8 + pk * 5.5;
            int n = path.Count; double waves = Math.Max(6, Math.Round((2 * (w + h)) / 34));
            var pts = new PointCollection(n + 1);
            for (int i = 0; i <= n; i++)
            {
                var (p, nr) = path[i % n];
                double u = (double)(i % n) / n;
                double off = 3.5 + Math.Sin(u * Math.PI * 2 * waves - t * 7) * amp * (.65 + .35 * Math.Sin(u * Math.PI * 2 * 2 + t * 1.3));
                pts.Add(gt.Transform(p + nr * off));
            }
            beatLine.Points = pts;
        }

        // ================= start =================
        void Start7()
        {
            calOwn = Store.Load("events.json", new List<CalEvent>());
            calUrls = Store.Load("calendars.json", new List<string>());
            InitDownloads(); SetupDetach(); SetupBeatEdge(); ApplyFont(); ApplyRim();
            RenderCalendarMonth(); RenderIcsList(); _ = LoadIcs(); _ = LoadWeatherDetails();
            var t1 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            t1.Tick += (s, e) => CheckLocks(); t1.Start();
            var t2 = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            int n = 0;
            t2.Tick += (s, e) => { CheckDownloads(); CalendarTick(); if (++n % 2 == 0) RenderMonitor(); };
            t2.Start();
            var t3 = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
            t3.Tick += async (s, e) => { await LoadIcs(); await LoadWeatherDetails(); };
            t3.Start();
            isl.MouseLeftButtonUp += (s, e) => { if (bannerOn && bannerAction != null) { var a = bannerAction; bannerAction = null; HideBanner(); a(); } };
        }
    }
}
