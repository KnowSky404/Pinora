using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class RecentReplacementTests
{
    private static RecentImage Item(string name, bool starred = false) =>
        new(new Whiteboard(32, 16, false).Create(), DateTime.Today) { Name = name, Starred = starred };

    private static RecentImages History()
    {
        var history = new RecentImages();
        history.Configure(true, 4);
        history.Restore([Item("visible"), Item("private-label", true), Item("other")]);
        return history;
    }

    private static void Replace(RecentWindow gallery, bool importing, Func<CancellationToken, RecentImage[]> read)
    {
        var task = gallery.Dispatcher.InvokeAsync<Task>(() => gallery.Replace(importing, read)).Task.Unwrap();
        StaThread.Until(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task DeclinedReplacementExplainsHiddenEntriesAndCacheWithoutReading(string locale) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var history = History();
        var original = history.Entries.ToArray();
        long revision = history.Revision;
        var slot = new WindowsSecret("recent replacement test", new Uri($"https://example.invalid/{Guid.NewGuid():N}"));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var cache = new AutoHistory(slot);
            Assert.True(cache.EnableOrMove(folder.FullName, original, history.Limit, default));
            var file = Assert.Single(folder.GetFiles()).FullName;
            var encrypted = File.ReadAllBytes(file);
            var prompts = new List<string>();
            var gallery = new RecentWindow(history, automatic: cache)
            {
                ConfirmAction = text => { prompts.Add(text); return false; }
            };
            try
            {
                gallery.Show();
                gallery.Query.Text = "visible";
                Assert.Single(gallery.List.Items.Cast<RecentImage>());
                int reads = 0;
                foreach (bool importing in new[] { false, true })
                {
                    prompts.Clear();
                    Replace(gallery, importing, _ => { reads++; return []; });
                    string prompt = Assert.Single(prompts);
                    string source = importing ? (Ui.Chinese ? "旧版" : "legacy") : (Ui.Chinese ? "快照" : "snapshot");
                    Assert.Contains(source, prompt, StringComparison.OrdinalIgnoreCase);
                    foreach (string word in Ui.Chinese ? new[] { "张", "星标", "隐藏", "自动暂存" }
                                                       : new[] { "starred", "hidden", "automatic cache" })
                        Assert.Contains(word, prompt, StringComparison.OrdinalIgnoreCase);
                    foreach (string count in new[] { "3", "1", "2", "4" }) Assert.Contains(count, prompt);
                    Assert.DoesNotContain(folder.FullName, prompt);
                    Assert.DoesNotContain("private-label", prompt);
                    Assert.Equal(0, reads);
                    Assert.Equal(revision, history.Revision);
                    Assert.Equal(original, history.Entries);
                    Assert.Equal("visible", gallery.Query.Text);
                    Assert.Equal(encrypted, File.ReadAllBytes(file));
                }
            }
            finally { gallery.Close(); }
        }
        finally
        {
            try { slot.Forget(); }
            finally { folder.Delete(true); }
        }
    });

    [Theory]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", true)]
    [InlineData("zh-CN", false)]
    [InlineData("en-US", false)]
    public Task DeclinedRemovalReportsCacheProblemsAndPreservesDraft(string locale, bool pending) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var history = History();
        var original = history.Entries.ToArray();
        long revision = history.Revision;
        var slot = new WindowsSecret("recent removal test", new Uri($"https://example.invalid/{Guid.NewGuid():N}"));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var cache = new AutoHistory(slot);
            Assert.True(cache.EnableOrMove(folder.FullName, original, history.Limit, default));
            string file = Assert.Single(folder.GetFiles()).FullName;
            if (pending)
                Assert.Throws<OperationCanceledException>(() => cache.Save([], history.Limit, new(true)));
            else
            {
                File.WriteAllBytes(file, [1, 2, 3]);
                cache = new AutoHistory(slot);
                Assert.Throws<CryptographicException>(() => cache.Open(default));
            }
            var bytes = File.ReadAllBytes(file);
            var prompts = new List<string>();
            var gallery = new RecentWindow(history, automatic: cache)
            {
                ConfirmAction = text => { prompts.Add(text); return false; }
            };
            try
            {
                gallery.Show();
                gallery.Query.Text = "i";
                gallery.Sort.SelectedIndex = 1;
                Assert.Equal(2, gallery.List.Items.Count);
                Assert.True(gallery.EntryName.IsEnabled);
                gallery.EntryName.Text = "private draft";
                int reads = 0;
                Decline(() => gallery.Clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
                Decline(() => gallery.Limit.SelectedItem = 1);
                foreach (bool importing in new[] { false, true })
                    Decline(() => Replace(gallery, importing, _ => { reads++; return []; }));
                gallery.List.SelectAll();
                Decline(() => gallery.Remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));

                void Decline(Action request)
                {
                    var selected = gallery.List.SelectedItems.Cast<RecentImage>().ToArray();
                    string draft = gallery.EntryName.Text;
                    prompts.Clear();
                    request();
                    string prompt = Assert.Single(prompts);
                    Assert.Contains(pending ? Ui.CacheUnsaved : Ui.AutoHistoryFailure, prompt);
                    if (!pending)
                    {
                        Assert.Contains(Ui.Chinese ? "磁盘" : "disk", prompt);
                        Assert.Contains(Ui.Chinese ? "原暂存目录" : "original folder", prompt);
                        Assert.Contains(Ui.Chinese ? "重启 Pinora" : "restart Pinora", prompt);
                    }
                    Assert.DoesNotContain(Ui.Chinese ? "自动暂存也会同步更新" : "The automatic cache will also be updated", prompt);
                    Assert.Contains(Ui.Chinese ? "已保存的文件、手动快照、贴图和剪贴板不受影响" :
                        "Saved files, manual snapshots, pins and the clipboard are unaffected", prompt);
                    Assert.DoesNotContain(folder.FullName, prompt);
                    foreach (var item in original) Assert.DoesNotContain(item.Name, prompt);
                    Assert.DoesNotContain("private draft", prompt);
                    Assert.Equal(0, reads);
                    Assert.Equal((pending, !pending), (cache.PendingSave, cache.Failed));
                    Assert.Equal(bytes, File.ReadAllBytes(file));
                    Assert.Equal(original, history.Entries);
                    Assert.Equal(revision, history.Revision);
                    Assert.Equal(4, history.Limit);
                    Assert.Equal(history.Limit, gallery.Limit.SelectedItem);
                    Assert.Equal("i", gallery.Query.Text);
                    Assert.Equal(1, gallery.Sort.SelectedIndex);
                    Assert.Equal(selected, gallery.List.SelectedItems.Cast<RecentImage>());
                    Assert.Equal(draft, gallery.EntryName.Text);
                }
            }
            finally { gallery.Close(); }
        }
        finally
        {
            try { slot.Forget(); }
            finally { folder.Delete(true); }
        }
    });

    [Fact]
    public Task DisablingOnlyAsksWhenThereIsSomethingToLose() => StaThread.Run(() =>
    {
        var history = History();
        int prompts = 0;
        var gallery = new RecentWindow(history) { ConfirmAction = _ => { prompts++; return true; } };
        try
        {
            gallery.Show();
            gallery.Query.Text = "no-match";
            foreach (bool enabled in new[] { false, true, false })
            {
                gallery.Keep.IsChecked = enabled;
                gallery.Keep.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(enabled, history.Enabled);
                Assert.Empty(history.Entries);
                Assert.Empty(gallery.Query.Text);
                Assert.Equal(1, prompts);
            }
        }
        finally { gallery.Close(); }
    });

    [Fact]
    public Task OnlySuccessfulReadResetsFiltersAndAppliesLimit() => StaThread.Run(() =>
    {
        var history = History();
        var original = history.Entries.ToArray();
        long revision = history.Revision;
        var gallery = new RecentWindow(history) { ConfirmAction = _ => true };
        try
        {
            gallery.Show();
            gallery.Query.Text = "private-label";
            gallery.StarredOnly.IsChecked = true;
            gallery.Shape.SelectedIndex = 1;
            gallery.Sort.SelectedIndex = 1;
            Replace(gallery, false, _ => throw new InvalidDataException());
            Assert.Equal(Ui.CouldNotCompleteCheckLocalStorage, gallery.Status.Text);
            Assert.Equal(original, history.Entries);
            Assert.Equal(revision, history.Revision);
            Assert.Equal("private-label", gallery.Query.Text);
            Assert.True(gallery.StarredOnly.IsChecked);
            Assert.Equal((1, 1), (gallery.Shape.SelectedIndex, gallery.Sort.SelectedIndex));

            var culture = new CultureInfo("ar-SA", false);
            culture.DateTimeFormat.Calendar = new UmAlQuraCalendar();
            CultureInfo.CurrentCulture = culture;
            var first = Item("new", true) with { Created = new DateTime(2100, 6, 15) };
            RecentImage[] loaded = [first, Item("two"), Item("three"), Item("four"), Item("old")];
            Replace(gallery, true, _ => loaded);
            Assert.Equal(Ui.Done, gallery.Status.Text);
            Assert.Equal(loaded.Take(4), history.Entries);
            Assert.Equal(loaded.Take(4), gallery.List.Items.Cast<RecentImage>());
            Assert.True(history.Revision > revision);
            Assert.Empty(gallery.Query.Text);
            Assert.False(gallery.StarredOnly.IsChecked);
            Assert.Equal((0, 0), (gallery.Shape.SelectedIndex, gallery.Sort.SelectedIndex));
            gallery.Query.Text = "2100-06-15";
            Assert.Same(first, Assert.Single(gallery.List.Items.Cast<RecentImage>()));
        }
        finally { gallery.Close(); }
    });

    [Fact]
    public Task DecliningDisableKeepsSessionAndClosingDuringReadIgnoresLateResult() => StaThread.Run(() =>
    {
        var history = History();
        long revision = history.Revision;
        var original = history.Entries.ToArray();
        int prompts = 0;
        var gallery = new RecentWindow(history) { ConfirmAction = _ => ++prompts > 1 };
        try
        {
            gallery.Show();
            gallery.Query.Text = "visible";
            gallery.Keep.IsChecked = false;
            gallery.Keep.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, prompts);
            Assert.True(gallery.Keep.IsChecked);
            Assert.True(history.Enabled);
            Assert.Equal(revision, history.Revision);
            Assert.Equal("visible", gallery.Query.Text);

            CancellationToken observed = default;
            Replace(gallery, false, token =>
            {
                observed = token;
                gallery.Dispatcher.Invoke(gallery.Close);
                return [];
            });
            Assert.True(observed.IsCancellationRequested);
            Assert.Equal(original, history.Entries);
            Assert.Equal(revision, history.Revision);
            Assert.Equal("visible", gallery.Query.Text);
        }
        finally { if (gallery.IsVisible) gallery.Close(); }
    });
}
