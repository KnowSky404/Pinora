using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal partial class RecentWindow : Window
{
    private readonly RecentImages recent;
    private readonly CommandKeyState commandKeys = new();
    private readonly AutoHistory? automatic;
    private bool changingStorage;
    private bool readingText;
    internal event Action<BitmapSource>? OcrRequested;
    private readonly CancellationTokenSource lifetime = new();
    private readonly RecentArchive archive = new(AutoHistory.DefaultFolder);
    public (RecentImage Item, CaptureAction Action)? Choice { get; private set; }

    private readonly Func<RecentImage[], bool> canPin;
    public RecentImage[]? Batch { get; private set; }

    internal RecentWindow(RecentImages recent, Func<RecentImage[], bool>? canPin = null, AutoHistory? automatic = null)
    {
        this.recent = recent;
        commandKeys.Attach(this);
        this.automatic = automatic;
        Closing += (_, e) => { if (changingStorage && !Dispatcher.HasShutdownStarted) e.Cancel = true; };
        this.canPin = canPin ?? (_ => true);
        Closed += (_, _) => lifetime.Cancel();
        InitializeComponent();
        DialogLayout.Track(this);
        Panel.SizeChanged += (_, _) => FitHeader();
        CacheAlert.SizeChanged += (_, _) => FitHeader();
        CacheAlert.IsVisibleChanged += (_, _) => FitHeader();
        Filters.SizeChanged += (_, _) => FitHeader();
        StorageRow.SizeChanged += (_, _) => FitHeader();
        Shape.ItemsSource = Ui.Chinese ? new[] { "全部方向", "横图", "竖图", "方图" } :
            new[] { "All shapes", "Landscape", "Portrait", "Square" };
        Sort.ItemsSource = Ui.Chinese ? new[] { "最新优先", "最早优先", "像素从多到少", "像素从少到多" } :
            new[] { "Newest first", "Oldest first", "Largest first", "Smallest first" };
        Shape.SelectedIndex = Sort.SelectedIndex = 0;
        OrganizeTitle.Text = Ui.Chinese ? "整理" : "Organize";
        string reset = Ui.Chinese ? "重置筛选与排序" : "Reset filters and sort";
        ResetEmpty.Content = reset;
        CommandIcon.ApplyAction(Reset, "\uE72C", reset);
        CommandIcon.ApplyAction(Rename, "\uE73E", Ui.Chinese ? "保存图片名称" : "Save image name");
        CommandIcon.DescribeAction(EntryName, Ui.SessionName, Ui.SessionHint);
        Query.TextChanged += (_, _) => Refresh();
        Shape.SelectionChanged += (_, _) => Refresh();
        Sort.SelectionChanged += (_, _) => SortVisible();
        List.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(List, source) is ListBoxItem && Edit.IsEnabled)
                Select(CaptureAction.Edit);
        };
        DpiChanged += (_, e) => { if (e.OriginalSource == this) UpdateZoom(); };
        Keep.IsChecked = recent.Enabled;
        Limit.ItemsSource = Enumerable.Range(1, 20);
        Limit.SelectedItem = recent.Limit;
        Refresh();
    }

    private void FitHeader()
    {
        // Keep the preview and commands available. If the warning leaves room only for
        // filters, avoid showing half of "Clear all" next to "Remove selected".
        HeaderArea.MaxHeight = Panel.ActualHeight * .4;
        double available = HeaderArea.MaxHeight - CacheAlert.DesiredSize.Height;
        double filters = Filters.DesiredSize.Height;
        HeaderScroll.MaxHeight = CacheAlert.IsVisible && filters > 0 && filters <= available &&
            filters + StorageRow.DesiredSize.Height > available ? filters : double.PositiveInfinity;
    }

    private RecentImage[] VisibleEntries() =>
        recent.Filter(Query.Text, (RecentShape)Shape.SelectedIndex, (RecentSort)Sort.SelectedIndex, StarredOnly.IsChecked == true);

    private void SortVisible()
    {
        // Move existing items so WPF keeps the selection, name draft and zoomed preview.
        if (List.ItemsSource is not ObservableCollection<RecentImage> items) return;
        var ordered = VisibleEntries();
        if (items.Count != ordered.Length || !ordered.All(items.Contains))
        {
            Refresh();
            return;
        }
        for (int i = 0; i < ordered.Length; i++)
        {
            int from = items.IndexOf(ordered[i]);
            if (from != i) items.Move(from, i);
        }
        if (List.SelectedItem != null)
            List.ScrollIntoView(List.SelectedItem);
    }

    private void Refresh(int selected = 0)
    {
        var visible = VisibleEntries();
        List.ItemsSource = new ObservableCollection<RecentImage>(visible);
        List.SelectedIndex = Math.Min(selected, visible.Length - 1);
        if (List.SelectedItem != null)
            List.ScrollIntoView(List.SelectedItem);
        Limit.IsEnabled = recent.Enabled;
        UpdateStorage();
        int total = recent.Entries.Count;
        Usage.Text = Ui.Chinese ? $"{total} / {recent.Limit} 张 · {recent.Pixels:N0} / {RecentImages.Capacity:N0} 像素" :
            $"{total} of {recent.Limit} images · {recent.Pixels:N0} of {RecentImages.Capacity:N0} pixels";
        Clear.IsEnabled = Snapshot.IsEnabled = total > 0;
        string clear = total == 0 ? Ui.ClearList : Ui.Chinese ? $"清空全部 {total} 张…" : $"Clear all ({total})…";
        Clear.Content = clear;
        CommandIcon.DescribeAction(Clear, clear, Ui.Chinese
            ? "清空整个列表，包括未显示的图片。已保存的文件和手动快照不受影响。"
            : "Clear the entire list, including hidden images. Saved files and manual snapshots are unaffected.");
        Restore.IsEnabled = Import.IsEnabled = recent.Enabled;
        SelectVisible.IsEnabled = visible.Length > 0;
        UpdatePreview();
    }

    private void UpdateZoom()
    {
        bool actual = Actual.IsChecked == true;
        var dpi = VisualTreeHelper.GetDpi(this);
        Preview.Width = actual && Preview.Source is BitmapSource image ? image.PixelWidth / dpi.DpiScaleX : double.NaN;
        Preview.Height = actual && Preview.Source is BitmapSource source ? source.PixelHeight / dpi.DpiScaleY : double.NaN;
        Viewport.HorizontalScrollBarVisibility = Viewport.VerticalScrollBarVisibility =
            actual ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        Viewport.ScrollToHome();
    }

    private void ZoomClick(object sender, RoutedEventArgs e) => UpdateZoom();

    private void UpdatePreview(bool keepView = false, bool keepDraft = false)
    {
        if (Status.Text == Ui.PinLimitReachedCloseAnExisting) Status.Text = "";
        int n = List.SelectedItems.Count;
        var entry = List.SelectedItem as RecentImage;
        Preview.Source = entry?.Image;
        Details.Text = n > 1 ? (Ui.Chinese ? $"预览其中一张 · {entry?.Label}" : $"Previewing one image · {entry?.Label}") : entry?.Label ?? "";
        Details.ToolTip = entry?.Label;
        int total = recent.Entries.Count;
        int matches = List.Items.Count;
        Count.Text = Ui.Chinese ? $"显示 {matches} / {total} 张" : $"Showing {matches} of {total}";
        if (n > 0) Count.Text += Ui.Chinese ? $" · 已选 {n} 张" : $" · {n} selected";
        PreviewInfo.Visibility = Viewport.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        Actual.IsEnabled = entry != null;
        if (!keepView) UpdateZoom();
        UpdateEmptyState();
        UpdateCommands(n, entry, keepDraft);
    }

    private void UpdateEmptyState()
    {
        bool selected = List.SelectedItems.Count > 0;
        // Without a preview the empty message already explains how to recover.
        // Keep one warning in view even when the storage controls scroll away.
        bool warning = automatic is { Failed: true } or { PendingSave: true };
        CacheAlert.Visibility = selected && warning ? Visibility.Visible : Visibility.Collapsed;
        StorageNotice.Visibility = warning ? Visibility.Collapsed : Visibility.Visible;
        int total = recent.Entries.Count;
        bool filtered = total > 0 && List.Items.Count == 0;
        EmptyState.Visibility = selected ? Visibility.Collapsed : Visibility.Visible;
        ResetEmpty.Visibility = filtered ? Visibility.Visible : Visibility.Collapsed;
        (Empty.Text, EmptyHint.Text) = selected ? ("", "") : EmptyMessage(total, filtered);
        EmptyHint.Visibility = EmptyHint.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private (string Title, string Hint) EmptyMessage(int total, bool filtered)
    {
        string selection = filtered
            ? Ui.Chinese ? $"没有匹配的图片。列表中仍有 {total} 张。" : $"No matches. {total} still in history."
            : total == 0 ? "" : Ui.Chinese ? "请从列表中选择图片。" : "Select an image from the list.";
        // A narrow window may scroll the storage notice out of view. Keep both the
        // warning and the way back to the list visible, even with a filter applied.
        string hint = selection.Length == 0 ? "" : "\n" + selection;
        if (automatic?.Failed == true)
            return (Ui.Chinese ? "自动暂存不可用" : "Automatic history unavailable",
                (Ui.Chinese ? "旧图可能仍在磁盘上。请先另存，检查原暂存目录后重启 Pinora 重试。" :
                    "Old files may remain. Save your work, check the original cache folder and restart Pinora.") + hint);
        if (automatic?.PendingSave == true)
            return (Ui.Chinese ? "自动暂存尚未同步" : "Automatic history not synced",
                (Ui.Chinese ? "请检查暂存目录，然后关闭此窗口重试。" : "Check the cache folder, then close this window to retry.") + hint);
        if (total > 0) return (selection, "");
        return recent.Enabled ? (Ui.NoRecentOutputsYet, Ui.RecentOutputHint) : (Ui.HistoryIsOff, Ui.EnableHistoryHint);
    }

    private void UpdateCommands(int n, RecentImage? entry, bool keepDraft)
    {
        Organize.Visibility = UseSelection.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        Naming.Visibility = Copy.Visibility = Edit.Visibility = Save.Visibility = Ocr.Visibility =
            n == 1 ? Visibility.Visible : Visibility.Collapsed;
        if (!keepDraft) EntryName.Text = n == 1 ? entry?.Name ?? "" : "";
        EntryName.IsEnabled = Rename.IsEnabled = Copy.IsEnabled = Edit.IsEnabled = Save.IsEnabled = Ocr.IsEnabled = n == 1;
        Star.IsEnabled = Remove.IsEnabled = Pin.IsEnabled = n > 0;
        if (n == 0) return;

        bool unstar = List.SelectedItems.Cast<RecentImage>().All(item => item.Starred);
        string star = unstar ? (Ui.Chinese ? "取消星标" : "Unstar") : (Ui.Chinese ? "添加星标" : "Star");
        string starLabel = Ui.Chinese ? $"{star}（{n} 张）" : $"{star} selected ({n})";
        Star.Content = n == 1 ? CommandIcon.Symbol(unstar ? "\uE735" : "\uE734") : starLabel;
        CommandIcon.DescribeAction(Star, starLabel);
        string remove = (Ui.Chinese ? $"移除选中 {n} 张" : $"Remove selected ({n})") + (n > 1 ? "…" : "");
        Remove.Content = remove;
        CommandIcon.DescribeAction(Remove, remove, Ui.Chinese
            ? "仅从列表移除选中的图片。已保存的文件和手动快照不受影响。"
            : "Remove only the selected images from the list. Saved files and manual snapshots are unaffected.");
        UseTitle.Text = Ui.Chinese ? "使用选中图片" : n == 1 ? "Use selected image" : "Use selected images";
        Pin.Content = n == 1 ? Ui.Pin : Ui.Chinese ? $"批量贴图（{n} 张）" : $"Pin selected ({n})";
    }

    private void UpdateStorage()
    {
        if (automatic == null) { StorageOptions.Visibility = Visibility.Collapsed; return; }
        bool on = automatic.Enabled;
        Keep.IsEnabled = !on;
        ToggleAuto.IsEnabled = recent.Enabled || automatic.Failed;
        ToggleAuto.Content = automatic.Failed ? (Ui.Chinese ? "忘记失效目录…" : "Forget unavailable folder…")
            : on ? (Ui.Chinese ? "关闭并删除暂存…" : "Disable and delete cache…")
            : (Ui.Chinese ? "启用自动暂存…" : "Enable automatic history…");
        MoveAuto.Content = Ui.Chinese ? "迁移到目录…" : "Move cache…";
        DefaultAuto.Content = Ui.Chinese ? "迁回默认目录…" : "Move to default…";
        MoveAuto.IsEnabled = on;
        DefaultAuto.IsEnabled = on && !string.Equals(automatic.Folder, AutoHistory.DefaultFolder, StringComparison.OrdinalIgnoreCase);
        StorageState.Text = automatic.Failed
            ? (Ui.Chinese ? "忘记失效目录时会保留磁盘上的文件。" : "Forgetting this folder leaves existing files on disk.")
            : automatic.PendingSave ? (Ui.Chinese ? "暂存目录 " : "Cache folder ") + automatic.Folder
            : on
            ? (Ui.Chinese ? "自动加密暂存已开启，重启后自动恢复。目录 " : "Encrypted cache on. Restores on restart. Folder ") + automatic.Folder
            : (Ui.Chinese ? "默认关闭。勾选记住输出图片后可启用跨会话暂存。" : "Off by default. Enable session history first.");
        StorageNotice.Text = automatic.Failed ? Ui.AutoHistoryFailure : automatic.PendingSave ? Ui.CacheUnsaved : on
            ? (Ui.Chinese ? "移除、清空或降低上限后，会在本次操作结束时尝试更新暂存。手动快照独立保留。" :
                "If you remove images, clear the list or lower the limit, Pinora tries to update the cache when the operation ends. Manual snapshots stay separate.")
            : Ui.KeepsTheImageSentToCopy;
        Keep.Content = on ? (Ui.Chinese ? "自动暂存已开启" : "Automatic history on") : Ui.RememberOutputsUntilExit;
    }

    private async void AutoClick(object sender, RoutedEventArgs e) =>
        await ChangeStorage(automatic!.Enabled || automatic.Failed ? null : AutoHistory.DefaultFolder);

    private async void DefaultAutoClick(object sender, RoutedEventArgs e) => await ChangeStorage(AutoHistory.DefaultFolder);

    private async void MoveAutoClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { AddToRecent = false };
        if (dialog.ShowDialog(this) == true) await ChangeStorage(dialog.FolderName);
    }

    private async Task ChangeStorage(string? folder)
    {
        if (automatic == null || changingStorage) return;
        string prompt = folder == null
            ? (automatic.Failed ? (Ui.Chinese ? "忘记失效的暂存位置？磁盘文件将保留。" : "Forget the unavailable location? Files will remain.")
                : (Ui.Chinese ? "关闭自动暂存并删除加密暂存文件？保留本次列表和手动快照。" :
                    "Disable automatic history and delete its cache? The session list and manual snapshot will remain."))
            : (Ui.Chinese ? "将完整列表（含名称和星标）及后续输出加密暂存到以下目录，并在下次截图或打开历史时恢复？清空和移除后也会尝试同步。迁移成功后将尝试删除旧暂存。同步目录可能上传文件。" :
                "Cache the entire list (including names and stars) and future outputs here, encrypted, and restore on next capture or history access? Pinora tries to sync removals. After moving, it tries to delete the old cache. Synced folders may upload files.") + "\n\n" + folder;
        if (!Confirm(prompt)) return;
        changingStorage = true;
        Panel.IsEnabled = false;
        var items = recent.Entries.ToArray();
        int limit = recent.Limit;
        try
        {
            bool cleaned = await Task.Run(() => folder == null ? automatic.Disable() :
                automatic.EnableOrMove(folder, items, limit, lifetime.Token));
            Status.Text = cleaned ? Ui.Done : (Ui.Chinese ? "旧暂存文件可能仍在原目录。" : "The previous cache may remain in its old folder.");
        }
        catch (Exception)
        {
            Status.Text = Ui.Chinese ? "无法更改暂存设置。请检查目录和访问权限后重试。" :
                "Could not change cache settings. Check the folder and permissions, then try again.";
        }
        finally
        {
            changingStorage = false;
            Panel.IsEnabled = true;
            UpdateStorage();
            UpdateEmptyState();
        }
    }

    private void Configure(object sender, RoutedEventArgs e)
    {
        if (Limit.SelectedItem is not int count) return;
        if (Keep.IsChecked != true && recent.Entries.Count > 0)
        {
            string prompt = Ui.Chinese ? "停止记录并清空本次列表吗？" : "Stop remembering outputs and clear this list?";
            if (!ConfirmRemoval(prompt + ListSummary()))
            {
                Keep.IsChecked = true;
                return;
            }
        }
        else if (count < recent.Entries.Count)
        {
            int removed = recent.Entries.Count - count;
            int stars = recent.Entries.Skip(count).Count(entry => entry.Starred);
            string prompt = Ui.Chinese
                ? $"降低上限将移除 {removed} 张图片，其中 {stars} 张带星标。按原始记录顺序保留最新图片，包含筛选隐藏的记录。可取消并先保存快照。继续吗？"
                : $"Reducing the limit removes {removed} images, including {stars} starred. The newest entries are kept regardless of filters and sorting. Cancel to save a snapshot first. Continue?";
            if (!ConfirmRemoval(prompt))
            {
                Limit.SelectedItem = recent.Limit;
                return;
            }
        }
        recent.Configure(Keep.IsChecked == true, count);
        if (!recent.Enabled) ResetFilters();
        Refresh();
    }

    private void ResetFilters()
    {
        StarredOnly.IsChecked = false;
        Query.Clear();
        Shape.SelectedIndex = Sort.SelectedIndex = 0;
    }

    private void ResetClick(object sender, RoutedEventArgs e)
    {
        ResetFilters();
        Refresh();
    }

    private void FilterStars(object sender, RoutedEventArgs e) => Refresh();

    private void StarClick(object sender, RoutedEventArgs e)
    {
        var selected = List.SelectedItems.Cast<RecentImage>().ToArray();
        if (selected.Length == 0) return;
        recent.SetStarred(selected, selected.Any(item => !item.Starred));
        RefreshMetadata(keepDraft: true);
    }

    private void RefreshMetadata(bool keepDraft)
    {
        // Names and stars do not affect sort order. A filter can hide the entire
        // selection, though. Never transfer its commands to a neighbouring image.
        var visible = VisibleEntries();
        if (List.ItemsSource is not ObservableCollection<RecentImage> rows ||
            rows.Count != visible.Length || rows.Where((row, i) => !ReferenceEquals(row.Image, visible[i].Image)).Any())
        {
            Refresh(-1);
            return;
        }

        // Metadata updates replace immutable records. Reselect the live records
        // in the original selection order, including the one used for preview.
        var positions = List.SelectedItems.Cast<RecentImage>().Select(rows.IndexOf).ToArray();
        List.SelectionChanged -= SelectionChanged;
        try
        {
            List.UnselectAll();
            foreach (int i in positions)
            {
                if (!ReferenceEquals(rows[i], visible[i])) rows[i] = visible[i];
                List.SelectedItems.Add(rows[i]);
            }
        }
        finally { List.SelectionChanged += SelectionChanged; }
        UpdateStorage();
        UpdatePreview(keepView: true, keepDraft: keepDraft);
    }

    private void NameKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            EntryName.Text = (List.SelectedItem as RecentImage)?.Name ?? "";
            List.Focus();
            return;
        }
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        RenameClick(sender, e);
    }

    private void RenameClick(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not RecentImage entry || List.SelectedItems.Count != 1) return;
        recent.Rename(entry, EntryName.Text);
        RefreshMetadata(keepDraft: false);
    }
    private void SelectVisibleClick(object sender, RoutedEventArgs e) => List.SelectAll();
    private void LimitChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Limit.SelectedItem is int value && value != recent.Limit) Configure(sender, e);
    }
    private void SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePreview();

    private void HandleKey(object sender, KeyEventArgs e)
    {
        bool repeat = commandKeys.IsRepeat(e);
        if (!Panel.IsEnabled) return;
        if (e.Key is Key.Enter or Key.Space && Keyboard.FocusedElement is Button &&
            (repeat || Keyboard.Modifiers != ModifierKeys.None))
        {
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            Query.Focus();
            Query.SelectAll();
        }
        else if (e.Key == Key.Escape && Query.IsKeyboardFocusWithin)
        {
            Query.Clear();
            List.Focus();
        }
        else if (!List.IsKeyboardFocusWithin || repeat)
            return;
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F2 && EntryName.IsEnabled)
        {
            EntryName.Focus();
            EntryName.SelectAll();
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C && Copy.IsEnabled)
            Select(CaptureAction.Copy);
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Enter && Edit.IsEnabled)
            Select(CaptureAction.Edit);
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Delete && Remove.IsEnabled)
            RemoveClick(sender, e);
        else
            return;
        e.Handled = true;
    }

    internal Func<string, bool>? ConfirmAction { get; init; }

    private bool Confirm(string prompt) => ConfirmAction?.Invoke(prompt) ??
        MessageBox.Show(this, prompt, Title, MessageBoxButton.YesNo, MessageBoxImage.Warning,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    private string ListSummary()
    {
        int total = recent.Entries.Count;
        int stars = recent.Entries.Count(entry => entry.Starred);
        int hidden = total - List.Items.Count;
        return Ui.Chinese ? $"\n当前共 {total} 张，其中 {stars} 张带星标，{hidden} 张被筛选隐藏。" :
            $"\nThe list has {total} in total, {stars} starred and {hidden} hidden by filters.";
    }

    private bool ConfirmRemoval(string prompt)
    {
        if (automatic?.Failed == true)
            prompt += "\n" + Ui.AutoHistoryFailure;
        else if (automatic?.PendingSave == true)
            prompt += "\n" + Ui.CacheUnsaved;
        else if (automatic?.Enabled == true)
            prompt += Ui.Chinese ? "\n本次操作结束时会尝试更新自动暂存。" : "\nPinora will try to update the automatic cache when the operation ends.";
        return Confirm(prompt + (Ui.Chinese
            ? "\n已保存的文件、手动快照、贴图和剪贴板不受影响。"
            : "\nSaved files, manual snapshots, pins and the clipboard are unaffected."));
    }

    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        var selected = List.SelectedItems.Cast<RecentImage>().ToArray();
        if (selected.Length == 0 || selected.Length > 1 && !ConfirmRemoval(Ui.Chinese ?
            $"从本次会话移除选中的 {selected.Length} 张图片？" : $"Remove {selected.Length} selected images from this session?"))
            return;
        int index = List.SelectedIndex;
        recent.RemoveSelected(selected);
        Refresh(index);
    }

    private void ClearClick(object sender, RoutedEventArgs e)
    {
        string prompt = Ui.Chinese ? "清空本次列表吗？" : "Clear the entire list?";
        if (!ConfirmRemoval(prompt + ListSummary())) return;
        recent.Clear();
        Refresh();
    }

    private void Select(CaptureAction action)
    {
        if (List.SelectedItems.Count == 1 && List.SelectedItem is RecentImage entry)
        {
            Choice = (entry, action);
            DialogResult = true;
        }
    }

    private void PinClick(object sender, RoutedEventArgs e)
    {
        var selected = List.Items.Cast<RecentImage>().Where(item => List.SelectedItems.Contains(item)).ToArray();
        if (selected.Length == 0) return;
        if (!canPin(selected))
        {
            Status.Text = Ui.PinLimitReachedCloseAnExisting;
            return;
        }
        if (selected.Length == 1)
            Select(CaptureAction.Pin);
        else
        {
            Batch = selected;
            DialogResult = true;
        }
    }

    private void OcrClick(object sender, RoutedEventArgs e)
    {
        if (readingText || !IsVisible || !Ocr.IsEnabled ||
            List.SelectedItems.Count != 1 || List.SelectedItem is not RecentImage entry) return;

        // Keep this gallery and its uncommitted name, preview and scroll positions alive.
        var focus = Keyboard.FocusedElement is UIElement element && GetWindow(element) == this ? element : Ocr;
        readingText = true;
        try { OcrRequested?.Invoke(entry.Image); }
        finally
        {
            readingText = false;
            if (IsVisible && !lifetime.IsCancellationRequested) focus.Focus();
        }
    }

    private void CopyClick(object sender, RoutedEventArgs e) => Select(CaptureAction.Copy);
    private void SaveClick(object sender, RoutedEventArgs e) => Select(CaptureAction.Save);
    private void EditClick(object sender, RoutedEventArgs e) => Select(CaptureAction.Edit);

    private async Task Apply(Func<CancellationToken, RecentImage[]?> operation)
    {
        var token = lifetime.Token;
        Panel.IsEnabled = false;
        Status.Text = Ui.WorkingDialog;
        try
        {
            var result = await Task.Run(() => operation(token), token);
            if (token.IsCancellationRequested) return;
            if (result != null)
            {
                List.ItemsSource = null;
                recent.Restore(result);
                ResetFilters();
                Refresh();
            }
            Status.Text = Ui.Done;
        }
        catch (Exception)
        {
            Status.Text = Ui.CouldNotCompleteCheckLocalStorage;
        }
        finally { Panel.IsEnabled = true; }
    }

    private async void SnapshotClick(object sender, RoutedEventArgs e)
    {
        if (!Confirm(Ui.StoreTheseImagesOnDiskFor)) return;
        var items = recent.Entries.ToArray();
        await Apply(token => { archive.Save(items, token); return null; });
    }

    internal Task Replace(bool importing, Func<CancellationToken, RecentImage[]> read)
    {
        string prompt = importing ? Ui.ImportLegacyList : Ui.RestoreSnapshotList;
        string limit = Ui.Chinese ? $"\n最多载入最新的 {recent.Limit} 张图片。" :
            $"\nLoad up to the {recent.Limit} newest images.";
        return ConfirmRemoval(prompt + ListSummary() + limit) ? Apply(read) : Task.CompletedTask;
    }

    private async void RestoreClick(object sender, RoutedEventArgs e) => await Replace(false, archive.Load);

    private async void DeleteClick(object sender, RoutedEventArgs e)
    {
        if (!Confirm(Ui.DeleteTheEncryptedSnapshotOnDisk)) return;
        await Apply(token => { token.ThrowIfCancellationRequested(); archive.Delete(); return null; });
    }

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Ui.LegacyRecentImagesIndexJson, AddToRecent = false };
        if (dialog.ShowDialog(this) != true) return;
        string index = dialog.FileName;
        int limit = recent.Limit;
        await Replace(true, token => RecentArchive.Legacy(index, limit, token));
    }
}
