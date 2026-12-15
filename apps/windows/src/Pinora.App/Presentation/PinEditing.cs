using System;
using System.Threading.Tasks;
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
            annotation = draft;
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
        var work = SystemParameters.WorkArea;
        Left = Math.Clamp(Owner.Left, work.Left, Math.Max(work.Left, work.Right - Width));
        Top = Math.Clamp(Owner.Top + Owner.ActualHeight + 6 + Height <= work.Bottom
            ? Owner.Top + Owner.ActualHeight + 6 : Owner.Top - Height - 6, work.Top, Math.Max(work.Top, work.Bottom - Height));
        ExportButton.Visibility = Zoom.Visibility = Visibility.Collapsed;
        CommandIcon.Apply(PinCommand, "\uE73E", Ui.Chinese ? "应用到当前贴图 (Ctrl+T)" : "Apply to pin (Ctrl+T)");
        Commands.Children.Remove(PinCommand);
        Commands.Children.Add(PinCommand);
        Viewport.Content = null;
        Viewport.Visibility = Visibility.Collapsed;
        Stage.Background = Brushes.Transparent;
        Stage.SetBinding(IsEnabledProperty, new System.Windows.Data.Binding(nameof(IsEnabled)) { Source = Workspace });
        var box = new Viewbox { Stretch = Stretch.Uniform, Child = Stage };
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
