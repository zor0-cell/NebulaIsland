using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;
using Path = System.IO.Path;

namespace NebulaIsland
{
    // Phone notifications and calls on the island.
    // Windows' own "Phone Link" app (Связь с телефоном) brings the phone's notifications and calls to the PC.
    // The island reads the Windows notification list and shows them in the island; call buttons press Phone Link's own buttons.
    public partial class IslandWindow
    {
        // --- tiny reader for winsqlite3.dll that ships with Windows ---
        static class Sql
        {
            const string L = "winsqlite3.dll";
            [DllImport(L)] public static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
            [DllImport(L)] public static extern int sqlite3_close(IntPtr db);
            [DllImport(L)] public static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int n, out IntPtr st, IntPtr tail);
            [DllImport(L)] public static extern int sqlite3_bind_int64(IntPtr st, int i, long v);
            [DllImport(L)] public static extern int sqlite3_step(IntPtr st);
            [DllImport(L)] public static extern int sqlite3_finalize(IntPtr st);
            [DllImport(L)] public static extern long sqlite3_column_int64(IntPtr st, int i);
            [DllImport(L)] public static extern IntPtr sqlite3_column_blob(IntPtr st, int i);
            [DllImport(L)] public static extern int sqlite3_column_bytes(IntPtr st, int i);
            public static byte[] U(string s) => Encoding.UTF8.GetBytes(s + "\0");
            public static byte[] Blob(IntPtr st, int i) { int n = sqlite3_column_bytes(st, i); var p = sqlite3_column_blob(st, i); var b = new byte[n]; if (n > 0) Marshal.Copy(p, b, 0, n); return b; }
        }

        static string WpnDb => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");
        long notifLastId = -1; DateTime notifStamp; string notifError;
        static readonly string[] PhoneApps = { "yourphone", "phoneexperience", "phonelink", "unison", "kdeconnect", "dell.mobileconnect" };

        void StartNotifyWatcher()
        {
            Task.Run(async () =>
            {
                while (true)
                {
                    try { if (S.PhoneNotify != "off") PollNotifications(); }
                    catch (Exception e) { notifError = e.Message; Log.Write("notif " + e.Message); await Task.Delay(20000); }
                    await Task.Delay(1500);
                }
            });
        }

        void PollNotifications()
        {
            if (!File.Exists(WpnDb)) { notifError = "Список уведомлений Windows не найден"; return; }
            var wal = WpnDb + "-wal";
            var stamp = new[] { WpnDb, wal }.Where(File.Exists).Select(File.GetLastWriteTimeUtc).Max();
            if (stamp == notifStamp && notifLastId >= 0) return;
            notifStamp = stamp;
            // copy (the live file is in use by Windows), then read the copy
            var dir = Path.Combine(Path.GetTempPath(), "nebula-wpn"); Directory.CreateDirectory(dir);
            var copy = Path.Combine(dir, "w.db");
            foreach (var ext in new[] { "", "-wal", "-shm" })
            {
                var src = WpnDb + ext; var dst = copy + ext;
                try { File.Delete(dst); } catch { }
                if (!File.Exists(src)) continue;
                using var i = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var o = File.Create(dst); i.CopyTo(o);
            }
            if (Sql.sqlite3_open_v2(Sql.U(copy), out var db, 2, IntPtr.Zero) != 0) { notifError = "Не удалось прочитать уведомления"; return; }
            var found = new List<(long id, string app, byte[] xml)>();
            try
            {
                var q = "SELECT n.Id, h.PrimaryId, n.Payload FROM Notification n JOIN NotificationHandler h ON n.HandlerId = h.RecordId WHERE n.Type = 'toast' AND n.Id > ?1 ORDER BY n.Id";
                if (Sql.sqlite3_prepare_v2(db, Sql.U(q), -1, out var st, IntPtr.Zero) != 0) { notifError = "Другой формат списка уведомлений"; return; }
                Sql.sqlite3_bind_int64(st, 1, Math.Max(0, notifLastId));
                while (Sql.sqlite3_step(st) == 100)
                {
                    var id = Sql.sqlite3_column_int64(st, 0);
                    var app = Encoding.UTF8.GetString(Sql.Blob(st, 1));
                    found.Add((id, app, Sql.Blob(st, 2)));
                }
                Sql.sqlite3_finalize(st);
            }
            finally { Sql.sqlite3_close(db); }
            notifError = null;
            if (notifLastId < 0) { notifLastId = found.Count > 0 ? found.Max(f => f.id) : 0; return; } // don't replay old ones on start
            foreach (var (id, app, xml) in found)
            {
                notifLastId = Math.Max(notifLastId, id);
                var a = app.ToLowerInvariant();
                bool fromPhone = PhoneApps.Any(a.Contains);
                if (S.PhoneNotify == "phone" && !fromPhone) continue;
                if (a.Contains("nebula")) continue;
                try { ShowToastFromXml(Encoding.UTF8.GetString(xml).TrimEnd('\0'), app, fromPhone); } catch (Exception e) { Log.Write("toastxml " + e.Message); }
            }
        }

        static string AppLabel(string aumid)
        {
            var a = aumid.ToLowerInvariant();
            if (PhoneApps.Any(a.Contains)) return "Телефон";
            if (a.Contains("telegram")) return "Telegram";
            if (a.Contains("whatsapp")) return "WhatsApp";
            if (a.Contains("discord")) return "Discord";
            if (a.Contains("chrome")) return "Chrome";
            if (a.Contains("msedge")) return "Edge";
            if (a.Contains("outlook")) return "Outlook";
            var s = aumid.Split('!')[0].Split('_')[0]; s = s.Contains('.') ? s[(s.LastIndexOf('.') + 1)..] : s;
            return s.Length > 18 ? s[..18] : s;
        }

