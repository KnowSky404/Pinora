using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class RecentGalleryTests
{
    private static RecentImages History()
    {
        var history = new RecentImages();
        history.Configure(true, 20);
        var date = new DateTime(2026, 12, 14, 16, 25, 30);
        history.Restore([
            new(new Whiteboard(120, 40, false).Create(), date) { Output = "复制" },
            new(new Whiteboard(20, 80, false).Create(), date.AddDays(-1)) { Output = "Save" },
            new(new Whiteboard(50, 50, false).Create(), date.AddDays(-2)) { Output = "Pin" }
        ]);
        return history;
    }

    [Fact]
    public Task SessionNamesAndStarsSurviveReuseAndClearOnDisable() => StaThread.Run(() =>
    {
        var history = History();
        var image = history.Entries[0].Image;
        var pixels = history.Pixels;
        var gallery = new RecentWindow(history);
        try
        {
            gallery.Show();
            gallery.EntryName.Text = "  版本对比  ";
            gallery.Rename.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            gallery.Query.Text = "版本 120x40";
            Assert.Same(image, gallery.Preview.Source);
            gallery.Star.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            gallery.Query.Clear();
            gallery.StarredOnly.IsChecked = true;
            gallery.StarredOnly.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Single(gallery.List.Items.Cast<RecentImage>());
            Assert.Equal("版本对比", gallery.EntryName.Text);
            gallery.Reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(3, gallery.List.Items.Count);
        }
        finally { gallery.Close(); }
        history.Remember(image);
        Assert.Equal(pixels, history.Pixels);
        var match = Assert.Single(history.Filter("版本", RecentShape.All, RecentSort.Latest, true));
        Assert.Same(image, match.Image);
        history.SetStarred(history.Entries, true);
        Assert.Equal(3, history.Filter("", RecentShape.All, RecentSort.Latest, true).Length);
        history.Configure(false, 5);
        history.Configure(true, 5);
        history.Remember(image);
        Assert.False(history.Entries[0].Starred);
        Assert.Empty(history.Entries[0].Name);
    });

    [Fact]
    public Task FiltersAndSortedRemovalKeepUnselectedEntriesAndPixelBudget() => StaThread.Run(() =>
    {
        var history = History();
        var first = history.Entries[0];
        Assert.Same(first, Assert.Single(history.Filter("复制 120×40 16:25", RecentShape.Landscape, RecentSort.Latest)));
        Assert.Empty(history.Filter("复制", RecentShape.Portrait, RecentSort.Latest));
        var saved = Assert.Single(history.Filter("save 2026-12-13", RecentShape.Portrait, RecentSort.Oldest));
        var square = Assert.Single(history.Filter("", RecentShape.Square, RecentSort.Latest));
        Assert.Equal(new[] { saved, square, first }, history.Filter("", RecentShape.All, RecentSort.Smallest));
        Assert.Same(first, history.Entries[0]);
        history.RemoveSelected([saved, square, saved]);
        Assert.Same(first, Assert.Single(history.Entries));
        Assert.Equal(4800L, history.Pixels);
    });

    [Fact]
    public Task SearchSelectAllAndRemoveOnlyAffectVisibleResults() => StaThread.Run(() =>
    {
        var history = History();
        var gallery = new RecentWindow(history, _ => false);
        try
        {
            gallery.Show();
            gallery.UpdateLayout();
            gallery.Query.Text = "save";
            Assert.Same(history.Entries[1].Image, gallery.Preview.Source);
            gallery.Actual.IsChecked = true;
            gallery.Actual.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(20 / VisualTreeHelper.GetDpi(gallery).DpiScaleX, gallery.Preview.Width, 3);
            gallery.Remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(2, history.Entries.Count);
            Assert.Null(gallery.Preview.Source);
            Assert.False(gallery.Edit.IsEnabled);
            gallery.Query.Text = "2026";
            gallery.List.SelectAll();
            Assert.False(gallery.Copy.IsEnabled);
            Assert.False(gallery.Ocr.IsEnabled);
            Assert.True(gallery.Pin.IsEnabled);
            gallery.Pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Null(gallery.Batch);
            Assert.NotEmpty(gallery.Status.Text);
            gallery.Shape.SelectedIndex = 1;
            Assert.Single(gallery.List.SelectedItems);
            Assert.True(gallery.Edit.IsEnabled);
            Assert.True(gallery.Ocr.IsEnabled);
        }
        finally { gallery.Close(); }
    });

    [Fact]
    public Task BatchUsesVisibleOrderAndRejectsOverflowBeforeOpeningAnyWindows() => StaThread.Run(() =>
    {
        var history = History();
        var pins = new PinWindows();
        var gallery = new RecentWindow(history, pins.CanAdd);
        gallery.Loaded += (_, _) => gallery.Dispatcher.InvokeAsync(() =>
        {
            gallery.Sort.SelectedIndex = 3;
            gallery.List.SelectAll();
            gallery.Pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        gallery.ShowDialog();
        var selected = Assert.IsType<RecentImage[]>(gallery.Batch);
        Assert.Equal(new long[] { 1600, 2500, 4800 }, selected.Select(i => i.Pixels));
        var point = NativeDesktop.CursorPosition();
        try
        {
            pins.AddBatch(selected, point);
            Assert.Equal(3, pins.Entries().Length);
            var tooMany = Enumerable.Repeat(selected[0], 10).ToArray();
            Assert.Throws<InvalidOperationException>(() => pins.AddBatch(tooMany, point));
            Assert.Equal(3, pins.Entries().Length);
            var large = new RecentImage(new Whiteboard(2000, 2000, false).Create(), DateTime.Now);
            Assert.False(pins.CanAdd(Enumerable.Repeat(large, 6).ToArray()));
        }
        finally { pins.CloseAll(); }
    });
}
