using System;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Windows.Interop;
using Pinora.Platform.Windows;
using Pinora.App.Workflows;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pinora.App.Presentation;

internal sealed partial class PinWindows
{
    internal Action<CaptureAction, BitmapSource>? Output { get; set; }
    internal Func<BitmapSource, CancellationToken, Task> CopyImage { get; init; } = CaptureOutput.Copy;
    internal Action<string> CopyText { get; init; } = Clipboard.SetText;
}

internal sealed partial class PinWindow
{
    private readonly PinWindows manager;
    private AnnotationLayer? annotation;
    private EditorWindow? editing;

    // A thumbnail stores a detached crop. Zoom and window size do not change its pixels.
    private BitmapSource DisplayedPixels => (BitmapSource)image.Source;

    internal void Send(CaptureAction action)
    {
        if (busy) Hint(Ui.Chinese ? "正在处理贴图，请稍后重试。" : "Pin is busy. Try again shortly.");
        else manager.Output?.Invoke(action, DisplayedPixels);
    }

    private void SaveFullPin()
    {
        if (busy) Hint(Ui.Chinese ? "正在处理贴图，请稍后重试。" : "Pin is busy. Try again shortly.");
        else if (full is { } complete) manager.Output?.Invoke(CaptureAction.Save, complete);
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
        var editor = new EditorWindow(bitmap, async (action, result, token) =>
        {
            if (action == CaptureAction.Pin)
            {
                token.ThrowIfCancellationRequested();
                // Reopening starts a fresh undo stack. Keep only live marks and their source.
                annotation = draft.DraftCopy();
                appearance = default;
                image.Source = original = result;
                return true;
            }

            // Pin copies must not enter the capture history, even while annotating.
            if (action == CaptureAction.Copy)
                await manager.CopyImage(result, token);
            else
                manager.Output?.Invoke(action, result);
            return false;
        }, manager.Preferences with { Export = new() }, draft, commandKeys);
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
            // Only starting an edit should activate the toolbar. Later shows follow the pin.
            editor.ShowActivated = false;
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
    internal void PinKey(object sender, KeyEventArgs e) => InlineKey(e);

    internal void AttachToPin(ScrollViewer host)
    {
        Title = Ui.Chinese ? "贴图标注" : "Annotate pin";
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;
        MinHeight = MinWidth = 0;
        Width = Height = double.NaN;
        MaxWidth = 830;
        Left = Owner.Left;
        Top = Owner.Top + Owner.ActualHeight;
        PreviewKeyDown -= OnKey;
        PreviewKeyDown += (_, e) => InlineKey(e);
        var frame = OverlayWindow.ToolbarFrame(InlineTools(pin: true));
        frame.Margin = new Thickness(9);
        Content = frame;
        bool moved = false;
        AddToolbarGrip().MouseLeftButtonDown += (_, e) =>
        {
            moved = true;
            e.Handled = true;
            DragMove();
        };
        void Position()
        {
            if (!IsLoaded || !IsVisible) return;
            var handle = new WindowInteropHelper(this).Handle;
            if (PinDesktop.Bounds(new WindowInteropHelper(Owner).Handle) is not { } pin ||
                PinDesktop.Bounds(handle) is not { } tools) return;
            var work = NativeDesktop.EnumerateMonitors().MaxBy(m => m.Bounds.Intersect(pin).Area).WorkArea;
            var dpi = VisualTreeHelper.GetDpi(this);
            MaxWidth = Math.Min(830, work.Width / dpi.DpiScaleX);
            MaxHeight = work.Height / dpi.DpiScaleY;
            FitToolbar(MaxWidth - frame.Margin.Left - frame.Margin.Right);
            if (!moved)
            {
                int y = pin.Bottom + tools.Height <= work.Bottom ? pin.Bottom : pin.Y - tools.Height;
                tools = tools with { X = pin.X + (pin.Width - tools.Width) / 2, Y = y };
            }
            NativeDesktop.PlaceWindow(handle, DialogLayout.Fit(tools, work));
        }
        Loaded += (_, _) => Position();
        SizeChanged += (_, _) => Dispatcher.InvokeAsync(Position);
        Stage.Child = null;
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
