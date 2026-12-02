using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NebulaIsland
{
    public partial class IslandWindow
    {
        // «Вкладки»: which tabs sit in the bar and in what order; the rest live under «Ещё»
        void BuildLayoutPage(StackPanel body)
        {
            body.Children.Add(Hint("Галочка: вкладка видна в панели. Стрелки меняют порядок. Остальные вкладки лежат в «Ещё». «Настройки» всегда в конце."));
            var bar = BarTabs();
            var order = bar.Concat(AllTabDefs.Select(d => d.id).Where(id => id != "settings" && !bar.Contains(id))).ToList();
            foreach (var id in order)
            {
                var (_, g, label) = Def(id);
                bool on = bar.Contains(id);
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var right = new StackPanel { Orientation = Orientation.Horizontal };
                var tid = id;
                if (on)
                {
                    var up = Btn(Glyph("", 11), () => Move(tid, -1), "Выше", 6, 8);
                    var dn = Btn(Glyph("", 11), () => Move(tid, 1), "Ниже", 6, 8);
                    right.Children.Add(up); right.Children.Add(dn);
                }
                var cb = new CheckBox { IsChecked = on, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                cb.Click += (s, e) =>
                {
                    var list = BarTabs();
                    if (cb.IsChecked == true) { if (!list.Contains(tid)) list.Add(tid); }
                    else { list.Remove(tid); if (list.Count == 0) { Toast("Хотя бы одна вкладка должна остаться"); list.Add(tid); } }
                    S.TabBar = list; S.Save(); RenderTabBar(); RenderMoreTiles(); RebuildSettings();
                };
                right.Children.Add(cb);
                DockPanel.SetDock(right, Dock.Right); row.Children.Add(right);
                var lab = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Opacity = on ? 1 : .6 };
                lab.Children.Add(Glyph(g, 13)); var lt = T(label, 13, on ? FontWeights.SemiBold : FontWeights.Normal); lt.Margin = new Thickness(8, 0, 0, 0); lab.Children.Add(lt);
                row.Children.Add(lab);
                body.Children.Add(row);
            }
            var reset = TextBtn("Как было", () => { S.TabBar = DefaultBar.ToList(); S.Save(); RenderTabBar(); RenderMoreTiles(); RebuildSettings(); });
            reset.HorizontalAlignment = HorizontalAlignment.Left; reset.Margin = new Thickness(0, 8, 0, 0);
            body.Children.Add(reset);
            var compact = new CheckBox { IsChecked = S.Compact, VerticalAlignment = VerticalAlignment.Center };
            compact.Click += (s, e) => { S.Compact = compact.IsChecked == true; S.Save(); ApplyCompact(); if (S.Compact) Toast("Компактный режим: правый клик по острову вернёт настройки"); };
            var d = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(compact, Dock.Right); d.Children.Add(compact);
            var sp = new StackPanel(); sp.Children.Add(T("Компактный режим", 13, FontWeights.SemiBold));
            var h = T("Маленький остров только с музыкой. Вернуть всё: правый клик по острову.", 11, null, Dim); h.TextWrapping = TextWrapping.Wrap; h.TextTrimming = TextTrimming.None; sp.Children.Add(h);
            d.Children.Add(sp); body.Children.Add(d);
        }
        void Move(string id, int dir)
        {
            var list = BarTabs(); int i = list.IndexOf(id), j = i + dir;
            if (i < 0 || j < 0 || j >= list.Count) return;
            (list[i], list[j]) = (list[j], list[i]);
            S.TabBar = list; S.Save(); RenderTabBar(); RebuildSettings();
        }

        // «Проверка и отчёт»
        List<(string name, bool ok, string note)> lastChecks;
        void BuildCheckPage(StackPanel body)
        {
            body.Children.Add(Hint("Остров проверит, что работает на этом компьютере. Если что-то с ✗ или не работает как надо, нажми «Сохранить отчёт» и пришли файл с рабочего стола."));
            var list = new StackPanel();
            body.Children.Add(list);
            void Show()
            {
                list.Children.Clear();
                if (lastChecks == null) return;
                foreach (var (name, ok, note) in lastChecks)
                {
                    var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                    var mark = T(ok ? "✓" : "✗", 14, FontWeights.Bold, new SolidColorBrush(ok ? Color.FromRgb(52, 199, 89) : Color.FromRgb(255, 100, 90))); mark.Width = 22;
                    DockPanel.SetDock(mark, Dock.Left); row.Children.Add(mark);
                    var n = T(note, 11, null, Dim); n.Margin = new Thickness(8, 0, 0, 0); n.VerticalAlignment = VerticalAlignment.Center; n.MaxWidth = 220; DockPanel.SetDock(n, Dock.Right); row.Children.Add(n);
                    row.Children.Add(T(name, 13));
                    list.Children.Add(row);
                }
                if (opened) Resize(true);
            }
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            btns.Children.Add(TextBtn("Проверить", async () => { list.Children.Clear(); list.Children.Add(Hint("Проверяю… это займёт несколько секунд.")); lastChecks = await RunChecks(); Show(); }, true));
            btns.Children.Add(TextBtn("Сохранить отчёт", async () => { lastChecks ??= await RunChecks(); Show(); await SaveReport(lastChecks); }));
            body.Children.Add(btns);
            Show();
        }

        // «Обновления»
        void BuildUpdatePage(StackPanel body)
        {
            body.Children.Add(T("Версия " + AppVersion, 14, FontWeights.SemiBold));
            body.Children.Add(Hint("Остров умеет сам скачивать новые версии с GitHub. Для этого впиши адрес, где лежат версии, в виде «имя/репозиторий». Пока адреса нет, обновления приходят архивом, как раньше."));
            var repo = MakeBox(260); repo.Text = S.UpdateRepo ?? "";
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(repo);
            var save = TextBtn("Сохранить", () => { S.UpdateRepo = repo.Text.Trim(); S.Save(); Keyboard.ClearFocus(); editing = false; Toast("Адрес сохранён"); });
            save.Margin = new Thickness(6, 0, 0, 0); row.Children.Add(save);
            body.Children.Add(row);
            var status = T(S.LastUpdateCheck > DateTime.MinValue ? "Последняя проверка: " + S.LastUpdateCheck.ToString("dd.MM HH:mm") : "", 12, null, Dim);
            status.Margin = new Thickness(0, 8, 0, 0); status.TextWrapping = TextWrapping.Wrap; status.TextTrimming = TextTrimming.None;
            body.Children.Add(status);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            btns.Children.Add(TextBtn("Проверить", async () => { S.UpdateRepo = repo.Text.Trim(); S.Save(); status.Text = "Проверяю…"; status.Text = await CheckUpdate(false); }));
            btns.Children.Add(TextBtn("Обновить", async () => { S.UpdateRepo = repo.Text.Trim(); S.Save(); status.Text = "Скачиваю…"; status.Text = await CheckUpdate(true); }, true));
            body.Children.Add(btns);
        }
    }
}
