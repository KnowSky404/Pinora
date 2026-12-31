using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ReplayAccessibilityTests
{
    private static readonly (string Command, string Key, string? Alias)[] Commands =
    [
        ("Return", "Esc", null),
        ("Older", "Page Up", null),
        ("Newer", "Page Down", null),
        ("Whole", "Ctrl+A", null),
        ("Edit", "E", null),
        ("Save", "S", "Ctrl+S"),
        ("QuickSave", "Q", "Ctrl+Shift+S"),
        ("Pin", "P", "Ctrl+T"),
        ("Ocr", "O", null),
        ("Scan", "B", null),
        ("Copy", "C", "Ctrl+C")
    ];

    // Match C independently of Ctrl+C and of words such as Copy.
    private static bool HasKey(string text, string key) =>
        Regex.IsMatch(text, $@"(?<![A-Za-z+]){Regex.Escape(key)}(?![A-Za-z+])");

    [Theory]
    [InlineData("zh-CN", null, null)]
    [InlineData("en-US", null, null)]
    [InlineData("zh-CN", "Ctrl+KeyA", "Control+KeyC")]
    [InlineData("en-US", "Control+KeyC", "Ctrl+KeyA")]
    [InlineData("zh-CN", "Control+KeyT", "Shift+Control+KeyS")]
    [InlineData("en-US", "Shift+Control+KeyS", "Ctrl+KeyT")]
    [InlineData("zh-CN", "Ctrl+KeyS", "Ctrl+KeyA")]
    [InlineData("en-US", "Ctrl+KeyA", "Ctrl+KeyS")]
    public Task ReplayCommandsExposeOnlyAvailableGestures(string locale, string? capture, string? pin) =>
        StaThread.Run(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
            bool chinese = locale == "zh-CN";
            var preferences = capture == null ? null : new CapturePreferences(null, CustomShortcut: capture, PinBinding: pin);
            bool Available(string key) => key != preferences?.Shortcut?.ToString() && key != preferences?.PinShortcut?.ToString();

            var first = new Whiteboard(60, 40, false).Create();
            var older = new Whiteboard(120, 80, true).Create();
            var viewer = new HistoryReplay([new(first, DateTime.Now), new(older, DateTime.Now)],
                preferences: preferences)
                { Width = 540, Height = 360 };
            try
            {
                viewer.Show();
                Assert.True(viewer.Activate());
                viewer.UpdateLayout();
                viewer.Select(new(20, 14), new(9, 4));
                var bar = Assert.Single(((DockPanel)viewer.Content).Children.OfType<WrapPanel>());
                var buttons = bar.Children.OfType<Button>().ToArray();
                Assert.Equal(Commands.Select(c => "Replay" + c.Command), buttons.Select(AutomationProperties.GetAutomationId));
                Assert.True(buttons[1].IsEnabled);
                Assert.False(buttons[2].IsEnabled);
                var names = new HashSet<string>();
                Button? current = null;
                foreach (var (button, command) in buttons.Zip(Commands))
                {
                    var (id, key, alias) = command;
                    Assert.True(button.IsVisible);
                    var peer = Assert.IsAssignableFrom<AutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(button));
                    Assert.Equal("Replay" + id, peer.GetAutomationId());
                    var name = AutomationProperties.GetName(button);
                    Assert.Equal(name, peer.GetName());
                    Assert.Matches(chinese ? @"\p{IsCJKUnifiedIdeographs}" : "[a-zA-Z]", name);
                    Assert.True(names.Add(name));
                    Assert.DoesNotContain("Ctrl+", name);
                    Assert.False(HasKey(name, key) || HasKey(name, "Enter"));

                    string primary = Available(key) ? key : "";
                    Assert.Equal(primary, AutomationProperties.GetAcceleratorKey(button));
                    Assert.Equal(primary, peer.GetAcceleratorKey());
                    var help = AutomationProperties.GetHelpText(button);
                    Assert.False(string.IsNullOrWhiteSpace(help));
                    Assert.Equal(help, peer.GetHelpText());
                    Assert.Equal(help, button.ToolTip);
                    Assert.True(ToolTipService.GetShowsToolTipOnKeyboardFocus(button));
                    Assert.Equal(Available(key), HasKey(help, key));
                    if (alias != null) Assert.Equal(Available(alias), HasKey(help, alias));
                    if (id == "Older") Assert.Contains(chinese ? "逗号" : "comma", help, StringComparison.OrdinalIgnoreCase);
                    if (id == "Newer") Assert.Contains(chinese ? "句号" : "period", help, StringComparison.OrdinalIgnoreCase);
                    if (id == "Copy")
                    {
                        Assert.True(HasKey(help, "Enter"));
                        Assert.Contains(chinese ? "未聚焦按钮" : "no button has focus", help, StringComparison.OrdinalIgnoreCase);
                    }
                    if (id == "Newer") continue;
                    if (current == null) Assert.True(button.Focus());
                    else Assert.True(current.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
                    Assert.Same(button, Keyboard.FocusedElement);
                    Assert.Null(viewer.Choice);
                    current = button;
                }
                Assert.True(viewer.IsVisible);
                Assert.Same(first, viewer.SourceImage);
                Assert.Equal(new PixelRect(9, 4, 12, 11), viewer.Area);
                viewer.Move(1);
                Assert.False(buttons[1].IsEnabled);
                Assert.True(buttons[2].IsEnabled);
                current = buttons[^1];
                Assert.Same(current, Keyboard.FocusedElement);
                foreach (var button in buttons.Reverse().Skip(1).Where(b => b.IsEnabled))
                {
                    Assert.True(current.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)));
                    Assert.Same(button, Keyboard.FocusedElement);
                    current = button;
                }
                Assert.Same(older, viewer.SourceImage);
                Assert.Null(viewer.Choice);
            }
            finally { if (viewer.IsVisible) viewer.Close(); }
        });
}
