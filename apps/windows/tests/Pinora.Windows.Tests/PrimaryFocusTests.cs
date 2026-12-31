using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class PrimaryFocusTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FocusFollowsDialogButtonsAcrossContrastChangesWithoutResizing(bool dark) => StaThread.Run(() =>
    {
        var slots = new LoadSlots();
        slots.Set(ServiceKind.RemoteOcr, 1, "Sample", "model");
        var settings = new RemoteSettingsDraft(slots);
        var slot = ProfileSlot.For(ServiceKind.RemoteOcr).Single(s => s.Number == 1);
        var dialog = new RemoteProfileSettingsWindow(slot, settings);
        try
        {
            ToolbarVisualTests.ApplyTheme(dialog, dark);
            ToolbarVisualTests.ApplyDialogStyles(dialog);
            // Exclude pointer hover without moving the desktop cursor or changing keyboard navigation.
            Assert.IsAssignableFrom<UIElement>(dialog.Content).IsHitTestVisible = false;
            dialog.Show();
            dialog.UpdateLayout();
            var apply = dialog.ApplyDraft;
            var remove = dialog.DeleteProfile;
            var bar = Assert.IsAssignableFrom<Panel>(apply.Parent);
            var close = Assert.Single(bar.Children.OfType<Button>(), button => button.IsCancel);
            Button[] buttons = [remove, close, apply];
            var sizes = buttons.ToDictionary(button => button, button => button.RenderSize);
            Assert.Same(dialog.Resources["Warning"], remove.Foreground);
            Assert.Same(dialog.Resources["Ink"], close.Foreground);
            Assert.True(apply.IsDefault);

            Assert.True(remove.Focus());
            CheckFocus(remove);
            Assert.True(remove.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            CheckFocus(close);
            Assert.True(close.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            CheckFocus(apply);

            foreach (string key in Appearance.Palette(dark).Keys)
                dialog.Resources[key] = Appearance.ContrastBrush(key);
            CheckFocus(apply);
            Assert.Same(SystemColors.HighlightTextBrush, Part(apply, "FocusRing").BorderBrush);
            Assert.Same(SystemColors.HighlightBrush, Part(apply, "Face").Background);
            Assert.True(apply.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)));
            CheckFocus(close);
            Assert.True(close.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)));
            CheckFocus(remove);

            void CheckFocus(Button focused)
            {
                dialog.UpdateLayout();
                Assert.Same(focused, Keyboard.FocusedElement);
                foreach (var button in buttons)
                {
                    Assert.False(button.IsMouseOver);
                    Assert.Equal(sizes[button], button.RenderSize);
                    Assert.Equal(button == focused, Part(button, "FocusRing").IsVisible);
                }
                var ring = Part(focused, "FocusRing");
                Assert.True(ring.BorderThickness.Left > 0 && ring.ActualWidth > 0 && ring.ActualHeight > 0);
                Assert.Same(dialog.Resources[focused == apply ? "OnAccent" : "Emphasis"], ring.BorderBrush);
                Assert.NotEqual(Assert.IsType<SolidColorBrush>(Part(focused, "Face").Background).Color,
                    Assert.IsType<SolidColorBrush>(ring.BorderBrush).Color);
            }
        }
        finally { dialog.Close(); }
        Assert.Null(dialog.Draft);
        Assert.False(settings.Changed);
        Assert.Empty(slots.Writes);
    });

    private static Border Part(Button button, string name) =>
        Assert.IsType<Border>(button.Template.FindName(name, button));
}
