using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace NebulaIsland
{
    // Claude plan limits (5-hour and weekly). Claude Code passes them to its status line command as
    // rate_limits.five_hour / rate_limits.seven_day; a tiny script saves that JSON for the island to read.
    public partial class IslandWindow
    {
        static string UsageFile => Path.Combine(Log.Dir, "claude-usage.json");
        static string StatusScript => Path.Combine(Log.Dir, "claude-status.ps1");
        static string ClaudeSettings => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

        class Window5 { public double Pct; public DateTime Resets; public bool Has; }
        Window5 cu5 = new(), cu7 = new(); DateTime cuUpdated = DateTime.MinValue; string cuModel = "";

        void ReadClaudeUsage()
        {
            try
            {
                if (!File.Exists(UsageFile)) { cu5.Has = cu7.Has = false; return; }
                var fi = new FileInfo(UsageFile);
                if (fi.LastWriteTime == cuUpdated) return;
                cuUpdated = fi.LastWriteTime;
                using var d = JsonDocument.Parse(File.ReadAllText(UsageFile));
                var root = d.RootElement;
                cuModel = root.TryGetProperty("model", out var m) && m.TryGetProperty("display_name", out var dn) ? dn.GetString() ?? "" : "";
                Window5 Read(string name)
                {
                    var w = new Window5();
                    if (root.TryGetProperty("rate_limits", out var rl) && rl.ValueKind == JsonValueKind.Object && rl.TryGetProperty(name, out var x) && x.ValueKind == JsonValueKind.Object)
                    {
                        if (x.TryGetProperty("used_percentage", out var p) && p.ValueKind == JsonValueKind.Number) { w.Pct = p.GetDouble(); w.Has = true; }
                        if (x.TryGetProperty("resets_at", out var r) && r.ValueKind == JsonValueKind.Number) w.Resets = DateTimeOffset.FromUnixTimeSeconds(r.GetInt64()).LocalDateTime;
                    }
                    return w;
                }
                cu5 = Read("five_hour"); cu7 = Read("seven_day");
            }
            catch (Exception e) { Log.Write("claude usage " + e.Message); }
        }
        // after a window resets, the saved percentage is stale: show it as reset
        static double Now(Window5 w) => w.Has && w.Resets != default && DateTime.Now >= w.Resets ? 0 : w.Pct;
        static string ResetText(DateTime t)
        {
            if (t == default) return "";
            var d = t - DateTime.Now; if (d <= TimeSpan.Zero) return "сброшен";
            return d.TotalDays >= 1 ? $"через {(int)d.TotalDays} д {d.Hours} ч" : d.TotalHours >= 1 ? $"через {(int)d.TotalHours} ч {d.Minutes} мин" : $"через {d.Minutes} мин";
        }
        static Color LimitColor(double p) => p >= 80 ? Color.FromRgb(255, 92, 80) : p >= 50 ? Color.FromRgb(255, 170, 60) : Color.FromRgb(52, 199, 89);

        // ---------- small island next to the main one ----------
        Border claudePill; Border cuBar5, cuBar7; TextBlock cuT5, cuT7, cuNoData; FrameworkElement[] cuBarsOnly = new FrameworkElement[0]; StackPanel cuCompact, cuDetails; bool cuExpanded;
        TextBlock cuD5, cuD7, cuDNote; Border cuBig5, cuBig7;
        void SetupClaudePill()
        {
            if (Content is not Grid root) return;
            FrameworkElement Bar(string label, out Border fill, out TextBlock pct)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new TextBlock { Text = label, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
                var track = new Border { Width = 34, Height = 5, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center };
                fill = new Border { Height = 5, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
                track.Child = fill; sp.Children.Add(track);
                pct = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ink, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, MinWidth = 26 };
                sp.Children.Add(pct);
                return sp;
            }
            TextBlock Star() => new TextBlock { Text = "✳", FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(230, 135, 90)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
            cuCompact = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Height = MiniH };
            cuCompact.Children.Add(Star());
            var b5 = Bar("5ч", out cuBar5, out cuT5); cuCompact.Children.Add(b5);
            var gap = Bar("Нед", out cuBar7, out cuT7); gap.Margin = new Thickness(8, 0, 0, 0); cuCompact.Children.Add(gap);
            cuNoData = new TextBlock { Text = "Claude · подключить", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center };
            cuCompact.Children.Add(cuNoData);
            cuBarsOnly = new FrameworkElement[] { b5, gap };

            // expanded view: big bars, what is left, when it resets
            FrameworkElement Block(string name, out TextBlock info, out Border fill)
            {
                var sp = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
                sp.Children.Add(new TextBlock { Text = name, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Dim });
                var track = new Border { Width = 220, Height = 7, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), Margin = new Thickness(0, 4, 0, 3), HorizontalAlignment = HorizontalAlignment.Left };
                fill = new Border { Height = 7, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
                track.Child = fill; sp.Children.Add(track);
                info = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink };
                sp.Children.Add(info);
                return sp;
            }
            cuDetails = new StackPanel { Margin = new Thickness(0, 8, 0, 10), Visibility = Visibility.Collapsed };
            var title = new StackPanel { Orientation = Orientation.Horizontal }; title.Children.Add(Star()); title.Children.Add(new TextBlock { Text = "Лимиты Claude", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center });
            cuDetails.Children.Add(title);
            cuDetails.Children.Add(Block("5-часовой лимит", out cuD5, out cuBig5));
            cuDetails.Children.Add(Block("Недельный лимит", out cuD7, out cuBig7));
            cuDNote = new TextBlock { FontSize = 10, Foreground = Dim, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 220 };
            cuDetails.Children.Add(cuDNote);

            var body = new Grid(); body.Children.Add(cuCompact); body.Children.Add(cuDetails);
            claudePill = new Border
            {
                Child = body, MinHeight = MiniH, Padding = new Thickness(11, 0, 11, 0), CornerRadius = new CornerRadius(MiniH / 2), Background = Brushes.Black,
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = .4 }
            };
            claudePill.MouseEnter += (s, e) => { if (cu5.Has || cu7.Has) SetClaudeExpanded(true); };
            claudePill.MouseLeftButtonUp += (s, e) => { if (cu5.Has || cu7.Has) return; e.Handled = true; setSub = "claude"; pinned = true; UpdatePin(); Open(); SetTab("settings"); RebuildSettings(); };
            claudePill.MouseLeave += (s, e) => SetClaudeExpanded(false);
            claudePill.MouseRightButtonUp += (s, e) => { e.Handled = true; setSub = "claude"; pinned = true; UpdatePin(); Open(); SetTab("settings"); RebuildSettings(); };
            root.Children.Add(claudePill);
        }
        void SetClaudeExpanded(bool on)
        {
            if (claudePill == null || cuExpanded == on) return;
            cuExpanded = on;
            cuCompact.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            cuDetails.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            claudePill.CornerRadius = new CornerRadius(on ? 18 : MiniH / 2);
            claudePill.Padding = new Thickness(on ? 14 : 11, 0, on ? 14 : 11, 0);
            if (on && S.Animations)
            {
                var sc = new ScaleTransform(.92, .92); claudePill.RenderTransformOrigin = new Point(0, 0); claudePill.RenderTransform = sc;
                var ease = new System.Windows.Media.Animation.BackEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut, Amplitude = .4 };
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(.92, 1, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
                sc.BeginAnimation(ScaleTransform.ScaleYProperty, new System.Windows.Media.Animation.DoubleAnimation(.92, 1, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
            }
            RenderClaudePill();
        }
        void RenderClaudePill()
        {
            if (claudePill == null) return;
            ReadClaudeUsage();
            CheckClaudeAlerts();
            bool show = S.ClaudePill && Visibility == Visibility.Visible;
            claudePill.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            bool has = cu5.Has || cu7.Has;
            cuNoData.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            foreach (var el in cuBarsOnly) el.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            claudePill.Cursor = has ? null : Cursors.Hand;
            claudePill.ToolTip = has ? null : "Нажми, чтобы подключить лимиты Claude";
            void Paint(Window5 w, Border fill, TextBlock t, Border big, TextBlock info)
            {
                double p = Math.Clamp(Now(w), 0, 100); var col = new SolidColorBrush(LimitColor(p));
                fill.Width = 34 * p / 100; fill.Background = col;
                t.Text = w.Has ? Math.Round(p) + "%" : "—";
                big.Width = 220 * p / 100; big.Background = col;
                info.Text = !w.Has ? "нет данных" : $"{Math.Round(p)}% · осталось {Math.Round(100 - p)}%" + (w.Resets != default ? " · сброс " + ResetText(w.Resets) : "");
            }
            Paint(cu5, cuBar5, cuT5, cuBig5, cuD5); Paint(cu7, cuBar7, cuT7, cuBig7, cuD7);
            var ago = DateTime.Now - cuUpdated;
            cuDNote.Text = $"Обновлено {(ago.TotalMinutes < 1 ? "только что" : (int)ago.TotalMinutes + " мин назад")}, когда последний раз отвечал Claude Code. Правый клик — настройки.";
        }

        void PlaceClaudePill()
        {
            if (claudePill == null) return;
            bool want = S.ClaudePill && Visibility == Visibility.Visible;
            var v = want ? Visibility.Visible : Visibility.Collapsed;
            if (claudePill.Visibility != v) claudePill.Visibility = v;
            if (!want) return;
            try
            {
                var parent = (UIElement)claudePill.Parent;
                Point p;
                if (S.Position == "right") { p = isl.TranslatePoint(new Point(-8, 0), parent); p.X -= claudePill.ActualWidth; }
                else p = isl.TranslatePoint(new Point(isl.ActualWidth + 8, 0), parent);
                double bob = S.Animations ? Math.Sin(Environment.TickCount64 / 1000.0 * 1.6) * 2.2 : 0;
                claudePill.Margin = new Thickness(Math.Max(0, p.X), p.Y + bob, 0, 0);
                claudePill.BorderBrush = isl.BorderBrush; claudePill.BorderThickness = isl.BorderThickness;
                claudePill.LayoutTransform = isl.LayoutTransform;
            }
            catch { }
        }

        // ---------- alerts: 50 / 75 / 90 / 100 % and «лимит сброшен» ----------
        static readonly int[] Steps = { 50, 75, 90, 100 };
        System.Collections.Generic.Dictionary<string, int> cuAlerted;
        void CheckClaudeAlerts()
        {
            if (!S.ClaudeAlerts) return;
            cuAlerted ??= Store.Load("claude-alerts.json", new System.Collections.Generic.Dictionary<string, int>());
            bool changed = false;
            void One(string name, string title, Window5 w)
            {
                if (!w.Has) return;
                string key = name + "|" + (w.Resets == default ? "" : w.Resets.ToString("yyyyMMddHHmm"));
                cuAlerted.TryGetValue(key, out var done);
                bool reset = w.Resets != default && DateTime.Now >= w.Resets;
                if (reset)
                {
                    if (done > 0 && done != -1)
                    {
                        cuAlerted[key] = -1; changed = true;
                        ShowBanner("\uE72C", title + " сброшен", "Можно снова пользоваться Claude в полную силу", null, Color.FromRgb(52, 199, 89), 6);
                        try { tray?.ShowBalloonTip(6000, "Лимит Claude", title + " сброшен", System.Windows.Forms.ToolTipIcon.Info); } catch { }
                    }
                    return;
                }
                int hit = Steps.Where(st => w.Pct >= st).DefaultIfEmpty(0).Max();
                if (hit > done && hit > 0)
                {
                    cuAlerted[key] = hit; changed = true;
                    double left = Math.Max(0, 100 - w.Pct);
                    string head = hit >= 100 ? title + " закончился" : $"{title}: {Math.Round(w.Pct)}%";
                    string sub = (hit >= 100 ? "Сброс " : $"Осталось {Math.Round(left)}% · сброс ") + ResetText(w.Resets) + (w.Resets != default ? $" ({w.Resets:HH:mm})" : "");
                    var col = LimitColor(w.Pct);
                    ShowBanner(hit >= 90 ? "\uE7BA" : "\uE9D2", head, sub, w.Pct / 100, col, hit >= 90 ? 8 : 5, Math.Round(w.Pct) + "%");
                    if (hit >= 90) { try { tray?.ShowBalloonTip(7000, "Лимит Claude", head + ". " + sub, System.Windows.Forms.ToolTipIcon.Warning); } catch { } }
                }
            }
            One("5h", "5-часовой лимит", cu5);
            One("7d", "Недельный лимит", cu7);
            if (changed)
            {
                foreach (var k in cuAlerted.Keys.ToList()) if (cuAlerted.Count > 40) cuAlerted.Remove(k);
                Store.Save("claude-alerts.json", cuAlerted);
            }
        }
        // ---------- connect to Claude Code ----------
        const string ScriptText =
"$ErrorActionPreference = 'SilentlyContinue'\r\n" +
"$raw = [Console]::In.ReadToEnd()\r\n" +
"$dir = Join-Path $env:APPDATA 'NebulaIsland'\r\n" +
"New-Item -ItemType Directory -Force -Path $dir | Out-Null\r\n" +
"[IO.File]::WriteAllText((Join-Path $dir 'claude-usage.json'), $raw, [Text.UTF8Encoding]::new($false))\r\n" +
"$j = $raw | ConvertFrom-Json\r\n" +
"$out = '[' + $j.model.display_name + ']'\r\n" +
"if ($j.rate_limits.five_hour) { $out += ' 5h: ' + [math]::Round($j.rate_limits.five_hour.used_percentage) + '%' }\r\n" +
"if ($j.rate_limits.seven_day) { $out += '  week: ' + [math]::Round($j.rate_limits.seven_day.used_percentage) + '%' }\r\n" +
"Write-Output $out\r\n";
        static string OurCommand => $"powershell -NoProfile -ExecutionPolicy Bypass -File \"{StatusScript}\"";

        (bool connected, bool foreign) ClaudeState()
        {
            try
            {
                if (!File.Exists(ClaudeSettings)) return (false, false);
                var node = JsonNode.Parse(File.ReadAllText(ClaudeSettings)) as JsonObject;
                var cmd = node?["statusLine"]?["command"]?.GetValue<string>();
                if (cmd == null) return (false, false);
                return cmd.Contains("claude-status.ps1") ? (true, false) : (false, true);
            }
            catch { return (false, false); }
        }
        string ConnectClaude()
        {
            try
            {
                Directory.CreateDirectory(Log.Dir);
                File.WriteAllText(StatusScript, ScriptText, new UTF8Encoding(true));
                Directory.CreateDirectory(Path.GetDirectoryName(ClaudeSettings));
                JsonObject node = new JsonObject();
                if (File.Exists(ClaudeSettings))
                {
                    var text = File.ReadAllText(ClaudeSettings);
                    File.Copy(ClaudeSettings, ClaudeSettings + ".before-nebula.bak", true);
                    if (text.Trim().Length > 0) node = JsonNode.Parse(text) as JsonObject ?? new JsonObject();
                }
                var cmd = node["statusLine"]?["command"]?.GetValue<string>();
                if (cmd != null && !cmd.Contains("claude-status.ps1"))
                    return "У тебя в Claude Code уже настроена своя строка состояния. Я не стал её менять. Напиши мне, и я объединю её с островом.";
                node["statusLine"] = new JsonObject { ["type"] = "command", ["command"] = OurCommand };
                File.WriteAllText(ClaudeSettings, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                return null;
            }
            catch (Exception e) { Log.Write("claude connect " + e); return "Не получилось записать настройки Claude Code: " + e.Message; }
        }
        string DisconnectClaude()
        {
            try
            {
                if (!File.Exists(ClaudeSettings)) return null;
                var node = JsonNode.Parse(File.ReadAllText(ClaudeSettings)) as JsonObject;
                var cmd = node?["statusLine"]?["command"]?.GetValue<string>();
                if (node == null || cmd == null || !cmd.Contains("claude-status.ps1")) return null;
                node.Remove("statusLine");
                File.WriteAllText(ClaudeSettings, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                return null;
            }
            catch (Exception e) { return "Не получилось: " + e.Message; }
        }

        void BuildClaudePage(StackPanel body)
        {
            ReadClaudeUsage();
            var (connected, foreign) = ClaudeState();
            body.Children.Add(Hint("Остров показывает, сколько осталось от 5-часового и недельного лимита Claude (Pro, Max). Данные берутся из Claude Code: он сообщает проценты после каждого своего ответа. Лимиты у Claude Code и claude.ai общие, но обновляются только тогда, когда ты пользуешься Claude Code."));
            if (cu5.Has || cu7.Has)
            {
                FrameworkElement Big(string name, Window5 w)
                {
                    double p = Math.Clamp(Now(w), 0, 100);
                    var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                    var head = new DockPanel();
                    var val = T(w.Has ? Math.Round(p) + "%" : "нет данных", 15, FontWeights.Bold); DockPanel.SetDock(val, Dock.Right); head.Children.Add(val);
                    head.Children.Add(T(name, 13, FontWeights.SemiBold));
                    sp.Children.Add(head);
                    var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)), Margin = new Thickness(0, 5, 0, 3) };
                    var fill = new Border { Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(LimitColor(p)) };
                    track.Child = fill; track.SizeChanged += (s, e) => fill.Width = track.ActualWidth * p / 100;
                    sp.Children.Add(track);
                    sp.Children.Add(T(w.Resets == default ? "" : $"Сброс {ResetText(w.Resets)} ({w.Resets:dd.MM HH:mm}) · осталось {Math.Round(100 - p)}%", 11, null, Dim));
                    return sp;
                }
                body.Children.Add(Card(new StackPanel { Children = { Big("5-часовой лимит", cu5), Big("Недельный лимит", cu7) } }));
                var ago = DateTime.Now - cuUpdated;
                body.Children.Add(Hint($"Обновлено {(ago.TotalMinutes < 1 ? "только что" : (int)ago.TotalMinutes + " мин назад")}" + (cuModel.Length > 0 ? " · модель " + cuModel : "")));
            }
            else if (connected) body.Children.Add(Hint("Подключено. Открой Claude Code и задай ему любой вопрос: после первого ответа здесь появятся проценты."));

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            if (!connected)
                row.Children.Add(TextBtn("Подключить к Claude Code", () =>
                {
                    var err = ConnectClaude();
                    Toast(err ?? "Готово. Перезапусти Claude Code, если он открыт.");
                    RebuildSettings();
                }, true));
            else
                row.Children.Add(TextBtn("Отключить", () => { var err = DisconnectClaude(); Toast(err ?? "Отключено"); RebuildSettings(); }));
            body.Children.Add(row);
            if (foreign) body.Children.Add(Hint("В Claude Code уже есть своя строка состояния, поэтому кнопка не будет её менять. Напиши мне, и я объединю."));
            var pill = new CheckBox { IsChecked = S.ClaudePill, VerticalAlignment = VerticalAlignment.Center };
            pill.Click += (s, e) => { S.ClaudePill = pill.IsChecked == true; S.Save(); RenderClaudePill(); };
            var d = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; DockPanel.SetDock(pill, Dock.Right); d.Children.Add(pill);
            d.Children.Add(T("Таблетка с лимитами рядом с островом", 13, FontWeights.SemiBold));
            body.Children.Add(d);
            var al = new CheckBox { IsChecked = S.ClaudeAlerts, VerticalAlignment = VerticalAlignment.Center };
            al.Click += (s2, e2) => { S.ClaudeAlerts = al.IsChecked == true; S.Save(); };
            var d2 = new DockPanel { Margin = new Thickness(0, 8, 0, 0) }; DockPanel.SetDock(al, Dock.Right); d2.Children.Add(al);
            var sp2 = new StackPanel(); sp2.Children.Add(T("Уведомления о лимитах", 13, FontWeights.SemiBold));
            var h2 = T("На 50, 75, 90 и 100 % и когда лимит сбросился", 11, null, Dim); sp2.Children.Add(h2);
            d2.Children.Add(sp2); body.Children.Add(d2);
        }

        void StartClaudeUsage()
        {
            SetupClaudePill();
            RenderClaudePill();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            t.Tick += (s, e) => RenderClaudePill();
            t.Start();
        }
    }
}
