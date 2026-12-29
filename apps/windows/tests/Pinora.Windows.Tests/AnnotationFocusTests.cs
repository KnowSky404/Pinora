using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class AnnotationFocusTests
{
    [Theory]
    [InlineData("zh-CN", false, false)]
    [InlineData("zh-CN", true, true)]
    [InlineData("en-US", false, true)]
    [InlineData("en-US", true, false)]
    public Task EnterCompletesOnlyAfterFocusReturnsToDrawing(string locale, bool pin, bool effect) =>
        StaThread.Run(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
            var outputs = new List<CaptureAction>();
            var editor = new EditorWindow(new Whiteboard(120, 80, false).Create(), (action, _, _) =>
            {
                outputs.Add(action);
                return Task.FromResult(true);
            });
            bool closed = false;
            editor.Closed += (_, _) => closed = true;
            var drawing = editor.AttachDrawing(new DpiScale(1, 1), true);
            var host = new Window
            {
                Width = 900, Height = 420,
                Content = new StackPanel { Children = { editor.InlineTools(pin), drawing } }
            };
            object? routedFrom = null;
            host.PreviewKeyDown += (_, e) =>
            {
                routedFrom = e.OriginalSource;
                editor.InlineKey(e);
            };

            void Enter(UIElement target)
            {
                routedFrom = null;
                host.Dispatcher.Invoke(() =>
                {
                    Assert.Same(target, Keyboard.FocusedElement);
                    Assert.Equal(ModifierKeys.None, Keyboard.Modifiers);
                    var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, Key.Enter)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    target.RaiseEvent(key);
                    if (key.Handled) return;
                    key.RoutedEvent = Keyboard.KeyDownEvent;
                    target.RaiseEvent(key);
                }, DispatcherPriority.Normal);
                Assert.Same(target, routedFrom);
                // Finish disables the editor before awaiting rendering. Drain that work before checking outputs.
                var elapsed = Stopwatch.StartNew();
                do
                {
                    host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(5));
                } while (!editor.IsEnabled);
            }

            try
            {
                host.Show();
                editor.ToolButton(effect ? MarkTool.Mosaic : MarkTool.Rectangle).IsChecked = true;
                host.UpdateLayout();
                var slider = effect ? editor.EffectSize : editor.Stroke;
                Assert.True(slider.Focus());
                Enter(slider);
                Assert.Empty(outputs);
                Assert.False(closed);
                Assert.Same(slider, Keyboard.FocusedElement);

                editor.FocusDrawing();
                Enter(drawing);
                Assert.Equal(pin ? CaptureAction.Pin : CaptureAction.Copy, Assert.Single(outputs));
                Assert.True(editor.Accepted && closed);
            }
            finally
            {
                if (!closed) editor.Close();
                host.Close();
            }
        });
}