        void ShowToastFromXml(string xml, string aumid, bool fromPhone)
        {
            var x = XDocument.Parse(xml);
            var toast = x.Root;
            var texts = x.Descendants().Where(e => e.Name.LocalName == "text").ToList();
            var attribution = texts.FirstOrDefault(t => (string)t.Attribute("placement") == "attribution")?.Value;
            var main = texts.Where(t => t.Attribute("placement") == null).Select(t => t.Value.Trim()).Where(t => t.Length > 0).ToList();
            if (main.Count == 0) return;
            var actions = x.Descendants().Where(e => e.Name.LocalName == "action").Select(e => (string)e.Attribute("content")).Where(c => !string.IsNullOrEmpty(c)).ToList();
            var scenario = ((string)toast?.Attribute("scenario") ?? "").ToLowerInvariant();
            var all = string.Join(" ", main).ToLowerInvariant();
            bool call = scenario == "incomingcall" || (fromPhone && (all.Contains("входящий") || all.Contains("incoming call")));
            var app = attribution ?? AppLabel(aumid);
            var title = main[0]; var body = main.Count > 1 ? string.Join(" · ", main.Skip(1)) : "";
            if (title.Length > 40) title = title[..40] + "…"; if (body.Length > 90) body = body[..90] + "…";

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (call)
                {
                    string acc = actions.FirstOrDefault(c => Has(c, "ответ", "принять", "answer", "accept")) ?? "Ответить";
                    string dec = actions.FirstOrDefault(c => Has(c, "отклон", "сброс", "decline", "reject")) ?? "Отклонить";
                    ShowBannerButtons("", title, body.Length > 0 ? body : "Входящий звонок", Color.FromRgb(52, 199, 89), 25,
                        ("Отклонить", () => PressToastButton(dec), false),
                        ("Ответить", () => PressToastButton(acc), true));
                }
                else
                {
                    if (Native.FullscreenActive(ownHwnd) && !fromPhone) return;
                    bannerAction = fromPhone ? OpenPhoneLink : null;
                    ShowBanner(fromPhone ? "" : "", title + (app != null ? " · " + app : ""), body, null, fromPhone ? Color.FromRgb(124, 108, 255) : Accent, 5, "сейчас");
                }
            }));
        }
        static bool Has(string s, params string[] w) { var l = s.ToLowerInvariant(); return w.Any(l.Contains); }

        static void OpenPhoneLink() => Launch("shell:AppsFolder\\Microsoft.YourPhone_8wekyb3d8bbwe!App");

        // Finds the button with this caption in Phone Link's call window or the Windows toast, and presses it.
        void PressToastButton(string caption)
        {
            Task.Run(() =>
            {
                bool done = false;
                try
                {
                    var procs = new HashSet<int>(System.Diagnostics.Process.GetProcesses()
                        .Where(p => { var n = p.ProcessName.ToLowerInvariant(); return n.Contains("phoneexperience") || n.Contains("yourphone") || n.Contains("shellexperience") || n == "explorer"; })
                        .Select(p => p.Id));
                    var cond = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new PropertyCondition(AutomationElement.NameProperty, caption));
                    foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition))
                    {
                        try
                        {
                            if (!procs.Contains(w.Current.ProcessId) && w.Current.ClassName != "Windows.UI.Core.CoreWindow") continue;
                            var b = w.FindFirst(TreeScope.Descendants, cond);
                            if (b == null) continue;
                            if (b.TryGetCurrentPattern(InvokePattern.Pattern, out var ip)) { ((InvokePattern)ip).Invoke(); done = true; break; }
                        }
                        catch { }
                    }
                }
                catch (Exception e) { Log.Write("uia " + e.Message); }
                if (!done) Dispatcher.BeginInvoke(new Action(() => { OpenPhoneLink(); Toast("Открыл «Связь с телефоном» — нажми там"); }));
            });
        }

        void NotifyBlock()
        {
            if (phonePanel == null) return;
            phonePanel.Children.Add(Section("Уведомления и звонки с телефона"));
            phonePanel.Children.Add(Hint("Работает через приложение Windows «Связь с телефоном» (Phone Link). Подключи в нём телефон один раз (Android или iPhone) — после этого сообщения и звонки телефона появляются на острове, а на звонок можно ответить или сбросить прямо с острова."));
            var w = new WrapPanel();
            foreach (var (id, label) in new[] { ("phone", "Только с телефона"), ("all", "Все уведомления Windows"), ("off", "Выключено") })
            { var i = id; w.Children.Add(TextBtn(label, () => { S.PhoneNotify = i; S.Save(); RenderPhone(); }, S.PhoneNotify == id)); }
            phonePanel.Children.Add(w);
            var w2 = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            w2.Children.Add(TextBtn("Открыть «Связь с телефоном»", () => Launch("ms-phone:")));
            w2.Children.Add(TextBtn("Проверить", () => ShowBannerButtons("", "Мама", "Входящий звонок (проверка)", Color.FromRgb(52, 199, 89), 8, ("Отклонить", () => Toast("Сброшено"), false), ("Ответить", () => Toast("Так будет выглядеть звонок"), true))));
            phonePanel.Children.Add(w2);
            if (notifError != null) phonePanel.Children.Add(T("⚠ " + notifError, 11, null, Dim));
        }
    }
}
