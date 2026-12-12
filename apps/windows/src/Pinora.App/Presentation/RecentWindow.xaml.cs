using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System;
using System.Windows;
using System.Windows.Controls;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal partial class RecentWindow : Window
{
    private readonly RecentImages recent;
    private readonly CancellationTokenSource lifetime = new();
    private readonly RecentArchive archive = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pinora Native", "History"));
    public (RecentImage Item, CaptureAction Action)? Choice { get; private set; }

    internal RecentWindow(RecentImages recent)
    {
        this.recent = recent;
        Closed += (_, _) => lifetime.Cancel();
        InitializeComponent();
        Keep.IsChecked = recent.Enabled;
        Limit.ItemsSource = System.Linq.Enumerable.Range(1, 20);
        Limit.SelectedItem = recent.Limit;
        Refresh();
    }

    private void Refresh(int selected = 0)
    {
        List.ItemsSource = null;
        List.ItemsSource = recent.Entries;
        List.SelectedIndex = Math.Min(selected, recent.Entries.Count - 1);
        Limit.IsEnabled = recent.Enabled;
        Usage.Text = $"{recent.Entries.Count} of {recent.Limit} images · {recent.Pixels:N0} of {RecentImages.Capacity:N0} pixels";
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        var entry = List.SelectedItem as RecentImage;
        Preview.Source = entry?.Image;
        Empty.Text = entry != null ? "" : recent.Enabled ? "No recent outputs yet." : "History is off.";
        Clear.IsEnabled = recent.Entries.Count > 0;
        Snapshot.IsEnabled = Clear.IsEnabled;
        Restore.IsEnabled = Import.IsEnabled = recent.Enabled;
        Remove.IsEnabled = Copy.IsEnabled = Edit.IsEnabled = Save.IsEnabled = Pin.IsEnabled = entry != null;
    }

    private void Configure(object sender, RoutedEventArgs e)
    {
        if (Limit.SelectedItem is int count)
        {
            List.ItemsSource = null;
            recent.Configure(Keep.IsChecked == true, count);
            Refresh();
        }
    }

    private void LimitChanged(object sender, SelectionChangedEventArgs e) => Configure(sender, e);
    private void SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePreview();

    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        int index = List.SelectedIndex;
        if (index >= 0)
        {
            List.ItemsSource = null;
            recent.Remove(index);
            Refresh(index);
        }
    }

    private void ClearClick(object sender, RoutedEventArgs e)
    {
        List.ItemsSource = null;
        recent.Clear();
        Refresh();
    }

    private void Select(CaptureAction action)
    {
        if (List.SelectedItem is RecentImage entry)
        {
            Choice = (entry, action);
            DialogResult = true;
        }
    }

    private void CopyClick(object sender, RoutedEventArgs e) => Select(CaptureAction.Copy);
    private void SaveClick(object sender, RoutedEventArgs e) => Select(CaptureAction.Save);
    private void PinClick(object sender, RoutedEventArgs e) => Select(CaptureAction.Pin);
    private void EditClick(object sender, RoutedEventArgs e) => Select(CaptureAction.Edit);

    private async Task Apply(string prompt, Func<CancellationToken, RecentImage[]?> operation)
    {
        if (MessageBox.Show(this, prompt, Title, MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var token = lifetime.Token;
        Panel.IsEnabled = false;
        Status.Text = "Working…";
        try
        {
            var result = await Task.Run(() => operation(token), token);
            if (token.IsCancellationRequested) return;
            if (result != null)
            {
                List.ItemsSource = null;
                recent.Restore(result);
                Refresh();
            }
            Status.Text = "Done.";
        }
        catch (Exception)
        {
            Status.Text = "Could not complete. Check local storage, snapshot or legacy files.";
        }
        finally { Panel.IsEnabled = true; }
    }

    private async void SnapshotClick(object sender, RoutedEventArgs e)
    {
        var items = recent.Entries.ToArray();
        await Apply("Store these images on disk for this Windows account, replacing any previous snapshot?",
            token => { archive.Save(items, token); return null; });
    }

    private async void RestoreClick(object sender, RoutedEventArgs e) =>
        await Apply("Replace this session list with the saved snapshot up to the selected limit?", archive.Load);

    private async void DeleteClick(object sender, RoutedEventArgs e) =>
        await Apply("Delete the encrypted snapshot on disk? The session list will stay open.",
            token => { token.ThrowIfCancellationRequested(); archive.Delete(); return null; });

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Legacy recent images|index.json" };
        if (dialog.ShowDialog(this) != true) return;
        string index = dialog.FileName;
        int limit = recent.Limit;
        await Apply("Read indexed PNGs from this folder and replace the session list with the newest that fit? Original files are unchanged.",
            token => RecentArchive.Legacy(index, limit, token));
    }
}
