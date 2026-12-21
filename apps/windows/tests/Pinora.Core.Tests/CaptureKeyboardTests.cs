using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class CaptureKeyboardTests
{
    [Theory]
    [InlineData(true, true, CaptureEscapeAction.CloseSubmenu)]
    [InlineData(true, false, CaptureEscapeAction.CloseMenu)]
    [InlineData(false, false, CaptureEscapeAction.CancelCapture)]
    public void EscapeDismissesOnlyTheCurrentLayer(bool menuOpen, bool submenuOpen, CaptureEscapeAction expected)
    {
        Assert.Equal(expected, CaptureKeyboard.Escape(false, menuOpen, submenuOpen));
        Assert.Equal(CaptureEscapeAction.Ignore, CaptureKeyboard.Escape(true, menuOpen, submenuOpen));
    }
}
