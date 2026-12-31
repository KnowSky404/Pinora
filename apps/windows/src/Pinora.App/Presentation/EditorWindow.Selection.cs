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
    private int handle = -1;
    private Point dragStart;
    private double dragScale;
    private bool fillingSelection;
    private bool selectionValid = true;
    private RadioButton SelectButton => ToolButton(MarkTool.Select);

    private void InitializeSelection()
    {
        ApplyShortcut(DuplicateMark, "\uE8C8", Ui.Chinese ? "创建标注副本" : "Duplicate annotation", "Ctrl+D");
        string help = Ui.EditMarkHelp(AutomationProperties.GetAcceleratorKey(DuplicateMark));
        SelectionHint.ToolTip = help;
        AutomationProperties.SetHelpText(SelectionHint, help);
        DuplicateMark.Click += (_, _) => DuplicateSelection();
        CommandIcon.ApplyAction(DeleteMark, "\uE74D", Ui.DeleteMark);
        CommandIcon.ApplyAction(CancelEdit, "\uE711", $"{Ui.Cancel} (Esc)");
        CommandIcon.ApplyAction(ApplyEdit, "\uE73E", $"{Ui.Apply} (Enter)");
        ApplyEdit.Content = Ui.Apply;
        ApplyEdit.Width = 56;
        ApplyEdit.FontWeight = FontWeights.SemiBold;
        EditColor.UseSwatchButton();
        EditAngle.ItemsSource = Angle.ItemsSource;
        EditPattern.ItemsSource = Pattern.ItemsSource;
        EditColor.TextChanged += (_, _) => PreviewStyle();
        EditPattern.SelectionChanged += (_, _) => PreviewStyle();
        EditAngle.SelectionChanged += (_, _) => PreviewStyle();
        EditFontFace.SelectionChanged += (_, _) =>
        {
            if (EditFontFace.SelectedValue is not string name) return;
            EditText.FontFamily = new FontFamily(name);
            PreviewStyle();
        };
        EditWidth.ValueChanged += (_, _) => PreviewStyle();
        EditEffectSize.ValueChanged += (_, _) => UpdateHistoryButtons();
        EditEllipse.Checked += (_, _) => UpdateHistoryButtons();
        EditEllipse.Unchecked += (_, _) => UpdateHistoryButtons();
        TrackComposition(EditText);
        EditText.GotKeyboardFocus += (_, _) => UpdateCompletionHint();
        EditText.LostKeyboardFocus += (_, _) => UpdateCompletionHint();
        EditText.TextChanged += (_, _) => PreviewStyle();
        DeleteMark.Click += (_, _) => DeleteSelection();
        CancelEdit.Click += (_, _) => ClearSelection();
        ApplyEdit.Click += (_, _) => ApplySelected();
    }

    private Mark? UnappliedEffect => surface.Selected is { EffectPixels: > 0 } patch &&
        (patch.Size != (int)EditEffectSize.Value || patch.Ellipse != (EditEllipse.IsChecked == true)) ? patch : null;

    private void ApplySelected()
    {
        if (UnappliedEffect is { } patch)
            _ = ApplyEffectAsync(patch.Bounds, patch);
        else if (CommitSelection()) ClearSelection();
    }

    private void SetSelection(Mark? mark)
    {
        // InlineTools moves the workspace out of the editor's XAML namescope.
        // The prompt and controls must follow the same state even after reparenting.
        surface.Selected = mark;
        SelectionHint.Visibility = ShowWhen(mark == null);
        SelectionBar.Visibility = ShowWhen(mark != null);
        UpdateCompletionHint();
    }

    internal void SelectAt(Point point)
    {
        if (!CommitSelection()) return;
        var mark = Layer.Hit(point, 3 / surface.Scale);
        if (mark == null)
        {
            ClearSelection();
            return;
        }
        InspectMark(mark);
    }

    private void SelectNextLabel()
    {
        var next = Layer.NextLabel(surface.Selected, VisibleImage(surface));
        if (next != null && !ReferenceEquals(next, surface.Selected) && CommitSelection())
            InspectMark(next);
    }

    private void InspectMark(Mark mark)
    {
        SetSelection(mark);
        ReopenToolOptions();
        surface.Cursor = Cursors.SizeAll;
        var style = mark.Appearance;
        EditEffectPanel.Visibility = mark.EffectPixels > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (mark.EffectPixels > 0)
        {
            EditEffectSize.Maximum = mark.Tool == MarkTool.Magnify ? 8 : 128;
            EditEffectSize.Value = mark.Size;
            ConfigureEffect(mark.Tool, EditEffectSize, EditEffectLabel, EditEffectValue);
            EditEllipse.IsChecked = mark.Ellipse;
        }
        DuplicateMark.IsEnabled = style != null;
        bool editable = style != null && mark.Tool != MarkTool.Redact;
        EditText.Visibility = ShowWhen(mark.Tool is MarkTool.Text or MarkTool.Number);
        AutomationProperties.SetName(EditText, mark.Tool == MarkTool.Number ? Ui.StepDescription : Ui.TextToPlace);
        EditColor.Visibility = EditAngle.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
        fillingSelection = true;
        try
        {
            ConfigureWidth(mark.Tool, true);
            EditText.Text = style?.Text ?? "";
            EditText.IsUndoEnabled = false;
            EditText.IsUndoEnabled = true;
            if (style != null)
            {
                if (mark.Tool is MarkTool.Text or MarkTool.Number) EditFontFace.SelectedValue = style.FontName;
                EditWidth.Value = style.Width;
                EditPattern.SelectedItem = style.Pattern;
                EditAngle.SelectedItem = $"{style.Angle}°";
                if (style.Color is SolidColorBrush brush)
                    EditColor.Text = HexColorField.Format(brush.Color);
            }
        }
        finally { fillingSelection = false; }
        if (style == null && mark.Tool != MarkTool.Magnify) surface.Cursor = Cursors.Arrow;
        Status.Text = mark.Tool == MarkTool.Magnify
            ? (Ui.Chinese ? "拖动放大框或用方向键移动，松开后重新取样。" : "Drag the lens or use arrow keys to resample at a new position.")
            : style == null ? Ui.FixedEffect : "";
        string help = style == null ? Status.Text : AutomationProperties.GetHelpText(SelectionHint);
        SelectionBar.ToolTip = help;
        AutomationProperties.SetHelpText(SelectionBar, help);
        surface.Refresh();
    }

    private void BeginSelection(Point point, Point windowPoint, int clicks)
    {
        if (!CommitSelection()) return;
        dragStart = windowPoint;
        dragScale = surface.Scale;
        if (surface.Selected is { HasHandles: true } shape)
        {
            for (int i = 0; i < shape.Points.Length; i++)
            {
                if ((shape.Handle(i) - point).Length * surface.Scale > 6) continue;
                if (surface.CaptureMouse()) handle = i;
                return;
            }
        }
        SelectAt(point);
        if (surface.Selected?.Tool == MarkTool.Magnify)
        {
            surface.CaptureMouse();
            return;
        }
        if (surface.Selected?.Appearance == null) return;
        if (clicks >= 2 && surface.Selected.Tool is MarkTool.Text or MarkTool.Number)
        {
            ShowDetails(true);
            EditText.Focus();
            EditText.SelectAll();
            return;
        }
        surface.CaptureMouse();
    }

    private void PreviewMove(Point windowPoint)
    {
        if (surface.Selected is not { } mark) return;
        var delta = windowPoint - dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            delta = default;
        if (handle >= 0)
        {
            Point point = mark.Handle(handle) + delta / dragScale;
            surface.Draft = Layer.Resize(mark, handle, point);
        }
        else surface.Offset = Layer.Constrain(mark, delta / dragScale);
        surface.Refresh();
    }

    private void SetSelectionValidity(bool valid)
    {
        // A disabled parent during output must not make a valid edit look invalid.
        selectionValid = valid;
        ApplyEdit.IsEnabled = valid;
        UpdateHistoryButtons();
    }

    private void PreviewStyle()
    {
        if (fillingSelection || surface.Selected is not { Appearance: { } style } mark)
            return;
        if (!EditColor.IsValid || EditColor.PreviewColor is not { } color)
        {
            SetSelectionValidity(false);
            Status.Text = Ui.InvalidHexColor;
            return;
        }
        try
        {
            var next = Layer.Restyle(mark, style with
            {
                Text = EditText.Text,
                FontName = mark.Tool is MarkTool.Text or MarkTool.Number && EditFontFace.SelectedValue is string font
                    ? font : style.FontName,
                Color = style.Color is SolidColorBrush original && original.Color == color
                    ? style.Color : HexColorField.FrozenBrush(color),
                Width = EditWidth.Value,
                Pattern = (LinePattern)EditPattern.SelectedItem,
                Angle = int.Parse(((string)EditAngle.SelectedItem)[..^1])
            });
            surface.Draft = ReferenceEquals(next, mark) ? null : next;
            SetSelectionValidity(true);
            Status.Text = "";
        }
        catch (InvalidOperationException error)
        {
            surface.Draft = null;
            SetSelectionValidity(false);
            Status.Text = error.Message;
        }
        surface.Refresh();
    }

    private bool CommitSelection()
    {
        if (surface.Selected == null) return true;
        // Switching tools or selecting another mark must not discard unrendered changes.
        if (UnappliedEffect != null)
        {
            ShowDetails(true);
            Status.Text = Ui.Chinese ? "请先应用或取消当前效果的修改。" : "Apply or cancel the current effect changes first.";
            return false;
        }
        if (!selectionValid) return false;
        return surface.Draft == null || ReplaceSelection(surface.Draft);
    }

    private bool ReplaceSelection(Mark? updated)
    {
        if (surface.Selected is not { } current) return false;
        try
        {
            Layer.ReplaceMark(current, updated);
            SetSelection(updated);
            surface.Draft = null;
            surface.Offset = default;
            RefreshHistory();
            return true;
        }
        catch (InvalidOperationException error)
        {
            Status.Text = error.Message;
            surface.Offset = default;
            surface.Refresh();
            return false;
        }
    }

    internal void MoveSelection(Vector delta)
    {
        if (surface.Selected is { Tool: MarkTool.Magnify } lens && delta != default)
        {
            surface.Offset = default;
            _ = ApplyEffectAsync(lens.Bounds, lens, delta);
            return;
        }
        if (delta == default || !CommitSelection() || surface.Selected is not { Appearance: not null } mark) return;
        ReplaceSelection(Layer.Move(mark, delta));
    }

    private void DuplicateSelection()
    {
        if (!CommitSelection() || surface.Selected is not { Appearance: not null } mark) return;
        try
        {
            SetSelection(Layer.Duplicate(mark));
            surface.Focus();
            RefreshHistory();
        }
        catch (InvalidOperationException error) { Status.Text = error.Message; }
    }

    private void DeleteSelection()
    {
        if (ReplaceSelection(null)) ClearSelection();
    }

    private void ClearSelection()
    {
        if (surface.IsMouseCaptured) surface.ReleaseMouseCapture();
        SetSelection(null);
        surface.Draft = null;
        surface.Offset = default;
        SetSelectionValidity(true);
        EditText.Clear();
        if (Tool == MarkTool.Select)
        {
            surface.Cursor = Cursors.Arrow;
            Status.Text = "";
            surface.Focus();
        }
        surface.Refresh();
    }

    private bool HasSelectionDraft => surface.Draft != null || UnappliedEffect != null || !selectionValid;

    private void History(bool forward)
    {
        // Redo must never act as "discard changes", including when invoked by a shortcut.
        if (forward && !CanRedoAnnotation) return;
        if (!CommitCanvasInput()) return;
        if (HasPolylineDraft) { if (!forward) RemoveVertex(); return; }
        bool discard = HasSelectionDraft;
        ClearSelection();
        if (discard) return;
        if (forward) Layer.Redo();
        else Layer.Undo();
    }

    private bool HandleSelectionKey(KeyEventArgs e, bool repeat)
    {
        if (surface.IsMouseCaptured || !Workspace.IsEnabled) return false;
        var modifiers = Keyboard.Modifiers;
        if (surface.Selected != null && e.Key == Key.Enter && modifiers == ModifierKeys.None &&
            Keyboard.FocusedElement is not (TextBox or ComboBox or System.Windows.Controls.Primitives.ButtonBase))
        {
            if (!repeat) ApplySelected();
            return true;
        }
        if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement == FontFace ||
            Keyboard.FocusedElement == EditFontFace) return false;
        if (e.Key == Key.V && modifiers == ModifierKeys.None)
        {
            surface = FocusedCanvas ?? surface;
            SelectButton.IsChecked = true;
            if (Tool == MarkTool.Select) surface.Focus();
            return true;
        }
        if (surface.Selected == null) return false;
        if (e.Key == Key.D && modifiers == ModifierKeys.Control)
        {
            if (!e.IsRepeat) DuplicateSelection();
            return true;
        }
        // Property controls must not delete the selected mask and return focus to the canvas.
        if (Keyboard.FocusedElement != surface) return false;
        if (e.Key is Key.Delete or Key.Back && modifiers == ModifierKeys.None)
        {
            if (!repeat) DeleteSelection();
            return true;
        }
        if (modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return false;
        int step = modifiers == ModifierKeys.Shift ? 10 : 1;
        switch (e.Key)
        {
            case Key.Left: MoveSelection(new(-step, 0)); break;
            case Key.Right: MoveSelection(new(step, 0)); break;
            case Key.Up: MoveSelection(new(0, -step)); break;
            case Key.Down: MoveSelection(new(0, step)); break;
            default: return false;
        }
        return true;
    }
}
