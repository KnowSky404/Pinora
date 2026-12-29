using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinRecoveryStyleTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true, "stop")]
    [InlineData(false, true, "style-error")]
    public Task SaveReturnsToOneEditorAndRemembersStylesOnceWhenEnabled(
        bool failed, bool remember, string exit = "cancel") => StaThread.Run(() =>
    {
        int saves = 0, editors = 0;
        var writes = new List<Dictionary<string, AnnotationPreset>>();
        var error = new InvalidOperationException("Style write failed");
        var controller = new CaptureController(new PinWindows(), (_, _) => { })
        {
            Preferences = new() { RememberStyles = remember },
            ShowSaveDialog = _ =>
            {
                saves++;
                if (failed) throw new IOException();
                return false;
            },
            StylesChanged = styles =>
            {
                writes.Add(styles);
                return exit == "style-error" ? Task.FromException(error) : Task.CompletedTask;
            }
        };
        controller.Recent.Configure(true, 5);

        // Keep closing dialogs if a style failure accidentally opens another modal editor.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            try
            {
                var editor = PresentationSource.CurrentSources.OfType<HwndSource>()
                    .Where(s => s.Dispatcher == timer.Dispatcher).Select(s => s.RootVisual)
                    .OfType<EditorWindow>().FirstOrDefault();
                if (editor == null) return;
                editors++;
                editor.ToolButton(MarkTool.Pencil).IsChecked = true;
                editor.Stroke.Value = 9;
            }
            finally
            {
                if (exit == "stop" || editors > 1) controller.Stop();
                else controller.Cancel();
            }
        };
        timer.Start();
        try
        {
            var source = new Whiteboard(64, 48, false).Create();
            var task = controller.Deliver(new Selection(new(0, 0, 64, 48), default, CaptureAction.Save), source, default);
            StaThread.Until(() => task.IsCompleted);
            try { task.GetAwaiter().GetResult(); }
            catch (InvalidOperationException ex) when (ReferenceEquals(ex, error)) { }
        }
        finally { timer.Stop(); }

        Assert.Equal(1, saves);
        Assert.Equal(1, editors);
        Assert.Empty(controller.Recent.Entries);
        if (remember && exit != "stop") Assert.Equal(9, Assert.Single(writes)["Pencil"].Width);
        else Assert.Empty(writes);
    });
}
