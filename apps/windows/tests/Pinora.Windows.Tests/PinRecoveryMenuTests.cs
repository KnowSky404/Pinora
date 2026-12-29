using System.Globalization;
using System.Windows.Interop;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Platform.Windows;
using Xunit;
using Forms = System.Windows.Forms;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinRecoveryMenuTests
{
    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task TrayNamesTheGroupAndRecoversOnlyTheChosenPin(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var pins = new PinWindows();
        try
        {
            var point = NativeDesktop.CursorPosition();
            var source = new Whiteboard(120, 80, false).Create();
            var chosen = pins.Add(source, point);
            var other = pins.Add(source, point);
            var third = pins.Add(source, point);
            chosen.MoveTo(2);
            Assert.True(pins.NameGroup(2, "A&B"));
            chosen.Opacity = .65;
            chosen.ToggleLock();
            chosen.EnableThrough();
            chosen.Hide();
            other.Opacity = .8;
            other.ToggleLock();
            other.EnableThrough();

            var bounds = PinDesktop.Bounds(new WindowInteropHelper(chosen).Handle)!.Value;
            string offScreen = Ui.Chinese ? "屏幕外" : "Off-screen";
            Assert.Contains(offScreen, chosen.RecoveryLabel([bounds with { X = bounds.Right + 100 }]));
            Assert.DoesNotContain(offScreen, chosen.RecoveryLabel([bounds]));
            Assert.DoesNotContain(offScreen, chosen.RecoveryLabel([]));
            var label = pins.Entries().Single(row => row.Id == chosen.Id).Label;
            Assert.Contains("A&B", label);
            Assert.Contains(Ui.Chinese ? "已隐藏" : "Hidden", label);
            Assert.Contains(Ui.Chinese ? "鼠标穿透" : "Click-through", label);
            Assert.Contains(Ui.Locked, label);

            bool OtherAboveThird()
            {
                var stack = PinDesktop.Stack();
                return stack[new WindowInteropHelper(other).Handle] < stack[new WindowInteropHelper(third).Handle];
            }
            bool order = OtherAboveThird();
            using var tray = new TrayIcon(() => { }, () => { }, 0,
                hidePins: pins.HideAll, showPins: pins.ShowAll, gather: () => { },
                entries: pins.Entries, recoverPin: pins.Recover);
            tray.Menu.Show(new System.Drawing.Point(point.X, point.Y));
            var menu = tray.Menu.Items.OfType<Forms.ToolStripMenuItem>().Single(item => item.AccessibleName == Ui.Pins);
            menu.ShowDropDown();
            var recover = menu.DropDownItems.OfType<Forms.ToolStripMenuItem>().Single(item => item.AccessibleName == label);
            Assert.Contains(Ui.Chinese ? "鼠标" : "mouse", recover.AccessibleDescription!);
            recover.PerformClick();
            tray.Menu.Close();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(chosen.IsVisible && chosen.PositionLocked);
            Assert.Equal(.65, chosen.Opacity);
            Assert.False(PinDesktop.Through(new WindowInteropHelper(chosen).Handle));
            Assert.True(other.IsVisible && other.PositionLocked);
            Assert.True(PinDesktop.Through(new WindowInteropHelper(other).Handle));
            Assert.Equal(.8, other.Opacity);
            Assert.Equal(order, OtherAboveThird());
            Assert.Equal(2, chosen.Group);
        }
        finally { pins.CloseAll(); }
    });
}
