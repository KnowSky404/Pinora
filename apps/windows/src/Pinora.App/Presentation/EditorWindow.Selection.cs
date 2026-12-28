using System;
using System.Windows;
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
    private RadioButton SelectButton => ToolButton(MarkTool.Select);

    private void InitializeSelection()
    {
        CommandIcon.ApplyAction(DuplicateMark, "\uE8C8", Ui.Chinese ? "创建标注副本 (Ctrl+D)" : "Duplicate annotation (Ctrl+D)");
        DuplicateMark.Click += (_, _) => DuplicateSelection();
        CommandIcon.ApplyAction(DeleteMark, "\uE74D", Ui.DeleteMark);
        CommandIcon.ApplyAction(CancelEdit, "\uE711", $"{Ui.Cancel} (Esc)");
        CommandIcon.ApplyAction(ApplyEdit, "\uE73E", $"{Ui.Apply} (Enter)");
        EditAngle.ItemsSource = Angle.ItemsSource;
        EditPattern.ItemsSource = Pattern.ItemsSource;
        EditColor.TextChanged += (_, _) => PreviewStyle();
        EditPattern.SelectionChanged += (_, _) => PreviewStyle();
        EditAngle.SelectionChanged += (_, _) => PreviewStyle();
        EditWidth.ValueChanged += (_, _) => PreviewStyle();
        EditText.TextChanged += (_, _) => PreviewStyle();
        DeleteMark.Click += (_, _) => DeleteSelection();
        CancelEdit.Click += (_, _) => ClearSelection();
        ApplyEdit.Click += (_, _) => ApplySelected();
    }

    private void ApplySelected()
    {
        if (surface.Selected is { EffectPixels: > 0 } patch)
        {
            if (patch.Size != (int)EditEffectSize.Value || patch.Ellipse != (EditEllipse.IsChecked == true))
                ApplyEffect(patch.Bounds, patch);
            else ClearSelection();
        }
        else if (CommitSelection()) ClearSelection();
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
        surface.Selected = mark;
        surface.Cursor = Cursors.SizeAll;
        SelectionBar.Visibility = Visibility.Visible;
        var style = mark.Appearance;
        EditEffectPanel.Visibility = mark.EffectPixels > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (mark.EffectPixels > 0)
        {
            EditEffectSize.Maximum = mark.Tool == MarkTool.Magnify ? 8 : 128;
            EditEffectSize.Value = mark.Size;
            EditEffectSize.ToolTip = mark.Tool == MarkTool.Magnify ? Ui.Magnification : Ui.SizeInPixels;
            EditEllipse.IsChecked = mark.Ellipse;
        }
        DuplicateMark.IsEnabled = style != null;
        bool editable = style != null && mark.Tool != MarkTool.Redact;
        EditText.Visibility = mark.Tool is MarkTool.Text or MarkTool.Number ? Visibility.Visible : Visibility.Collapsed;
        EditColor.Visibility = EditAngle.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
        EditWidth.Visibility = editable && mark.Tool != MarkTool.AreaBrush ? Visibility.Visible : Visibility.Collapsed;
        EditPattern.Visibility = mark.Tool is MarkTool.Rectangle or MarkTool.Ellipse or MarkTool.Arrow or MarkTool.Line or MarkTool.Polyline or MarkTool.Pencil
            ? Visibility.Visible : Visibility.Collapsed;
        fillingSelection = true;
        try
        {
            EditText.Text = style?.Text ?? "";
            EditText.IsUndoEnabled = false;
            EditText.IsUndoEnabled = true;
            if (style != null)
            {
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
            : style == null ? Ui.FixedEffect : Ui.EditMark;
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

    private void PreviewStyle()
    {
        if (fillingSelection || surface.Selected is not { Appearance: { } style } mark)
            return;
        if (!EditColor.IsValid || EditColor.PreviewColor is not { } color)
        {
            ApplyEdit.IsEnabled = false;
            return;
        }
        try
        {
            var next = Layer.Restyle(mark, style with
            {
                Text = EditText.Text,
                Color = style.Color is SolidColorBrush original && original.Color == color
                    ? style.Color : HexColorField.FrozenBrush(color),
                Width = EditWidth.Value,
                Pattern = (LinePattern)EditPattern.SelectedItem,
                Angle = int.Parse(((string)EditAngle.SelectedItem)[..^1])
            });
            surface.Draft = ReferenceEquals(next, mark) ? null : next;
            ApplyEdit.IsEnabled = true;
            Status.Text = Ui.EditMark;
        }
        catch (InvalidOperationException error)
        {
            surface.Draft = null;
            ApplyEdit.IsEnabled = false;
            Status.Text = error.Message;
        }
        surface.Refresh();
    }

    private bool CommitSelection()
    {
        if (surface.Selected == null) return true;
        if (!ApplyEdit.IsEnabled) return false;
        return surface.Draft == null || ReplaceSelection(surface.Draft);
    }

    private bool ReplaceSelection(Mark? updated)
    {
        if (surface.Selected is not { } current) return false;
        try
        {
            Layer.ReplaceMark(current, updated);
            surface.Selected = updated;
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
            ApplyEffect(lens.Bounds, lens, delta);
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
            surface.Selected = Layer.Duplicate(mark);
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
        surface.Selected = surface.Draft = null;
        surface.Offset = default;
        SelectionBar.Visibility = Visibility.Collapsed;
        ApplyEdit.IsEnabled = true;
        EditText.Clear();
        if (Tool == MarkTool.Select)
        {
            surface.Cursor = Cursors.Arrow;
            Status.Text = "";
            surface.Focus();
        }
        surface.Refresh();
    }

    private void History(bool forward)
    {
        if (!CommitCanvasInput()) return;
        if (HasPolylineDraft) { if (!forward) RemoveVertex(); return; }
        bool discard = surface.Draft != null || !ApplyEdit.IsEnabled;
        ClearSelection();
        if (discard) return;
        if (forward) Layer.Redo();
        else Layer.Undo();
    }

    private bool HandleSelectionKey(KeyEventArgs e)
    {
        if (surface.IsMouseCaptured || !Workspace.IsEnabled) return false;
        var modifiers = Keyboard.Modifiers;
        if (surface.Selected != null && e.Key == Key.Enter && modifiers == ModifierKeys.None &&
            (Keyboard.FocusedElement == EditText || Keyboard.FocusedElement == surface))
        {
            ApplySelected();
            return true;
        }
        if (Keyboard.FocusedElement is TextBox) return false;
        if (e.Key == Key.V && modifiers == ModifierKeys.None)
        {
            SelectButton.IsChecked = true;
            surface.Focus();
            return true;
        }
        if (surface.Selected == null) return false;
        if (e.Key == Key.D && modifiers == ModifierKeys.Control)
        {
            if (!e.IsRepeat) DuplicateSelection();
            return true;
        }
        if (e.Key is Key.Delete or Key.Back && modifiers == ModifierKeys.None)
        {
            DeleteSelection();
            return true;
        }
        if (Keyboard.FocusedElement != surface || modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return false;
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
