using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Platform.Windows;
using Xunit;
using static Pinora.Windows.Tests.CommandKeyInput;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PinMenuCommandTests
{
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static MenuItem Open(PinWindow pin, bool source)
    {
        var menu = pin.ContextMenu!;
        menu.PlacementTarget = pin;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
        Pump();
        Assert.True(menu.IsOpen);
        var commands = menu.Items.OfType<MenuItem>();
        MenuItem item;
        if (source)
        {
            static bool IsSource(MenuItem child) => AutomationProperties.GetAutomationId(child) == "PinCopySourceText";
            var parent = commands.Single(command => command.Items.OfType<MenuItem>().Any(IsSource));
            Assert.True(parent.Focus());
            parent.IsSubmenuOpen = true;
            Pump();
            Assert.True(parent.IsSubmenuOpen);
            item = parent.Items.OfType<MenuItem>().Single(IsSource);
        }
        else
            item = commands.Single(command => Equals(command.Header, Ui.QuickSaveToConfiguredFolder + " · Ctrl+Shift+S"));
        Assert.True(item.Focus());
        return item;
    }

    [Theory]
    [InlineData(false, ModifierKeys.Control, false)]
    [InlineData(true, ModifierKeys.Control, false)]
    [InlineData(false, ModifierKeys.Shift, false)]
    [InlineData(true, ModifierKeys.Shift, false)]
    [InlineData(false, ModifierKeys.Control, true)]
    [InlineData(true, ModifierKeys.Control, true)]
    public Task HeldEnterCannotSendPixelsOrCopyCoveredText(bool source, ModifierKeys modifiers, bool startOnPin) =>
        StaThread.Run(() =>
        {
            // Reopened text pins retain their source even when all text is covered in the flattened image.
            const string original = "555-0100";
            var covered = BitmapSource.Create(160, 64, 96, 96, PixelFormats.Bgra32, null,
                Enumerable.Repeat(0xff000000u, 160 * 64).ToArray(), 160 * 4);
            covered.Freeze();
            List<string> copied = [];
            List<(CaptureAction Action, BitmapSource Image)> sent = [];
            var pins = new PinWindows
            {
                CopyText = copied.Add,
                CopyImage = (image, _) => { sent.Add((CaptureAction.Copy, image)); return Task.CompletedTask; },
                Output = (action, image) => sent.Add((action, image))
            };
            ContextMenu? menu = null;
            try
            {
                var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
                var pin = pins.Add(covered, new(work.X + 20, work.Y + 20), text: original);
                menu = pin.ContextMenu!;
                Assert.True(pin.Activate());
                pin.Focusable = true;
                Assert.Same(pin, Keyboard.Focus(pin));
                Pump();
                var modifier = modifiers == ModifierKeys.Control ? Key.LeftCtrl : Key.LeftShift;
                UIElement target = startOnPin ? pin : Open(pin, source);
                Send(target, modifier, modifiers, Keyboard.PreviewKeyDownEvent);
                Send(target, Key.Enter, modifiers, Keyboard.PreviewKeyDownEvent);
                // MenuItem defers Click until after the key event.
                WithKeys(modifiers, Pump, Key.Enter);
                Assert.Empty(copied);
                Assert.Empty(sent);
                Send(target, modifier, ModifierKeys.None, Keyboard.PreviewKeyUpEvent, Key.Enter);
                if (startOnPin) WithKeys(ModifierKeys.None, () => target = Open(pin, source), Key.Enter);
                var held = Send(target, Key.Enter, ModifierKeys.None, Keyboard.PreviewKeyDownEvent);
                Assert.False(held.IsRepeat);
                WithKeys(ModifierKeys.None, Pump, Key.Enter);
                Assert.Empty(copied);
                Assert.Empty(sent);
                Assert.True(menu.IsOpen);

                Send(target, Key.Enter, ModifierKeys.None, Keyboard.PreviewKeyUpEvent);
                Send(target, Key.Enter, ModifierKeys.None, Keyboard.PreviewKeyDownEvent);
                Pump();
                if (source)
                {
                    Assert.Equal(original, Assert.Single(copied));
                    Assert.Empty(sent);
                }
                else
                {
                    Assert.Empty(copied);
                    Assert.Equal((CaptureAction.QuickSave, covered), Assert.Single(sent));
                }
            }
            finally
            {
                if (menu != null) menu.IsOpen = false;
                pins.CloseAll();
            }
        });
}
