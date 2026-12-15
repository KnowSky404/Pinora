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
    private readonly AutoHistory? automatic;
    private bool changingStorage;
    private readonly CancellationTokenSource lifetime = new();
    private readonly RecentArchive archive = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pinora Native", "History"));
    public (RecentImage Item, CaptureAction Action)? Choice { get; private set; }

    private readonly Func<RecentImage[], bool> canPin;
    public RecentImage[]? Batch { get; private set; }

    internal RecentWindow(RecentImages recent, Func<RecentImage[], bool>? canPin = null, AutoHistory? automatic = null)
    {
        this.recent = recent;
        this.automatic = automatic;
        Closing += (_, e) => { if (changingStorage && !Dispatcher.HasShutdownStarted) e.Cancel = true; };
        this.canPin = canPin ?? (_ => true);
        Closed += (_, _) => lifetime.Cancel();
        InitializeComponent();
        DialogLayout.Track(this, HeaderScroll);
        Shape.ItemsSource = Ui.Chinese ? new[] { "全部方向", "横图", "竖图", "方图" } :
            new[] { "All shapes", "Landscape", "Portrait", "Square" };
        Sort.ItemsSource = Ui.Chinese ? new[] { "最新优先", "最早优先", "像素从多到少", "像素从少到多" } :
            new[] { "Newest first", "Oldest first", "Largest first", "Smallest first" };
        Shape.SelectedIndex = Sort.SelectedIndex = 0;
        CommandIcon.Apply(Reset, "\uE72C", Ui.Chinese ? "重置搜索与排序" : "Reset search and sort");
        CommandIcon.Apply(Rename, "\uE73E", Ui.SessionHint);
        Query.TextChanged += (_, _) => Refresh();
        Shape.SelectionChanged += (_, _) => Refresh();
        Sort.SelectionChanged += (_, _) => Refresh();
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

    private void Refresh(int selected = 0)
    {
        var visible = recent.Filter(Query.Text, (RecentShape)Shape.SelectedIndex, (RecentSort)Sort.SelectedIndex, StarredOnly.IsChecked == true);
        List.ItemsSource = visible;
        List.SelectedIndex = Math.Min(selected, visible.Length - 1);
        if (List.SelectedItem != null)
            List.ScrollIntoView(List.SelectedItem);
        Limit.IsEnabled = recent.Enabled;
        UpdateStorage();
        Usage.Text = Ui.Chinese ? $"{recent.Entries.Count} / {recent.Limit} 张 · {recent.Pixels:N0} / {RecentImages.Capacity:N0} 像素" :
            $"{recent.Entries.Count} of {recent.Limit} images · {recent.Pixels:N0} of {RecentImages.Capacity:N0} pixels";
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

    private void UpdatePreview()
    {
        if (Status.Text == Ui.PinLimitReachedCloseAnExisting) Status.Text = "";
        int n = List.SelectedItems.Count;
        var entry = List.SelectedItem as RecentImage;
        Preview.Source = entry?.Image;
        Details.Text = entry?.Label ?? "";
        Details.ToolTip = entry?.Label;
        Count.Text = Ui.Chinese ? $"{List.Items.Count} 张结果 · 已选 {n} 张" : $"{List.Items.Count} results · {n} selected";
        Actual.IsEnabled = entry != null;
        Star.IsEnabled = n > 0;
        bool removeStar = n > 0 && List.SelectedItems.Cast<RecentImage>().All(item => item.Starred);
        CommandIcon.Apply(Star, removeStar ? "\uE735" : "\uE734", removeStar
            ? (Ui.Chinese ? "取消星标" : "Unstar selected") : (Ui.Chinese ? "添加星标" : "Star selected"));
        EntryName.IsEnabled = Rename.IsEnabled = n == 1;
        EntryName.Text = n == 1 ? entry?.Name ?? "" : "";
        UpdateZoom();
        Empty.Text = entry != null ? "" : !recent.Enabled ? Ui.HistoryIsOff :
            recent.Entries.Count == 0 ? Ui.NoRecentOutputsYet :
            List.Items.Count == 0 ? (Ui.Chinese ? "没有匹配图片，请重置筛选。" : "No matches. Reset filters.") :
            (Ui.Chinese ? "请选择图片" : "Select an image");
        Clear.IsEnabled = Snapshot.IsEnabled = recent.Entries.Count > 0;
        Restore.IsEnabled = Import.IsEnabled = recent.Enabled;
        SelectVisible.IsEnabled = List.Items.Count > 0;
        Remove.IsEnabled = Pin.IsEnabled = n > 0;
        Copy.IsEnabled = Edit.IsEnabled = Save.IsEnabled = Ocr.IsEnabled = n == 1;
        Pin.Content = n > 1 ? $"{Ui.Pin} ({n})" : Ui.Pin;
        Remove.Content = n > 1 ? $"{Ui.Remove} ({n})" : Ui.Remove;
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
        StorageState.Text = automatic.Failed ? Ui.AutoHistoryFailure : on
            ? (Ui.Chinese ? "自动加密暂存已开启，重启后自动恢复。目录 " : "Encrypted cache on. Restores on restart. Folder ") + automatic.Folder
            : (Ui.Chinese ? "默认关闭。勾选记住输出图片后可启用跨会话暂存。" : "Off by default. Enable session history first.");
        StorageNotice.Text = on ? (Ui.Chinese ? "移除、清空或降低上限也会更新磁盘暂存。手动快照独立保留。" :
            "Removing images, clearing or lowering the limit also updates the cache. Manual snapshots stay separate.") : Ui.KeepsTheImageSentToCopy;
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
            : (Ui.Chinese ? "将完整列表（含名称和星标）及后续输出加密暂存到以下目录，并在下次截图或打开历史时恢复？清空和移除也会同步。迁移成功后将删除旧暂存。同步目录可能上传文件。" :
                "Cache the entire list (including names and stars) and future outputs here, encrypted, and restore on next capture or history access? Removals sync too. A successful move deletes the previous cache. Synced folders may upload files.") + "\n\n" + folder;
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
        catch (Exception) { Status.Text = Ui.AutoHistoryFailure; }
        finally
        {
            changingStorage = false;
            Panel.IsEnabled = true;
            UpdateStorage();
        }
    }

    private void Configure(object sender, RoutedEventArgs e)
    {
        if (Limit.SelectedItem is not int count) return;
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
        Refresh(List.SelectedIndex);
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
        Refresh(List.SelectedIndex);
    }
    private void SelectVisibleClick(object sender, RoutedEventArgs e) => List.SelectAll();
    private void LimitChanged(object sender, SelectionChangedEventArgs e) => Configure(sender, e);
    private void SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePreview();

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (!Panel.IsEnabled) return;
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
        else if (!List.IsKeyboardFocusWithin || e.IsRepeat)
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

    private bool Confirm(string prompt) => MessageBox.Show(this, prompt, Title, MessageBoxButton.YesNo,
        MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        var selected = List.SelectedItems.Cast<RecentImage>().ToArray();
        if (selected.Length == 0 || selected.Length > 1 && !Confirm(Ui.Chinese ?
            $"从本次会话移除选中的 {selected.Length} 张图片？" : $"Remove {selected.Length} selected images from this session?"))
            return;
        int index = List.SelectedIndex;
        recent.RemoveSelected(selected);
        Refresh(index);
    }

    private void ClearClick(object sender, RoutedEventArgs e)
    {
        if (!Confirm(Ui.Chinese ? $"清空本次会话的全部 {recent.Entries.Count} 张图片，包括未显示的图片？" :
            $"Clear all {recent.Entries.Count} images from this session, including hidden results?")) return;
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

    private void OcrClick(object sender, RoutedEventArgs e) => Select(CaptureAction.Ocr);
    private void CopyClick(object sender, RoutedEventArgs e) => Select(CaptureAction.Copy);
    private void SaveClick(object sender, RoutedEventArgs e) => Select(CaptureAction.Save);
    private void EditClick(object sender, RoutedEventArgs e) => Select(CaptureAction.Edit);

    private async Task Apply(string prompt, Func<CancellationToken, RecentImage[]?> operation)
    {
        if (MessageBox.Show(this, prompt, Title, MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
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
        var items = recent.Entries.ToArray();
        await Apply(Ui.StoreTheseImagesOnDiskFor,
            token => { archive.Save(items, token); return null; });
    }

    private async void RestoreClick(object sender, RoutedEventArgs e) =>
        await Apply(Ui.ReplaceThisSessionListWithThe, archive.Load);

    private async void DeleteClick(object sender, RoutedEventArgs e) =>
        await Apply(Ui.DeleteTheEncryptedSnapshotOnDisk,
            token => { token.ThrowIfCancellationRequested(); archive.Delete(); return null; });

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Ui.LegacyRecentImagesIndexJson };
        if (dialog.ShowDialog(this) != true) return;
        string index = dialog.FileName;
        int limit = recent.Limit;
        await Apply(Ui.ReadIndexedPNGsFromThisFolder,
            token => RecentArchive.Legacy(index, limit, token));
    }
}
