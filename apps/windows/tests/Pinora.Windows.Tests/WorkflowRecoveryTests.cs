using System.IO;
using System.Runtime.InteropServices;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class WorkflowRecoveryTests
{
    private static ExternalException Busy() => new("busy", unchecked((int)0x800401D0));

    [Fact]
    public Task SaveDialogRejectsConcurrentPinAndCancelReturnsToOriginalEditor() => StaThread.Run(() =>
    {
        var source = new Whiteboard(12, 16, false).Create();
        var messages = new List<string>();
        CaptureController controller = null!;
        bool recovered = false;
        var cache = new AutoHistory(new Pinora.Platform.Windows.WindowsSecret("unconfigured test",
            new Uri($"https://example.invalid/{Guid.NewGuid():N}")));
        Assert.Null(cache.Open(default));
        controller = new CaptureController(new PinWindows(), (_, error) => throw error, messages.Add, cache: cache)
        {
            ShowSaveDialog = _ =>
            {
                controller.PinOutput(CaptureAction.QuickSave, source);
                return false;
            }
        };
        // A pin already owns its source, so cancellation must leave it alone.
        controller.PinOutput(CaptureAction.Save, source);
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        Assert.False(controller.IsBusy);
        Assert.Single(messages);
        Assert.Null(controller.LastQuickSave);

        CaptureController direct = null!;
        direct = new CaptureController(new PinWindows(), (_, error) => throw error)
        {
            ShowSaveDialog = _ =>
            {
                dispatcher.InvokeAsync(() =>
                {
                    var editor = System.Windows.PresentationSource.CurrentSources
                        .OfType<System.Windows.Interop.HwndSource>().Select(s => s.RootVisual)
                        .OfType<EditorWindow>().FirstOrDefault();
                    recovered = editor != null;
                    direct.Cancel();
                }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                return false;
            }
        };
        direct.Recent.Configure(true, 5);
        var task = direct.Deliver(new Selection(new(0, 0, 12, 16), default, CaptureAction.Save), source, default);
        Assert.True(task.IsCompletedSuccessfully);
        Assert.True(recovered);
        Assert.Empty(direct.Recent.Entries);
    });

    [Fact]
    public async Task BusyClipboardRetriesOnlyTransientErrorsAndStopsAtFive()
    {
        int calls = 0;
        await CaptureOutput.RetryClipboard(() => { if (++calls < 3) throw Busy(); }, default);
        Assert.Equal(3, calls);
        calls = 0;
        await Assert.ThrowsAsync<ExternalException>(() =>
            CaptureOutput.RetryClipboard(() => { calls++; throw Busy(); }, default));
        Assert.Equal(5, calls);
        calls = 0;
        await Assert.ThrowsAsync<ExternalException>(() =>
            CaptureOutput.RetryClipboard(() => { calls++; throw new ExternalException(); }, default));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task CancellingClipboardBackoffPreventsLateWrite()
    {
        using var cancel = new CancellationTokenSource();
        int calls = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CaptureOutput.RetryClipboard(() => { calls++; cancel.Cancel(); throw Busy(); }, cancel.Token));
        Assert.Equal(1, calls);
    }

    [Fact]
    public Task CancelledSavePreservesDestinationAndLeavesNoTemporaryFile() => StaThread.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "existing.png");
            File.WriteAllText(path, "existing");
            var image = new Whiteboard(16, 16, true).Create();
            Assert.Throws<OperationCanceledException>(() => CaptureOutput.Save(image, new(path, Overwrite: true), token: new(true)));
            Assert.Equal("existing", File.ReadAllText(path));
            Assert.Single(folder.GetFiles());
            Assert.Throws<OperationCanceledException>(() => RemoteEndpoint.Png(image, new(true)));
            Assert.Throws<OperationCanceledException>(() => FrameBitmap.WhitePixels(image, new(true)));
            Assert.All(FrameBitmap.WhitePixels(image, default), b => Assert.Equal(255, b));
        }
        finally { folder.Delete(true); }
    });

    [Fact]
    public Task RecoveryRetainsUnstyledCropWithLegacyPreset() => StaThread.Run(() =>
    {
        var source = new Whiteboard(12, 16, false).Create();
        var controller = new CaptureController(new PinWindows(), (_, _) => { });
        var preset = new ExportPreset(Border: 5);
        controller.Preferences = new() { Export = preset };
        var selection = new Selection(new(0,0,12,16), default, CaptureAction.QuickSave);
        var window = controller.RecoveryEditor(selection, source);
        try
        {
            Assert.Equal("0", window.Edge.Text);
            Assert.Same(source, window.Layer.FlattenAsync(default).GetAwaiter().GetResult());
            Assert.False(string.IsNullOrEmpty(window.Status.Text));
            Assert.Empty(controller.Recent.Entries);
        }
        finally { window.Close(); }
    });

    [Fact]
    public async Task TimeoutRejectsLateResultsAndAllowsRetry()
    {
        var late = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Assert.ThrowsAsync<TimeoutException>(() =>
            RequestDeadline.Run(_ => late.Task, default, TimeSpan.FromMilliseconds(100)));
        late.SetResult("late");
        Assert.Equal("new", await RequestDeadline.Run(_ => Task.FromResult("new"), default, RequestDeadline.Model));
    }

    [Fact]
    public async Task UploadCancellationWaitsForSubmissionStateBeforeAllowingRetry()
    {
        using var cancel = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = RequestDeadline.Run(async token =>
        {
            entered.SetResult();
            await release.Task;
            token.ThrowIfCancellationRequested();
            return "receipt";
        }, cancel.Token, RequestDeadline.Upload, waitForSubmission: true);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancel.Cancel();
        Assert.False(task.IsCompleted);
        release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }
}
