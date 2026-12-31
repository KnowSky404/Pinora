using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class RecentMetadataSelectionTests
{
    private static RecentImage Item(byte shade, bool starred = false, string name = "same")
    {
        var source = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null,
            new byte[] { shade, 20, 40, 255 }, 4);
        source.Freeze();
        return new(source, new DateTime(2026, 12, 20)) { Name = name, Starred = starred };
    }

    private static RecentImages History(params RecentImage[] items)
    {
        var history = new RecentImages();
        history.Configure(true, 20);
        history.Restore(items);
        return history;
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static void Press(Key key)
    {
        foreach (var phase in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.PreviewKeyUpEvent })
        {
            var target = Assert.IsAssignableFrom<UIElement>(Keyboard.FocusedElement);
            InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = phase, Source = target });
        }
    }

    [Fact]
    public Task StarKeepsAnUnsubmittedNameAndZoomPositionUntilRename() => StaThread.Run(() =>
    {
        var large = new RecentImage(new Whiteboard(60, 1800, false).Create(), DateTime.Today) { Name = "same" };
        var history = History(Item(1), large, Item(3));
        long revision = history.Revision, pixels = history.Pixels;
        var gallery = new RecentWindow(history) { Width = 640, Height = 510 };
        try
        {
            gallery.Show();
            gallery.List.SelectedItem = large;
            gallery.EntryName.Text = "  work in progress  ";
            gallery.EntryName.Select(2, 4);
            gallery.Actual.IsChecked = true;
            Click(gallery.Actual);
            StaThread.Until(() => gallery.Viewport.ScrollableHeight > 80);
            gallery.Viewport.ScrollToVerticalOffset(72);
            StaThread.Until(() => gallery.Viewport.VerticalOffset > 0);
            double offset = gallery.Viewport.VerticalOffset;

            foreach (bool star in new[] { true, false })
            {
                Click(gallery.Star);
                gallery.UpdateLayout();
                Assert.Same(history.Entries[1], gallery.List.SelectedItem);
                Assert.Same(large.Image, gallery.Preview.Source);
                Assert.Equal(star, history.Entries[1].Starred);
                Assert.Equal(star, gallery.Details.Text.StartsWith('★'));
                Assert.Equal("same", history.Entries[1].Name);
                Assert.Equal("  work in progress  ", gallery.EntryName.Text);
                Assert.Equal("work", gallery.EntryName.SelectedText);
                Assert.Equal(offset, gallery.Viewport.VerticalOffset);
            }
            Click(gallery.Rename);
            gallery.UpdateLayout();
            Assert.Equal("work in progress", history.Entries[1].Name);
            Assert.Equal(history.Entries[1].Name, gallery.EntryName.Text);
            Assert.Same(history.Entries[1], gallery.List.SelectedItem);
            Assert.Equal(offset, gallery.Viewport.VerticalOffset);
            Assert.Equal(revision + 3, history.Revision);
            Assert.Equal(pixels, history.Pixels);
        }
        finally { gallery.Close(); }
    });

    [Fact]
    public Task MixedStarsKeepTheNoncontiguousBatchAndOutputItInViewOrder() => StaThread.Run(() =>
    {
        var a = Item(1, true);
        var b = Item(2);
        var c = Item(3);
        var hidden = Item(4, name: "other");
        var history = History(a, b, hidden, c);
        long revision = history.Revision;
        int attempts = 0;
        var gallery = new RecentWindow(history, selected =>
        {
            Assert.Equal(new[] { history.Entries[3], history.Entries[0] }, selected);
            return ++attempts == 2;
        });
        var visit = gallery.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                gallery.Query.Text = "same";
                gallery.List.SelectedItems.Add(c);
                gallery.Sort.SelectedIndex = (int)RecentSort.Oldest;
                Assert.Same(a.Image, gallery.Preview.Source);
                Click(gallery.Star);
                Assert.Equal(revision + 1, history.Revision);
                Assert.True(history.Entries[0].Starred && history.Entries[3].Starred);
                Assert.Same(b, history.Entries[1]);
                Assert.Same(hidden, history.Entries[2]);
                Assert.Same(a.Image, gallery.Preview.Source);
                Assert.False(gallery.Edit.IsEnabled);
                Assert.Equal(2, gallery.List.SelectedItems.Count);
                Click(gallery.Pin);
                Assert.Null(gallery.Batch);
                Assert.Equal(Ui.PinLimitReachedCloseAnExisting, gallery.Status.Text);
                Click(gallery.Star);
                Assert.Equal(revision + 3, history.Revision);
                Assert.False(history.Entries[0].Starred || history.Entries[3].Starred);
                Assert.Equal(2, gallery.List.SelectedItems.Count);
                Assert.Same(a.Image, gallery.Preview.Source);
                Click(gallery.Pin);
            }
            finally { if (gallery.IsVisible) gallery.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        var result = gallery.ShowDialog();
        visit.Task.GetAwaiter().GetResult();
        Assert.True(result);
        Assert.Equal(2, attempts);
        Assert.Null(gallery.Choice);
        var batch = Assert.IsType<RecentImage[]>(gallery.Batch);
        Assert.Same(history.Entries[3], batch[0]);
        Assert.Same(history.Entries[0], batch[1]);
        Assert.Equal(new[] { c.Image, a.Image }, batch.Select(item => item.Image));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task WhenMetadataHidesSelectionNoCommandCanTargetANeighbour(bool unstar) => StaThread.Run(() =>
    {
        var next = Item(2, true);
        var history = History(Item(1, true), next, Item(3, true));
        var gallery = new RecentWindow(history, _ => throw new InvalidOperationException());
        try
        {
            gallery.Show();
            Assert.True(gallery.Activate());
            if (unstar)
            {
                gallery.StarredOnly.IsChecked = true;
                gallery.StarredOnly.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                gallery.List.SelectedItems.Add(history.Entries[2]);
                Click(gallery.Star);
            }
            else
            {
                gallery.Query.Text = "same";
                gallery.List.Focus();
                Assert.True(gallery.List.IsKeyboardFocusWithin);
                Press(Key.F2);
                Assert.Same(gallery.EntryName, Keyboard.FocusedElement);
                gallery.EntryName.Text = "new name";
                Press(Key.Enter);
                Assert.Equal("new name", history.Entries[0].Name);
            }
            gallery.UpdateLayout();
            Assert.Same(next, gallery.List.Items[0]);
            Assert.Empty(gallery.List.SelectedItems);
            Assert.Null(gallery.Preview.Source);
            Assert.Empty(gallery.EntryName.Text);
            Assert.False(gallery.Pin.IsEnabled || gallery.Copy.IsEnabled || gallery.Remove.IsEnabled);
            gallery.List.Focus();
            Assert.True(gallery.List.IsKeyboardFocusWithin);
            Press(Key.Delete);
            Assert.Empty(gallery.List.SelectedItems);
            Assert.Equal(3, history.Entries.Count);
            Click(gallery.Pin);
            Click(gallery.Remove);
            Assert.Equal(3, history.Entries.Count);
            Assert.Same(next, history.Entries[1]);
            Assert.Null(gallery.Choice);
            Assert.Null(gallery.Batch);
            gallery.List.SelectedItem = next;
            Assert.True(gallery.Copy.IsEnabled);
            Assert.Same(next.Image, gallery.Preview.Source);
        }
        finally { gallery.Close(); }
    });
}
