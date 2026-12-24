using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MioStudio.Core;
using MioStudio.Media;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    private CancellationTokenSource? covers;
    private readonly Func<string, bool> recycleProject;

    private void CancelCovers()
    {
        covers?.Cancel();
        covers?.Dispose();
        covers = null;
    }

    private Grid Projects()
    {
        var panel = GridOf([0], -1, -1, -1, 0, -1);
        var query = new TextBox { Visibility = Visibility.Collapsed, MaxLength = 100 };
        var entries = Stack();
        var list = Scroll(entries);
        list.Focusable = false;
        Button? selected = null;
        void SelectProject(Button? item)
        {
            if (selected == item) return;
            if (selected != null)
            {
                selected.Background = Brushes.Transparent;
                AutomationProperties.SetItemStatus(selected, "");
            }
            selected = item;
            if (item == null) return;
            item.Background = B("Tint");
            AutomationProperties.SetItemStatus(item, L("已选中", "Selected"));
        }
        var empty = Note(L("没有匹配的工程", "No matching projects")).Inset(8);
        empty.IsHitTestVisible = false;
        empty.VerticalAlignment = VerticalAlignment.Top;
        var count = Txt("", 11, "Muted", true).Pad(8, 0, 0, 0);
        var search = Tool("\uE721", L("搜索工程", "Search projects"), () =>
        {
            if (query.IsVisible) { query.Clear(); query.Visibility = Visibility.Collapsed; }
            else { query.Visibility = Visibility.Visible; query.Focus(); }
        });
        AutomationProperties.SetName(query, L("搜索工程", "Search projects"));
        query.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { query.Clear(); query.Visibility = Visibility.Collapsed; search.Focus(); e.Handled = true; }
        };
        var heading = Row(Txt(L("最近工程", "Recent projects"), 16, "Text", true), count);
        panel.Children.Add(Pair(heading.Pad(5, 0, 0, 0), search).Pad(0, 0, 1, 6));
        panel.Children.Add(query.Pad(4, 0, 4, 6).At(0, 1));
        if (File.Exists(ProjectStore.Recovery))
            panel.Children.Add(ActionButton("\uE72C", L("恢复未保存的工程", "Recover autosave"),
                () => _ = OpenAsync(ProjectStore.Recovery)).Pad(4, 0, 4, 7).At(0, 2));
        panel.Children.Add(list.At(0, 3));
        panel.Children.Add(empty.At(0, 3));

        void Filter()
        {
            SelectProject(null);
            string text = query.Text.Trim();
            int hits = 0;
            foreach (FrameworkElement row in entries.Children)
            {
                bool show = row.Tag is string path
                    ? text.Length == 0 || Path.GetFileNameWithoutExtension(path).Contains(text, StringComparison.OrdinalIgnoreCase)
                        || RecentProjects.Title(path).Contains(text, StringComparison.OrdinalIgnoreCase)
                    : text.Length == 0;
                if (show && row.Tag != null) hits++;
                row.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }
            count.Text = hits > 0 ? hits.ToString(System.Globalization.CultureInfo.CurrentCulture) : "";
            empty.Visibility = text.Length != 0 && hits == 0 ? Visibility.Visible : Visibility.Collapsed;
            list.ScrollToTop();
        }
        void Populate()
        {
            entries.Children.Clear();
            CancelCovers();
            covers = new();
            foreach (string path in RecentProjects.Entries(Prefs))
                entries.Children.Add(ProjectRow(path, SelectProject, Populate, list, covers.Token));
            bool hasProjects = entries.Children.Count > 0;
            if (!hasProjects)
            {
                var hint = Note(L("拖入视频或工程，开始编辑", "Drop a video or project here"));
                hint.TextAlignment = TextAlignment.Center;
                entries.Children.Add(hint.Pad(4, 16, 4, 10));
            }
            if (File.Exists(Sample))
            {
                var card = Stack();
                var cover = Path.Combine(Path.GetDirectoryName(Sample)!, "cover.jpg");
                if (!hasProjects && File.Exists(cover))
                    card.Children.Add(new Surface { Height = 124, Radius = 10,
                        Fill = new ImageBrush(new BitmapImage(new Uri(cover))) { Stretch = Stretch.UniformToFill } });
                card.Children.Add(Pair(Row(Glyph("\uE768", 12, "Bright").Pad(0, 0, 7, 0),
                    Txt(L("打开示例工程", "Open sample"), 12, "Text", true)), Txt("00:16", 11, "Muted")).Pad(7, 7, 7, 6));
                var demo = Btn(card, () => _ = OpenAsync(Sample), "Field");
                demo.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                demo.Padding = new(4);
                entries.Children.Add(demo.Pad(4, 8, 4, 0));
            }
            Filter();
        }
        query.TextChanged += (_, _) => Filter();
        Populate();

        var bottom = Stack(Separator(), Txt(L("录制快捷键", "Recording shortcuts"), 13, "Text", true));
        foreach (var (name, key) in new[] { (L("暂停 / 继续", "Pause / Resume"), "F9"), (L("结束录制", "Stop"), "F10"), (L("最小化 / 恢复控制窗", "Minimize / restore controls"), "F11") })
            bottom.Children.Add(Pair(Txt(name, 12, "Muted"), Txt("Ctrl + Shift + " + key, 12, "Muted")).Pad(0, 8, 0, 0));
        panel.Children.Add(bottom.Pad(5, 0, 5, 2).At(0, 4));
        return panel;
    }

    private Grid ProjectRow(string path, Action<Button> select, Action populate, ScrollViewer list, CancellationToken token)
    {
        bool pinned = Prefs.Pinned.Contains(path, StringComparer.OrdinalIgnoreCase);
        string name = RecentProjects.Title(path);
        var cover = new Surface { Width = 79, Height = 46, Radius = 8, Fill = B("Track"), Stroke = B("Line") };
        var detail = Txt(L("正在读取…", "Loading…"), 11, "Muted").Pad(0, 4, 0, 0);
        var titleRow = GridOf([-1, 0]);
        if (pinned) titleRow.Children.Add(Glyph("\uE718", 11, "ActiveEdge").Pad(0, 0, 5, 0));
        titleRow.Children.Add(Txt(name, 13, "Text", true).At(1));
        var data = Stack(titleRow, detail);
        data.VerticalAlignment = VerticalAlignment.Center;
        var content = GridOf([-1, 0]);
        content.Children.Add(cover);
        content.Children.Add(data.Pad(11, 0, 0, 0).At(1));
        var open = Btn(content, () => { }).Tip(path);
        open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        open.Padding = new(5, 5, 2, 5);
        AutomationProperties.SetName(open, name);
        AutomationProperties.SetHelpText(open, L("双击或按 Enter 打开，按 Del 删除", "Double-click or press Enter to open, Del to delete"));
        open.Click += (_, _) => { open.Focus(); select(open); };
        open.GotKeyboardFocus += (_, _) => select(open);
        open.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left) return;
            e.Handled = true;
            _ = OpenAsync(path);
        };
        open.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Delete or Key.Enter) || Keyboard.Modifiers != ModifierKeys.None) return;
            e.Handled = true;
            if (e.IsRepeat || working || token.IsCancellationRequested) return;
            if (e.Key == Key.Enter) _ = OpenAsync(path);
            else DeleteProject();
        };
        void Changed() { SavePrefs(); populate(); }
        void Remove()
        {
            RecentProjects.Replace(Prefs, path, null);
            Changed();
        }
        bool CanRecycle() => path.EndsWith(".miostudio", StringComparison.OrdinalIgnoreCase) && File.Exists(path)
            && !StringComparer.OrdinalIgnoreCase.Equals(path, Sample)
            && !StringComparer.OrdinalIgnoreCase.Equals(path, ProjectStore.Recovery);
        void DeleteProject()
        {
            if (!CanRecycle())
            {
                if (Ask(L("从最近工程移除？", "Remove from recent projects?"), path,
                    L("取消", "Cancel"), L("从列表移除", "Remove from list")) == 1) Remove();
                return;
            }
            if (Ask(L("将工程移到回收站？", "Move project to the Recycle Bin?"),
                path + "\n\n" + L("只移除工程文件，保留原始录制和其他素材。", "Recordings and other source media will be kept."),
                L("取消", "Cancel"), L("移到回收站", "Move to Recycle Bin")) != 1) return;
            try
            {
                if (recycleProject(path)) Remove();
                else Info(L("未移到回收站", "Not moved to the Recycle Bin"),
                    L("操作未完成，最近工程列表保持不变。", "The operation did not finish. The recent list is unchanged."));
            }
            catch (Exception ex) { Error(ex); }
        }
        IEnumerable<(string, Action)> Actions()
        {
            yield return (pinned ? L("取消置顶", "Unpin") : L("置顶", "Pin"), () =>
            {
                RecentProjects.Pin(Prefs, path, !pinned);
                Changed();
            });
            if (File.Exists(path))
            {
                if (path.EndsWith(".miostudio", StringComparison.OrdinalIgnoreCase))
                    yield return (L("重命名", "Rename"), () => { if (RenameProject(path)) Changed(); });
                yield return (L("在文件夹中显示", "Show in folder"), () =>
                {
                    try { Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = "/select,\"" + path + "\"", UseShellExecute = true }); }
                    catch (Exception ex) { Error(ex); }
                });
            }
            else yield return (L("重新定位…", "Locate…"), () =>
            {
                bool project = path.EndsWith(".miostudio", StringComparison.OrdinalIgnoreCase);
                if (Pick(project ? ProjectFilter : VideoFilter) is not { } replacement) return;
                if (!ProjectStore.Local(replacement) || project != replacement.EndsWith(".miostudio", StringComparison.OrdinalIgnoreCase))
                {
                    Info(L("无法重新定位", "Cannot locate file"), L("请选择相同类型的本地文件。", "Choose a local file of the same type."));
                    return;
                }
                RecentProjects.Replace(Prefs, path, replacement);
                Changed();
            });
            yield return (L("从列表移除", "Remove from list"), Remove);
            if (CanRecycle()) yield return (L("移到回收站…", "Move to Recycle Bin…") + "\tDel", DeleteProject);
        }
        var more = Tool("\uE712", L("管理工程", "Manage project"), () => { }, width: 27);
        more.PreviewMouseDown += (_, _) => { open.Focus(); select(open); };
        PressMenu.Attach(more, Actions);
        PressMenu.AttachContext(open, Actions);
        var row = Pair(open, more);
        row.Tag = path;
        row.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            cover.Width = Math.Clamp(Math.Round(e.NewSize.Width * .27), 79, 136);
            cover.Height = Math.Round(cover.Width * 46 / 79);
        };
        // Only the visible rows and one extra on each side need their images.
        CancellationTokenSource? visible = null;
        void CheckViewport()
        {
            if (token.IsCancellationRequested) return;
            double y = row.IsVisible ? row.TranslatePoint(new Point(), list).Y : double.NegativeInfinity;
            if (y >= -2 * row.ActualHeight && y <= list.ActualHeight + row.ActualHeight)
            {
                if (visible != null) return;
                visible = CancellationTokenSource.CreateLinkedTokenSource(token);
                _ = ShowCover(visible.Token);
            }
            else ClearCover();
        }
        void ClearCover()
        {
            if (visible == null) return;
            visible.Cancel();
            visible.Dispose();
            visible = null;
            cover.Fill = B("Track");
        }
        void Scrolled(object sender, ScrollChangedEventArgs e) => CheckViewport();
        row.Loaded += (_, _) => { list.ScrollChanged += Scrolled; CheckViewport(); };
        row.Unloaded += (_, _) => { list.ScrollChanged -= Scrolled; ClearCover(); };
        row.IsVisibleChanged += (_, _) => { if (row.IsLoaded) CheckViewport(); };
        async Task ShowCover(CancellationToken cancellation)
        {
            var result = await ProjectThumbnail.LoadAsync(path, cancellation);
            if (cancellation.IsCancellationRequested) return;
            if (result != null)
            {
                cover.Child = null;
                detail.Foreground = B("Muted");
                cover.Fill = new ImageBrush(result.Image) { Stretch = Stretch.UniformToFill };
                detail.Text = $"{Clock(result.Duration)}   ·   {result.Width} × {result.Height}";
            }
            else
            {
                detail.Text = File.Exists(path) ? L("预览不可用", "Preview unavailable") : L("文件已移动或丢失", "File not found");
                detail.Foreground = B("Red");
                var fallback = Txt(name[..Math.Min(2, name.Length)], 16, "Muted", true);
                fallback.HorizontalAlignment = HorizontalAlignment.Center;
                cover.Child = fallback;
            }
        }
        return row;
    }

    private bool RenameProject(string path)
    {
        var edit = new TextBox { Text = Path.GetFileNameWithoutExtension(path), MaxLength = 200 };
        var hint = Note(L("仅更改工程文件名，原始视频保持不变。", "Only the project file is renamed. Source media is kept."));
        var controls = Row();
        controls.HorizontalAlignment = HorizontalAlignment.Right;
        var dialog = Dialog(L("重命名工程", "Rename project"), Stack(edit, hint.Pad(1, 8, 1, 15), controls));
        void Accept()
        {
            try
            {
                RecentProjects.Rename(Prefs, path, edit.Text);
                dialog.DialogResult = true;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                hint.Text = L("名称无效、已存在或文件不可写。", "Invalid name, existing file or access denied.");
                hint.Foreground = B("Red");
                edit.Focus();
            }
        }
        var save = Btn(L("确定", "Rename"), Accept, "Text", "Base");
        save.IsDefault = true;
        controls.Children.Add(Btn(L("取消", "Cancel"), dialog.Close, "Field").Pad(0, 0, 8, 0));
        controls.Children.Add(save);
        dialog.Loaded += (_, _) => { edit.Focus(); edit.SelectAll(); };
        return dialog.ShowDialog() == true;
    }
}
