using System;
using System.Windows;
using System.Windows.Controls;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal partial class RecentWindow : Window
{
    private readonly RecentImages recent;
    public (RecentImage Item, CaptureAction Action)? Choice { get; private set; }

    internal RecentWindow(RecentImages recent)
    {
        this.recent = recent;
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
}
