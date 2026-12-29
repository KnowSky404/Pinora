using System.IO;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[CollectionDefinition("Capture diagnostics", DisableParallelization = true)]
public class DiagnosticsCollection;

[Collection("Capture diagnostics")]
public class CaptureDiagnosticsTests
{
    [Fact]
    public async Task QuickSaveAndLogExportDoNotExposeTheDestination()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var log = new CaptureDiagnostics { Recording = true };
            var notices = new List<string>();
            var controller = new CaptureController(new PinWindows(), (_, error) => throw error, notices.Add)
            {
                Preferences = new CapturePreferences(OutputNameTemplate: "private_marker_42",
                    SaveDirectory: folder.FullName)
            };
            System.Windows.Media.Imaging.BitmapSource source = null!;
            await StaThread.Run(() => source = new Whiteboard(12, 16, false).Create());
            Assert.True(await controller.Output(new Selection(new(0, 0, 12, 16), default, CaptureAction.QuickSave),
                source, default));
            Assert.True(File.Exists(controller.LastQuickSave));
            string file = Path.Combine(folder.FullName, "events.log");
            CaptureDiagnostics.Export(new(file), "test", log.Snapshot());
            string report = File.ReadAllText(file);
            Assert.Contains("SaveCompleted", report);
            foreach (string text in new[] { report, Assert.Single(notices) })
            {
                Assert.DoesNotContain("private_marker_42", text);
                Assert.DoesNotContain(folder.Name, text);
            }
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void OnlyExplicitlyEnabledCaptureEventsAreKept()
    {
        using var log = new CaptureDiagnostics();
        CaptureMetrics.Log.SaveCompleted(99);
        Assert.Empty(log.Snapshot());
        log.Recording = true;
        CaptureMetrics.Log.AppReady(123);
        CaptureMetrics.Log.DesktopFrozen(12.5, 2);
        CaptureMetrics.Log.OperationFailed(unchecked((int)0x80070005));
        log.Recording = false;
        CaptureMetrics.Log.CopyCompleted(90);
        Assert.Collection(log.Snapshot(),
            line => Assert.EndsWith("Z DesktopFrozen ms=12.50 displays=2", line),
            line => Assert.EndsWith("Z OperationFailed HRESULT=0x80070005", line));
        log.Clear();
        Assert.Empty(log.Snapshot());
    }

    [Fact]
    public void OldEventsAreEvictedAndClearingDoesNotStopRecording()
    {
        using var log = new CaptureDiagnostics { Recording = true };
        for (int i = 0; i <= CaptureDiagnostics.Capacity; i++) CaptureMetrics.Log.OverlayReady(i);
        var snapshot = log.Snapshot();
        Assert.Equal(CaptureDiagnostics.Capacity, snapshot.Length);
        Assert.EndsWith("OverlayReady ms=1.00", snapshot[0]);
        log.Clear();
        CaptureMetrics.Log.SelectionReady(2);
        Assert.EndsWith("SelectionReady ms=2.00", Assert.Single(log.Snapshot()));
    }

    [Fact]
    public void ExportReplacesOnlySelectedFileAndCleansUpFailedWrites()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(folder.FullName, "report.txt");
            File.WriteAllText(file, "old data");
            CaptureDiagnostics.Export(new(file, Overwrite: true), "1.2.3", ["event"]);
            Assert.Collection(File.ReadAllLines(file),
                line => Assert.StartsWith("Pinora 1.2.3 | Windows ", line),
                line => Assert.Equal("event", line));
            var blocked = folder.CreateSubdirectory("blocked");
            var failure = Record.Exception(() => CaptureDiagnostics.Export(new(blocked.FullName, Overwrite: true), "1.2.3", ["event"]));
            Assert.True(failure is IOException or UnauthorizedAccessException);
            Assert.Equal(file, Assert.Single(Directory.GetFiles(folder.FullName)));
        }
        finally { folder.Delete(true); }
    }
}
