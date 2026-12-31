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
    // The editor may own several views on different monitors. Only the active view
    // hosts a native input control. Keep its anchor and style in source pixels.
    private sealed record CanvasInput(TextBox Field, Mark Anchor);

    private CanvasInput? canvasInput;
    private UIElement? composingScope;
    private bool HasCanvasMark => canvasInput is { } draft &&
        (draft.Anchor.Tool == MarkTool.Number || !string.IsNullOrWhiteSpace(draft.Field.Text));

    private void StartCanvasInput(Point? point = null)
    {
        if (!Layer.CanAdd)
        {
            Status.Text = Ui.AnnotationLimitReachedRemoveAMark;
            return;
        }
        var area = VisibleImage(surface);
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0) return;
        var position = point ?? new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
        var anchor = Layer.FitLabel(CreatePreview([position]));
        bool step = anchor.Tool == MarkTool.Number;
        var style = anchor.Appearance!;
        double scale = surface.Scale;
        double size = step ? AnnotationLayer.CaptionSize(style.Width) : AnnotationLayer.TextSize(style.Width);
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
        AutomationProperties.SetHelpText(field, InputHint(anchor.Tool));
        var draft = canvasInput = new CanvasInput(field, anchor);
        if (step) surface.Preview = anchor;
        field.SizeChanged += (_, e) => PositionInput(field, e.NewSize, anchor, area);
        field.TextChanged += (_, _) =>
        {
            field.IsHitTestVisible = !step || field.Text.Length > 0;
            UpdateHistoryButtons();
        };
        TrackComposition(field);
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
        if (!inline && Status.Text == ToolHint(anchor.Tool)) Status.Text = "";
        field.Focus();
        UpdateCompletionHint();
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
        if (!inline && Status.Text.Length == 0) Status.Text = ToolHint(draft.Anchor.Tool);
        UpdateCompletionHint();
        RefreshHistory();
    }

    private void TrackComposition(UIElement scope)
    {
        void Start(object sender, TextCompositionEventArgs args)
        {
            if (scope is not TextBox && Keyboard.FocusedElement is not TextBox) return;
            composingScope = scope;
            UpdateCompletionHint();
        }
        void End()
        {
            if (composingScope != scope) return;
            composingScope = null;
            UpdateCompletionHint();
        }
        scope.AddHandler(TextCompositionManager.PreviewTextInputStartEvent, new TextCompositionEventHandler(Start), true);
        scope.AddHandler(TextCompositionManager.PreviewTextInputUpdateEvent, new TextCompositionEventHandler(Start), true);
        scope.AddHandler(TextCompositionManager.PreviewTextInputEvent, new TextCompositionEventHandler((_, _) => End()), true);
        scope.LostKeyboardFocus += (_, _) => End();
    }

    private static string InputHint(MarkTool tool) => tool == MarkTool.Number
        ? Ui.Chinese ? "Enter 确认编号和说明 · Esc 取消本步" : "Enter confirms step and caption · Esc cancels this step"
        : Ui.Chinese ? "Enter 确认文字 · Esc 取消本条" : "Enter confirms text · Esc cancels this label";

    private void UpdateCompletionHint()
    {
        bool canvas = Keyboard.FocusedElement is AnnotationSurface view && drawing.Views.Contains(view);
        string hint = "";
        if (composingScope != null)
            hint = Ui.Chinese ? "正在输入，Enter 和 Esc 由输入法处理" : "The input method controls Enter and Esc";
        else if (canvasInput is { } draft)
            hint = InputHint(draft.Anchor.Tool);
        else if (canvas && HasPolylineDraft && Status.Text.Length == 0)
        {
            if (points.Count == 1)
                hint = Ui.Chinese ? "再单击一点继续折线 · Esc 取消" : "Click a second point · Esc to cancel";
            else
                hint = Ui.Chinese ? $"{points.Count} 个顶点 · Enter 完成 · Backspace 退点 · Esc 取消"
                    : $"{points.Count} points · Enter to finish · Backspace to undo a point · Esc to cancel";
        }
        else if (surface.Selected != null && (canvas || EditText.IsKeyboardFocused))
            hint = Ui.Chinese ? "Enter 应用当前标注 · Esc 取消修改" : "Enter applies this annotation · Esc cancels changes";
        else if (inline && canvas && Tool is MarkTool.Text or MarkTool.Number or MarkTool.Select)
        {
            hint = applyToPin
                ? Ui.Chinese ? "Enter 应用到当前贴图" : "Enter applies changes to this pin"
                : Ui.Chinese ? "Enter 完成并复制" : "Enter finishes and copies";
            if (Tool != MarkTool.Select)
                hint = (Ui.Chinese ? "空格在中心放置 · " : "Space to place at center · ") + hint;
        }
        CompletionHint.Text = hint;
        CompletionHint.Visibility = ShowWhen(hint.Length != 0);
    }

    // Returning true leaves native input alone unless we explicitly handled a draft key.
    // Never pass an IME or popup key on to the inline Enter-to-finish fallback.
    private bool HandleLocalInput(KeyEventArgs e, bool repeat)
    {
        if (composingScope != null || e.Key is Key.ImeProcessed or Key.DeadCharProcessed ||
            Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true } or ComboBoxItem ||
            e.OriginalSource is ComboBox { IsDropDownOpen: true } or ComboBoxItem ||
            HexColorField.HandlePickerInput(e)) return true;
        if (e.Key == Key.Enter && (Keyboard.FocusedElement is Slider || e.OriginalSource is Slider)) return true;
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None && Keyboard.FocusedElement is TextBox &&
            (ExportOptions.IsKeyboardFocusWithin || CustomColor.IsKeyboardFocusWithin))
        {
            // Even if focus cannot move, this press must not cancel a draft or close the editor.
            e.Handled = true;
            if (!e.IsRepeat) FocusDrawing();
            return true;
        }
        bool creating = canvasInput != null;
        if (!creating && Keyboard.FocusedElement != EditText && e.OriginalSource != EditText)
            return e.Key is Key.Back or Key.Enter && (Keyboard.FocusedElement is TextBox || e.OriginalSource is TextBox);

        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None && e.Key is Key.Enter or Key.Escape)
        {
            e.Handled = true;
            if (repeat) return true;
            if (creating)
            {
                if (e.Key == Key.Escape) CancelCanvasInput();
                else CommitCanvasInput();
            }
            else if (e.Key == Key.Escape) ClearSelection();
            else ApplySelected();
        }
        else if (creating && (modifiers == ModifierKeys.Control && e.Key is Key.S or Key.T ||
            modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S))
        {
            e.Handled = true;
            if (!repeat) Finish(e.Key == Key.T ? CaptureAction.Pin :
                modifiers == ModifierKeys.Control ? CaptureAction.Save : CaptureAction.QuickSave);
        }
        return true;
    }
}
