using System.Windows;
using System.Windows.Controls;
using Pinora.App;
using Pinora.App.Presentation;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class DiagnosticsSettingsTests
{
    [Fact]
    public Task RecordingSurvivesClosingSettingsWithoutChangingTheDraft() => StaThread.Run(() =>
    {
        static void SetRecording(PreferencesWindow window, bool active)
        {
            window.RecordLog.IsChecked = active;
            window.RecordLog.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }

        var first = new PreferencesWindow(new(), _ => Assert.Fail("Unexpected settings save"));
        first.ShowAbout();
        first.Show();
        try
        {
            Assert.False(first.RecordLog.IsChecked);
            SetRecording(first, true);
            Assert.False(first.Unsaved.IsVisible);
        }
        finally { first.Close(); }

        CaptureMetrics.Log.CopyCompleted(5);
        var next = new PreferencesWindow(new(), _ => Assert.Fail("Unexpected settings save"));
        next.ShowAbout();
        next.Show();
        try
        {
            Assert.True(next.RecordLog.IsChecked);
            SetRecording(next, false);
            next.ClearLog.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            next.ExportLog.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Contains(Ui.Chinese ? "暂无记录" : "No events", next.LogStatus.Text);
            Assert.False(next.Unsaved.IsVisible);
        }
        finally
        {
            SetRecording(next, false);
            next.Close();
        }
    });
}
