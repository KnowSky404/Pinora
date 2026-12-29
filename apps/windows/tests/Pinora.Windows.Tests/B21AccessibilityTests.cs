using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class B21AccessibilityTests
{
    private static AutomationPeer Peer(UIElement target) =>
        Assert.IsAssignableFrom<AutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(target));

    private static void Press(UIElement target, Key key, RoutedEvent? route = null)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
            { RoutedEvent = route ?? Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
        Assert.True(args.Handled);
    }

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task KeyboardTextOnAPinCommitsTheLabelBeforeApplyingTheImage(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var pins = new PinWindows();
        var source = new Whiteboard(320, 180, false).Create();
        try
        {
            var pin = pins.Add(source, NativeDesktop.CursorPosition());
            Assert.True(pin.Activate());
            Press(pin, Key.E);
            var editor = Assert.Single(pin.OwnedWindows.OfType<EditorWindow>());
            var text = editor.ToolButton(MarkTool.Text);
            Assert.True(text.Focus());
            var select = Assert.IsAssignableFrom<ISelectionItemProvider>(Peer(text).GetPattern(PatternInterface.SelectionItem));
            select.Select();
            string space = Ui.Chinese ? "空格" : "Space";
            Assert.Contains(space, Peer(text).GetHelpText());
            Press(text, Key.E);
            var view = Assert.IsType<AnnotationSurface>(Keyboard.FocusedElement);
            Assert.Same(pin, Window.GetWindow(view));
            Assert.Contains(space, editor.CompletionHint.Text);
            Press(view, Key.Space);
            var field = Assert.IsType<TextBox>(Keyboard.FocusedElement);
            Assert.Equal(Ui.TextToPlace, Peer(field).GetName());
            Assert.DoesNotContain(space, Peer(field).GetHelpText());
            field.Text = "Pinora";
            Press(field, Key.Enter);
            Assert.True(editor.IsVisible && editor.Layer.CanUndo);
            Assert.Same(source, pin.Snapshot().Image);
            Assert.Same(view, Keyboard.FocusedElement);

            view.Dispatcher.Invoke(() => Press(view, Key.Enter), DispatcherPriority.Normal);
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            while (editor.IsVisible && elapsed.Elapsed < TimeSpan.FromSeconds(5))
                view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(editor.Accepted && !editor.IsVisible);
            var result = pin.Snapshot().Image;
            Assert.Equal((320, 180), (result.PixelWidth, result.PixelHeight));
            Assert.False(Pixels(source).SequenceEqual(Pixels(result)));
        }
        finally { pins.CloseAll(); }

        static byte[] Pixels(BitmapSource image)
        {
            var bytes = new byte[image.PixelWidth * image.PixelHeight * 4];
            new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(bytes, image.PixelWidth * 4, 0);
            return bytes;
        }
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task RecoveredPinAnnouncesLockChangesAndAcceptsEscape(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var pins = new PinWindows();
        try
        {
            var pin = pins.Add(new Whiteboard(96, 64, false).Create(), NativeDesktop.CursorPosition());
            Press(pin, Key.L);
            pin.EnableThrough();
            pin.Hide();
            var entry = Assert.Single(pins.Entries());
            Assert.Contains(Ui.Locked, entry.Label);
            Assert.Contains(Ui.Chinese ? "已隐藏" : "Hidden", entry.Label);
            Assert.Contains(Ui.Chinese ? "鼠标穿透" : "Click-through", entry.Label);

            pins.Recover(entry.Id);
            Assert.True(pin.IsVisible);
            Assert.Equal(0, pins.ClickThroughCount);
            var position = pin.ContextMenu!.Items.OfType<MenuItem>().SelectMany(menu => menu.Items.OfType<MenuItem>())
                .Single(item => Equals(item.Header, Ui.UnlockPosition));
            Assert.Equal(Ui.UnlockPosition, Peer(position).GetName());
            Assert.Contains(Ui.Locked, Peer(pin).GetName());
            Press(pin, Key.L);
            Assert.Equal(Ui.LockPosition, Peer(position).GetName());
            Assert.DoesNotContain(Ui.Locked, Peer(pin).GetName());
            Press(pin, Key.Escape);
            Assert.Empty(pins.Entries());
        }
        finally { pins.CloseAll(); }
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task RecentRowHasAnAccessibleNameAndRegainsFocusAfterEscape(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var history = new RecentImages();
        history.Configure(true, 5);
        history.Remember(new Whiteboard(80, 40, false).Create());
        history.Rename(history.Entries[0], "A&B");
        var gallery = new RecentWindow(history) { Width = 540, Height = 480 };
        try
        {
            gallery.Show();
            gallery.Activate();
            Assert.Equal(Ui.GallerySearch, Peer(gallery.Query).GetName());
            Assert.Equal("Ctrl+F", Peer(gallery.Query).GetAcceleratorKey());
            gallery.Query.Focus();
            gallery.Query.Text = "no matches";
            Assert.Empty(gallery.List.Items);
            Press(gallery.Query, Key.Escape);
            gallery.UpdateLayout();
            Assert.True(gallery.List.IsKeyboardFocusWithin);
            var row = Assert.IsType<ListBoxItem>(gallery.List.ItemContainerGenerator.ContainerFromIndex(0));
            Assert.Equal(Assert.Single(history.Entries).Label, Peer(row).GetName());
            row.Focus();
            Press(row, Key.F2);
            Assert.True(gallery.EntryName.IsKeyboardFocused);
            Assert.Equal(Ui.SessionName, Peer(gallery.EntryName).GetName());
            Assert.Equal("F2", Peer(gallery.EntryName).GetAcceleratorKey());
            Assert.Equal("A&B", gallery.EntryName.SelectedText);
            gallery.EntryName.Text = "discard";
            Press(gallery.EntryName, Key.Escape, Keyboard.KeyDownEvent);
            Assert.True(gallery.List.IsKeyboardFocusWithin);
            Assert.Equal("A&B", gallery.EntryName.Text);
            Assert.Equal("A&B", Assert.Single(history.Entries).Name);
        }
        finally { gallery.Close(); }
    });

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task ShortSettingsReturnFocusToNamedInvalidFieldWithoutSaving(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        bool saved = false;
        var window = new PreferencesWindow(new(), _ => saved = true, _ => LoginStartupState.Off)
            { Width = 540, Height = 360 };
        try
        {
            foreach (string key in new[] { "Ink", "Muted", "Emphasis", "Selected", "Warning", "Sidebar", "Surface" })
                window.Resources[key] = Appearance.ContrastBrush(key);
            window.Show();
            window.Activate();
            window.CyclePage(false);
            window.Delay.Text = "31";
            window.CyclePage(false);
            Assert.True(window.ToolbarPage.IsKeyboardFocused);
            Assert.Equal(Ui.Settings, Peer(window.Navigation).GetName());
            var save = Peer(window.SaveButton);
            Assert.Equal(Ui.Save, save.GetName());
            Assert.IsAssignableFrom<IInvokeProvider>(save.GetPattern(PatternInterface.Invoke)).Invoke();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

            Assert.False(saved);
            Assert.True(window.CapturePage.IsSelected);
            Assert.True(window.Delay.IsKeyboardFocused);
            Assert.Equal("31", window.Delay.SelectedText);
            Assert.Equal(Ui.DelayBeforeCaptureSeconds, Peer(window.Delay).GetName());
            Assert.Contains("30", Peer(window.Status).GetName());
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(window.Status));
            Assert.Same(SystemColors.WindowTextBrush, window.Status.Foreground);
            double top = window.Delay.TranslatePoint(new Point(), window.PageScroll).Y;
            Assert.InRange(top, -1, window.PageScroll.ViewportHeight - window.Delay.ActualHeight + 1);
            window.CyclePage(true);
            Assert.True(window.KeysPage.IsKeyboardFocused);
        }
        finally { window.Close(); }
    });
}
