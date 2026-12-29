using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mark = Pinora.App.Presentation.AnnotationLayer.Mark;

namespace Pinora.App.Presentation;

public partial class EditorWindow
{
    // The editor may own several views on different monitors. Only the clicked view
    // hosts a native input control. Keep its anchor and style in source pixels.
    private sealed record CanvasInput(TextBox Field, Mark Anchor)
    {
        internal bool Composing { get; set; }
    }

    private CanvasInput? canvasInput;
    private bool HasCanvasMark => canvasInput is { } draft &&
        (draft.Anchor.Tool == MarkTool.Number || !string.IsNullOrWhiteSpace(draft.Field.Text));

    private void StartCanvasInput(Point point)
    {
        if (!Layer.CanAdd)
        {
            Status.Text = Ui.AnnotationLimitReachedRemoveAMark;
            return;
        }
        var anchor = Layer.FitLabel(CreatePreview([point]));
        bool step = anchor.Tool == MarkTool.Number;
        var style = anchor.Appearance!;
        double scale = surface.Scale;
        double size = step ? AnnotationLayer.CaptionSize(style.Width) : AnnotationLayer.TextSize(style.Width);
        var area = VisibleImage(surface);
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0) return;
        var ink = step ? Brushes.Black : (SolidColorBrush)style.Color;
        var color = ink.Color;
        var field = new TextBox
        {
            MaxLength = 1024,
            FontFamily = new FontFamily(style.FontName),
            FontSize = Math.Max(size, 14 / scale),
            Foreground = ink, CaretBrush = ink,
            Background = color.R * 299 + color.G * 587 + color.B * 114 > 150000 ? Brushes.Black : Brushes.White,
            BorderThickness = new Thickness(1 / scale),
            Padding = new Thickness(1 / scale),
            MinWidth = Math.Min(36 / scale, area.Width), MaxWidth = area.Width, MaxHeight = area.Height,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Cursor = Cursors.IBeam,
            // An empty optional caption must not swallow the next number's click.
            IsHitTestVisible = !step
        };
        field.SetResourceReference(Control.BorderBrushProperty, "Accent");
        if (SystemParameters.HighContrast)
        {
            field.Foreground = field.CaretBrush = SystemColors.WindowTextBrush;
            field.Background = SystemColors.WindowBrush;
        }
        AutomationProperties.SetAutomationId(field, "AnnotationCanvasInput");
        AutomationProperties.SetName(field, step ? Ui.StepDescription : Ui.TextToPlace);
        AutomationProperties.SetHelpText(field, ToolHint(anchor.Tool));
        var draft = canvasInput = new CanvasInput(field, anchor);
        if (step) surface.Preview = anchor;
        field.SizeChanged += (_, e) => PositionInput(field, e.NewSize, anchor, area);
        field.TextChanged += (_, _) =>
        {
            field.IsHitTestVisible = !step || field.Text.Length > 0;
            UpdateHistoryButtons();
        };
        field.AddHandler(TextCompositionManager.PreviewTextInputStartEvent,
            new TextCompositionEventHandler((_, _) => draft.Composing = true), true);
        field.AddHandler(TextCompositionManager.PreviewTextInputEvent,
            new TextCompositionEventHandler((_, _) => draft.Composing = false), true);
        field.LostKeyboardFocus += (_, e) =>
        {
            if (draft == canvasInput && e.NewFocus is not (System.Windows.Controls.ContextMenu or MenuItem))
                CommitCanvasInput();
        };
        surface.Children.Add(field);
        // Position before focus so a scrolled viewport never follows the field
        // to Canvas's default (0,0) while the first layout is pending.
        field.Measure(area.Size);
        PositionInput(field, field.DesiredSize, anchor, area);
        field.Focus();
        RefreshHistory();
    }

    private static Rect VisibleImage(AnnotationSurface view)
    {
        Rect bounds = new(0, 0, view.Width, view.Height);
        // Account for a scrolled zoomed image and the negative origin of a
        // selection spanning multiple overlay windows.
        for (var parent = VisualTreeHelper.GetParent(view); parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not (ScrollContentPresenter or Window)) continue;
            var host = (FrameworkElement)parent;
            var visible = host.TransformToDescendant(view).TransformBounds(new Rect(host.RenderSize));
            bounds.Intersect(visible);
            break;
        }
        return bounds;
    }

    private static void PositionInput(TextBox field, Size size, Mark anchor, Rect visible)
    {
        double x = anchor.Points[0].X, y = anchor.Points[0].Y;
        double w = size.Width, h = size.Height;
        if (anchor.Tool == MarkTool.Number)
        {
            var circle = anchor.Bounds;
            if (circle.Right + 4 + w <= visible.Right) x = circle.Right + 4;
            else if (circle.Left - 4 - w >= visible.Left) x = circle.Left - 4 - w;
            else
            {
                x -= w / 2;
                y = circle.Bottom + 4 + h <= visible.Bottom ? circle.Bottom + 4 + h / 2 : circle.Top - 4 - h / 2;
            }
            y -= h / 2;
        }
        Canvas.SetLeft(field, Math.Clamp(x, visible.Left, Math.Max(visible.Left, visible.Right - w)));
        Canvas.SetTop(field, Math.Clamp(y, visible.Top, Math.Max(visible.Top, visible.Bottom - h)));
    }

    private bool CommitCanvasInput()
    {
        if (canvasInput is not { } draft) return true;
        if (HasCanvasMark)
        {
            try
            {
                var mark = Layer.Restyle(draft.Anchor, draft.Anchor.Appearance! with { Text = draft.Field.Text });
                Layer.Add(mark.Tool, mark.Tool == MarkTool.Text ? Layer.FitLabel(mark) : mark);
            }
            catch (InvalidOperationException error)
            {
                Status.Text = error.Message;
                return false;
            }
        }
        CancelCanvasInput();
        return true;
    }

    private void CancelCanvasInput()
    {
        if (canvasInput is not { } draft) return;
        canvasInput = null;
        surface.Preview = null;
        if (draft.Field.IsKeyboardFocusWithin) surface.Focus();
        surface.Children.Remove(draft.Field);
        RefreshHistory();
    }

    private bool HandleCanvasInputKey(KeyEventArgs e)
    {
        if (canvasInput is not { } draft) return false;
        // Leave IME, selection, clipboard and text undo to WPF. A single Enter
        // must never both finish the label and send the image to the output.
        if (draft.Composing || e.Key == Key.ImeProcessed) return true;
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None && e.Key is Key.Enter or Key.Escape)
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                if (e.Key == Key.Escape) CancelCanvasInput();
                else CommitCanvasInput();
            }
        }
        else if (modifiers == ModifierKeys.Control && e.Key is Key.S or Key.T ||
            modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        {
            e.Handled = true;
            if (!e.IsRepeat) Finish(e.Key == Key.T ? CaptureAction.Pin :
                modifiers == ModifierKeys.Control ? CaptureAction.Save : CaptureAction.QuickSave);
        }
        return true;
    }
}
