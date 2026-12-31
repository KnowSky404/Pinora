using System.Windows;
using System.Windows.Controls;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class RecentSortSelectionTests
{
    private static RecentImage Item(int height, string name = "same") =>
        new(new Whiteboard(60, height, false).Create(), new DateTime(2026, 12, 20)) { Name = name };

    private static RecentImages History(params RecentImage[] items)
    {
        var history = new RecentImages();
        history.Configure(true, 20);
        history.Restore(items);
        return history;
    }

    [Fact]
    public Task ReorderingKeepsTheExactImageNameDraftAndScrolledPreview() => StaThread.Run(() =>
    {
        var image = Item(1800);
        var history = History(Item(1800), Item(100), image, Item(50));
        var original = history.Entries.ToArray();
        long revision = history.Revision;
        var gallery = new RecentWindow(history) { Width = 640, Height = 510 };
        try
        {
            gallery.Show();
            gallery.List.SelectedItem = image;
            gallery.EntryName.Text = "work in progress";
            gallery.Actual.IsChecked = true;
            gallery.Actual.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            StaThread.Until(() => gallery.Viewport.ScrollableHeight > 80);
            gallery.Viewport.ScrollToVerticalOffset(72);
            StaThread.Until(() => gallery.Viewport.VerticalOffset > 0);
            double offset = gallery.Viewport.VerticalOffset;

            foreach (var sort in new[] { RecentSort.Oldest, RecentSort.Smallest, RecentSort.Largest, RecentSort.Latest })
            {
                gallery.Sort.SelectedIndex = (int)sort;
                gallery.UpdateLayout();
                var expected = history.Filter("", RecentShape.All, sort);
                Assert.Equal(expected, gallery.List.Items.Cast<RecentImage>());
                Assert.Equal(Array.IndexOf(expected, image), gallery.List.SelectedIndex);
                Assert.Same(image, gallery.List.SelectedItem);
                Assert.Same(image.Image, gallery.Preview.Source);
                Assert.Equal(offset, gallery.Viewport.VerticalOffset);
                Assert.Equal("work in progress", gallery.EntryName.Text);
                Assert.True(gallery.Copy.IsEnabled);
            }
            Assert.Equal(original, history.Entries);
            Assert.Equal(revision, history.Revision);
            Assert.Equal("same", image.Name);
        }
        finally { gallery.Close(); }
    });

    [Fact]
    public Task FilteredBatchKeepsItsPreviewAndUsesTheNewVisibleOrder() => StaThread.Run(() =>
    {
        var first = Item(150);
        var last = Item(25);
        var hidden = Item(80, "hidden");
        var history = History(first, hidden, Item(100), last);
        var requested = Array.Empty<RecentImage>();
        var gallery = new RecentWindow(history, items => { requested = items; return false; });
        try
        {
            gallery.Query.Text = "same";
            gallery.List.SelectedItems.Add(last);
            var preview = gallery.Preview.Source;
            gallery.Sort.SelectedIndex = (int)RecentSort.Smallest;
            Assert.Same(first.Image, preview);
            Assert.Same(preview, gallery.Preview.Source);
            Assert.Equal(2, gallery.List.SelectedItems.Count);
            Assert.False(gallery.Copy.IsEnabled);
            Assert.False(gallery.Edit.IsEnabled);
            Assert.DoesNotContain(hidden, gallery.List.Items.Cast<RecentImage>());
            gallery.Pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(new[] { last, first }, requested);
            Assert.Null(gallery.Batch);
            gallery.Query.Text = "hidden";
            Assert.Same(hidden, Assert.Single(gallery.List.SelectedItems.Cast<RecentImage>()));
            Assert.Same(hidden.Image, gallery.Preview.Source);
        }
        finally { gallery.Close(); }
    });

    [Fact]
    public Task SortingNothingSelectedCannotEnableActionsOrRemoveAnImage() => StaThread.Run(() =>
    {
        var history = History(Item(30), Item(60));
        long revision = history.Revision;
        var gallery = new RecentWindow(history);
        try
        {
            gallery.List.UnselectAll();
            gallery.Sort.SelectedIndex = (int)RecentSort.Oldest;
            Assert.Same(history.Entries[1], gallery.List.Items[0]);
            Assert.Empty(gallery.List.SelectedItems);
            Assert.Null(gallery.Preview.Source);
            Assert.False(gallery.Remove.IsEnabled);
            Assert.False(gallery.Pin.IsEnabled);
            gallery.Remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(revision, history.Revision);
            gallery.Query.Text = "absent";
            gallery.Sort.SelectedIndex = (int)RecentSort.Largest;
            Assert.Empty(gallery.List.Items);
            Assert.Null(gallery.List.SelectedItem);
            gallery.ResetEmpty.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(history.Entries[0], gallery.List.SelectedItem);
        }
        finally { gallery.Close(); }
    });
}
