using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;
using Xunit.Abstractions;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinHistoryProbe(ITestOutputHelper log)
{
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    private static void Until(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(12);
        while (!condition() && DateTime.UtcNow < until)
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(condition());
    }

    [Fact]
    public Task HostedSyntheticPinCopyLeavesTheOnlyStarredRecordOnDisk() => StaThread.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" ||
            Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted" ||
            Environment.GetEnvironmentVariable("GITHUB_REPOSITORY") != "KnowSky404/Pinora") return;

        var folder = Directory.CreateTempSubdirectory();
        var slot = new WindowsSecret("isolated pin test", new Uri($"https://example.invalid/{Guid.NewGuid():N}"));
        var pins = new PinWindows();
        try
        {
            var stored = new RecentImage(new Whiteboard(16, 12, false).Create(), DateTime.Now)
                { Name = "before", Starred = true };
            var cache = new AutoHistory(slot);
            Assert.True(cache.EnableOrMove(folder.FullName, [stored], 1, default));
            var file = Assert.Single(folder.GetFiles());
            var original = File.ReadAllBytes(file.FullName);
            var errors = new List<Exception>();
            var controller = new CaptureController(pins, (_, error) => errors.Add(error), cache: cache);
            pins.Output = controller.PinOutput;
            var recent = controller.Recent;
            recent.Configure(true, 1);
            recent.Restore([stored]);
            long revision = recent.Revision;
            var source = new Whiteboard(240, 160, false).Create();
            var pin = pins.Add(source, NativeDesktop.CursorPosition());
            pin.EditPin();
            var editor = Assert.IsType<EditorWindow>(Assert.Single(pin.OwnedWindows.Cast<Window>()));
            var layer = editor.Layer;
            layer.Add(MarkTool.Redact, layer.Create(MarkTool.Redact, [new(10,10),new(50,50)], Brushes.Black, 2, ""));
            uint clipboard = GetClipboardSequenceNumber();
            var click = editor.Dispatcher.InvokeAsync(() => editor.CopyCommand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            Until(() => click.Task.IsCompleted && editor.IsEnabled && !controller.IsBusy);
            Assert.Empty(errors);
            Assert.True(editor.IsVisible);
            Assert.NotEqual(clipboard, GetClipboardSequenceNumber());
            Assert.True(Clipboard.ContainsImage());
            editor.Close();
            Assert.Same(source, pin.Snapshot().Image);
            var memory = Assert.Single(recent.Entries);
            var disk = Assert.Single(new AutoHistory(slot).Open(default)!);
            bool changed = !File.ReadAllBytes(file.FullName).SequenceEqual(original);
            log.WriteLine($"PIN DEV clipboard changed, delta={recent.Revision - revision}, memory={memory.Dimensions} star={memory.Starred}, disk={disk.Dimensions} star={disk.Starred}, rewritten={changed}");
            Assert.Same(stored, memory);
            Assert.Equal(revision, recent.Revision);
            Assert.False(changed);
            Assert.True(disk.Starred);
            Assert.Equal(stored.Name, disk.Name);
            Assert.Equal(stored.Dimensions, disk.Dimensions);

            var normal = editor.Dispatcher.InvokeAsync<Task<bool>>(() => controller.Output(
                new Selection(new(0, 0, 240, 160), default, CaptureAction.Copy), source, default)).Task.Unwrap();
            Until(() => normal.IsCompleted);
            Assert.True(normal.IsCompletedSuccessfully);
            Assert.Same(source, Assert.Single(recent.Entries).Image);
            log.WriteLine("PIN DEV normal capture still enters history");
        }
        finally
        {
            pins.CloseAll();
            slot.Forget();
            folder.Delete(true);
        }
    });
}
