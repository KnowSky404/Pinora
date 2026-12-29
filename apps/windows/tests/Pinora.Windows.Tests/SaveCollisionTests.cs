using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class SaveCollisionTests
{
    [Fact]
    public Task BlockedDestinationReturnsTheOriginalCropWithoutSavingHistory() => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var folder = Directory.CreateTempSubdirectory();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        try
        {
            string path = folder.CreateSubdirectory("blocked.png").FullName;
            var controller = new CaptureController(new PinWindows(), (_, error) => throw error)
            {
                ShowSaveDialog = dialog =>
                {
                    Assert.False(dialog.OverwritePrompt);
                    Assert.False(dialog.AddToRecent);
                    dialog.FileName = path;
                    return true;
                }
            };
            controller.Recent.Configure(true, 5);
            var source = new Whiteboard(32, 24, false).Create();
            var selection = new Selection(new(0, 0, 32, 24), default, CaptureAction.Save);
            BitmapSource? recovered = null;
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            timer.Tick += (_, _) =>
            {
                var editor = PresentationSource.CurrentSources.OfType<HwndSource>()
                    .Where(s => s.Dispatcher == timer.Dispatcher).Select(s => s.RootVisual).OfType<EditorWindow>().FirstOrDefault();
                if (editor != null)
                {
                    recovered = editor.Layer.FlattenAsync(default).GetAwaiter().GetResult();
                    editor.Close();
                }
                if (timeout.Elapsed.TotalSeconds > 8) controller.Stop();
            };
            timer.Start();
            var result = controller.Deliver(selection, source, default);
            while (!result.IsCompleted && timeout.Elapsed.TotalSeconds < 10)
                timer.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(result.IsCompletedSuccessfully, result.Exception?.Message);
            Assert.Same(source, recovered);
            Assert.Empty(controller.Recent.Entries);
            Assert.Empty(folder.GetFiles());
            Assert.True(Directory.Exists(path));
        }
        finally
        {
            timer.Stop();
            folder.Delete(true);
        }
    });

    [Fact]
    public Task FileCreatedDuringEncodingSurvivesSaveAs() => StaThread.Run(() =>
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(directory.FullName, "new.webp");
            var source = new ConcurrentWriter(path);
            Assert.False(File.Exists(path));
            var error = Record.Exception(() => CaptureOutput.Save(source, new(path)));
            Assert.Equal("other writer", File.ReadAllText(path));
            Assert.IsType<IOException>(error);
            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory.FullName)));
        }
        finally { directory.Delete(true); }
    });

    // Interleave a second writer after the encoder opens its temporary file.
    private sealed class ConcurrentWriter(string path) : BitmapSource
    {
        public override int PixelWidth => 4;
        public override int PixelHeight => 4;
        public override PixelFormat Format => PixelFormats.Bgra32;
        protected override Freezable CreateInstanceCore() => new ConcurrentWriter(path);

        public override void CopyPixels(Int32Rect sourceRect, Array pixels, int stride, int offset)
        {
            Assert.Equal(new Int32Rect(0, 0, PixelWidth, PixelHeight), sourceRect);
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, ".pinora-*.tmp"));
            using var writer = new StreamWriter(File.Open(path, FileMode.CreateNew));
            writer.Write("other writer");
        }
    }
}
