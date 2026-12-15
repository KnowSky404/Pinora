using System;
using System.Threading.Tasks;
using System.Linq;
using System.Windows.Interop;
using Pinora.Platform.Windows;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pinora.App.Presentation;

internal sealed partial class PinWindows
{
    internal Action<CaptureAction, BitmapSource>? Output { get; set; }
}

internal sealed partial class PinWindow
{
    private readonly PinWindows manager;
    private AnnotationLayer? annotation;
    private EditorWindow? editing;

    internal void Send(CaptureAction action)
    {
        if (!busy) manager.Output?.Invoke(action, full ?? (BitmapSource)image.Source);
    }

    internal void FreezeFrame()
    {
        if (playback == null) return;
        playback.Detach();
        playback = null;
        original = (BitmapSource)image.Source;
        Pixels = (long)original.PixelWidth * original.PixelHeight;
        UpdateTitle();
    }

    internal void EditPin()
    {
        if (busy || editing != null) return;
        if (playback != null)
        {
            Hint(Ui.Chinese ? "请先固定当前帧" : "Freeze the frame first");
            return;
        }
        RestoreFull();
        if (probing) ToggleLoupe();
        var bitmap = (BitmapSource)image.Source;
        var draft = annotation?.DraftCopy() ?? new AnnotationLayer(bitmap);
        var editor = new EditorWindow(bitmap, (action, result, token) =>
        {
            if (action != CaptureAction.Pin)
            {
                manager.Output?.Invoke(action, result);
                return Task.FromResult(false);
            }
            token.ThrowIfCancellationRequested();
            // Reopening starts a fresh undo stack. Keep only live marks and their source.
            annotation = draft.DraftCopy();
            appearance = default;
            image.Source = original = result;
            return Task.FromResult(true);
        }, manager.Preferences with { Export = new() }, draft);
        var menu = ContextMenu;
        editing = editor;
        ContextMenu = null;
        busy = true;
        editor.Owner = this;
        editor.Closed += (_, _) =>
        {
            viewport.Content = image;
            ContextMenu = menu;
            editing = null;
            busy = false;
            SetZoom(zoom);
        };
        try
        {
            editor.AttachToPin(viewport);
            editor.Show();
        }
        catch
        {
            editor.Close();
            throw;
        }
    }
}

public partial class EditorWindow
{
    internal void PinKey(object sender, KeyEventArgs e) => OnKey(sender, e);

    // Keep the canvas in the pin. Only the editing controls live in the owned tool window.
    internal void AttachToPin(ScrollViewer host)
    {
        Title = Ui.Chinese ? "贴图标注" : "Annotate pin";
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.ToolWindow;
        WindowStartupLocation = WindowStartupLocation.Manual;
        MinHeight = 150;
        Height = 225;
        Width = 760;
        Left = Owner.Left;
        Top = Owner.Top + Owner.ActualHeight;
        Loaded += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (PinDesktop.Bounds(new WindowInteropHelper(Owner).Handle) is not { } pin ||
                PinDesktop.Bounds(handle) is not { } tools) return;
            var work = NativeDesktop.EnumerateMonitors().MaxBy(m => m.Bounds.Intersect(pin).Area).WorkArea;
            int y = pin.Bottom + tools.Height + 6 <= work.Bottom ? pin.Bottom + 6 : pin.Y - tools.Height - 6;
            NativeDesktop.PlaceWindow(handle, DialogLayout.Fit(tools with { X = pin.X, Y = y }, work));
        };
        ExportButton.Visibility = Zoom.Visibility = Visibility.Collapsed;
        CommandIcon.Apply(PinCommand, "\uE73E", Ui.Chinese ? "应用到当前贴图 (Ctrl+T)" : "Apply to pin (Ctrl+T)");
        CopyCommand.ClearValue(StyleProperty);
        CopyCommand.BorderThickness = new Thickness(0);
        CopyCommand.Margin = new Thickness(1);
        CommandIcon.StartGroup(QuickSaveCommand);
        CommandIcon.MakePrimary(PinCommand);
        Commands.Children.Remove(PinCommand);
        Commands.Children.Add(PinCommand);
        Stage.Child = null;
        Viewport.Visibility = Visibility.Collapsed;
        surface.SetBinding(IsEnabledProperty, new System.Windows.Data.Binding(nameof(IsEnabled)) { Source = Workspace });
        var box = new Viewbox { Stretch = Stretch.Uniform, Child = surface };
        var previous = host.Content as Image;
        if (previous != null && !double.IsNaN(previous.Width))
        {
            box.Width = previous.Width;
            box.Height = previous.Height;
        }
        host.Content = box;
        surface.LayoutTransform = Transform.Identity;
        Closed += (_, _) => box.Child = null;
    }
}
