using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class EditorWindow
{
    private readonly ToolbarLayout toolbarLayout;
    private readonly string? captureShortcut, pinShortcut;
    private readonly Dictionary<string, ButtonBase> toolbarActions = [];
    private readonly Dictionary<Button, IReadOnlyList<ToolbarGroup>> launchers = [];
    private double expandedToolbarWidth;
    private bool compactToolbar;
    internal ContextMenu AnnotationMenu { get; } = new() { Placement = PlacementMode.Bottom };

    internal string DisplayShortcut(string commandId) =>
        AutomationProperties.GetAcceleratorKey(toolbarActions[commandId]);

    // A saved global binding may win before the editor receives the key.
    private void ApplyShortcut(Button button, string glyph, string label, params string[] shortcuts)
    {
        var available = shortcuts.Where(key => key != captureShortcut && key != pinShortcut).ToArray();
        if (available.Length > 0) label += $" ({string.Join(" / ", available)})";
        CommandIcon.ApplyAction(button, glyph, label);
        AutomationProperties.SetAcceleratorKey(button, available.FirstOrDefault() ?? "");
    }

    private void InitializeToolbar()
    {
        string region = Ui.Chinese ? "框选截图时可用" : "Available while selecting a region";
        foreach (var (id, glyph) in new[] { ("size", "\uE740"), ("scroll", "\uE74B"),
            ("history", "\uE81C"), ("magnifier", "\uE721") })
            toolbarActions.Add(id, ToolbarLabels.Unavailable(id, glyph, "AnnotationAction-" + id, region));
        var initial = toolButtons.FirstOrDefault(pair => pair.Value.IsChecked == true).Value ?? ToolButton(MarkTool.Arrow);
        var annotate = new Button();
        CommandIcon.ApplyAction(annotate, "\uE70F", ToolbarLabels.Command("annotate"));
        annotate.Click += (_, _) => ActivateTool(initial);
        toolbarActions.Add("annotate", annotate);
        toolbarActions.Add("undo", Undo);
        toolbarActions.Add("redo", Redo);
        toolbarActions.Add("options", OptionsButton);
        toolbarActions.Add("ocr", ReadCommand);
        toolbarActions.Add("scan", ScanCommand);
        toolbarActions.Add("upload", UploadCommand);
        toolbarActions.Add("quick-save", QuickSaveCommand);
        toolbarActions.Add("pin", PinCommand);
        toolbarActions.Add("save", SaveCommand);
        toolbarActions.Add("copy", CopyCommand);
        toolbarActions.Add("cancel", CancelCommand);
        toolbarActions.Add("output-options", ExportButton);
        toolbarActions.Add("tools-toggle", toolsToggle);
        foreach (var command in ToolbarRegistry.Commands.Where(c => c.IsDrawing))
            toolbarActions.Add(command.Id, ToolButton(Enum.Parse<MarkTool>(ToolbarRegistry.DrawingName(command.Id))));
        foreach (var (id, button) in toolbarActions)
            if (button is Button) AutomationProperties.SetAutomationId(button, $"AnnotationAction-{id}");
        // Escape can cancel a draft or a selection without exiting the editor.
        AutomationProperties.SetAcceleratorKey(toolsToggle, "E");
        AutomationProperties.SetAcceleratorKey(SelectButton, "V");

        ProjectToolbar();
        SizeChanged += (_, _) =>
        {
            if (!inline) FitToolbar(ActualWidth);
        };
        Closed += (_, _) => AnnotationMenu.IsOpen = false;
        AnnotationMenu.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space && IgnoreToolbarKey(e))
            {
                e.Handled = true;
                return;
            }
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (IgnoreToolbarKey(e)) return;
            AnnotationMenu.IsOpen = false;
            AnnotationMenu.PlacementTarget?.Focus();
        };
    }

    private static bool IgnoreToolbarKey(KeyEventArgs e) =>
        e.IsRepeat || Keyboard.Modifiers != ModifierKeys.None;

    private void ProjectToolbar()
    {
        if (applyToPin)
        {
            ExportButton.IsEnabled = false;
            CommandIcon.DescribeAction(ExportButton, ToolbarLabels.Command("output-options"),
                Ui.Chinese ? "保留贴图原始尺寸，输出样式不可用" : "Output style is unavailable to preserve the pin's dimensions");
        }
        compactToolbar = false;
        RenderToolbar(toolbarLayout.Project());
        var unconstrained = new Size(double.PositiveInfinity, double.PositiveInfinity);
        Commands.Measure(unconstrained);
        // Reserve room for the floating frame and the grip attached by the host.
        expandedToolbarWidth = Commands.DesiredSize.Width + (inline ? 44 : 34);
    }

    internal void FitToolbar(double availableWidth)
    {
        bool compact = !CaptureChromeLayout.FitsExpanded(availableWidth, expandedToolbarWidth);
        if (compact == compactToolbar) return;
        compactToolbar = compact;
        RenderToolbar(toolbarLayout.Project(compact));
    }

    private void RenderToolbar(ToolbarProjection projection)
    {
        bool restoreFocus = Commands.IsKeyboardFocusWithin;
        var focused = Keyboard.FocusedElement as FrameworkElement;
        AnnotationMenu.IsOpen = false;
        launchers.Clear();
        // Leave the draggable grip in place. Buttons are reused so handlers and
        // disabled states do not depend on whether a command currently has a menu.
        foreach (var button in Commands.Children.OfType<ButtonBase>().ToArray()) Commands.Children.Remove(button);
        // Applying edits is a completion action, even if Pin is in a menu, hidden or in overflow.
        bool needsApply = applyToPin && !projection.Row.Contains("pin");
        foreach (var id in projection.Row)
        {
            if (id == "copy" && needsApply)
            {
                var apply = new Button();
                CommandIcon.ApplyAction(apply, "\uE73E", AutomationProperties.GetName(PinCommand));
                CommandIcon.MakePrimary(apply);
                AutomationProperties.SetAutomationId(apply, "AnnotationApplyToPin");
                AutomationProperties.SetAcceleratorKey(apply, AutomationProperties.GetAcceleratorKey(PinCommand));
                apply.Click += PinClick;
                Commands.Children.Add(apply);
            }
            if (id == "rescue") AddLauncher(id, projection.Groups);
            else if (ToolbarRegistry.Groups.Contains(id)) AddLauncher(id, [projection.Groups.Single(g => g.Id == id)]);
            else
            {
                var button = toolbarActions[id];
                button.Visibility = Visibility.Visible;
                Commands.Children.Add(button);
            }
        }
        // V, the default tool and dragging existing text can still activate a hidden
        // radio. WPF requires every drawing radio to share a logical parent.
        foreach (var button in toolButtons.Values)
        {
            if (button.Parent == Commands) continue;
            button.Visibility = Visibility.Collapsed;
            Commands.Children.Add(button);
        }
        Commands.GroupCommands(needsApply ? projection.Row.SkipLast(1).Append("pin").Append("copy") : projection.Row);
        UpdateGroupSelection();

        if (restoreFocus)
        {
            if (focused?.IsVisible == true) focused.Focus();
            else (launchers.Keys.FirstOrDefault() ?? CancelCommand).Focus();
        }
    }

    private void AddLauncher(string id, IReadOnlyList<ToolbarGroup> groups)
    {
        var launcher = new Button();
        CommandIcon.ApplyAction(launcher, id == "rescue" ? "\uE712" : ToolbarLabels.Glyph(id),
            id == "rescue" ? Ui.CaptureMoreActions : ToolbarLabels.Group(id));
        launcher.Content = CommandIcon.MenuSymbol(ToolbarLabels.Glyph(id));
        AutomationProperties.SetAutomationId(launcher, $"AnnotationGroup-{id}");
        launcher.Click += (_, _) => OpenGroup(launcher, groups);
        launchers.Add(launcher, groups);
        Commands.Children.Add(launcher);
    }

    private void UpdateGroupSelection()
    {
        UpdateActiveHint();
        foreach (var (launcher, groups) in launchers)
        {
            string? active = groups.SelectMany(g => g.Children)
                .FirstOrDefault(id => toolbarActions[id] is RadioButton { IsChecked: true });
            var selected = active == null ? null : toolbarActions[active];
            // A menu represents the current tool even when the user moved it to a different group.
            launcher.Content = active == null || compactToolbar
                ? CommandIcon.MenuSymbol(ToolbarLabels.Glyph(compactToolbar ? "rescue" : groups[0].Id))
                : CommandIcon.ActiveToolSymbol(active);
            string tool = selected == null ? "" : AutomationProperties.GetName(selected);
            AutomationProperties.SetItemStatus(launcher, tool);
            string name = AutomationProperties.GetName(launcher);
            if (inline) CommandIcon.DescribeAction(launcher, name, tool.Length == 0 ? name : $"{name} · {tool}");
            launcher.SetResourceReference(ForegroundProperty, selected == null ? "ToolbarInk" : "ToolbarEmphasis");
            launcher.SetResourceReference(BackgroundProperty, selected == null ? "ToolbarSurface" : "ToolbarSelected");
            launcher.SetResourceReference(BorderBrushProperty, "ToolbarActiveEdge");
            launcher.BorderThickness = new Thickness(selected == null ? 0 : 1);
        }
    }

    private void ActivateTool(RadioButton radio)
    {
        if (radio.IsChecked == true) ReopenToolOptions();
        else radio.IsChecked = true;
    }

    private void OpenGroup(Button launcher, IReadOnlyList<ToolbarGroup> groups)
    {
        AnnotationMenu.Items.Clear();
        foreach (var group in groups)
        {
            foreach (var id in group.Children)
            {
                var button = toolbarActions[id];
                string prefix = compactToolbar ? ToolbarLabels.Group(group.Id) + " · " : "";
                var label = id == "pin" && applyToPin ? (Ui.Chinese ? "应用到当前贴图" : "Apply to pin") : null;
                var item = CommandIcon.ActionItem(button, id, prefix, label);
                item.Click += (_, _) =>
                {
                    if (!Workspace.IsEnabled || !button.IsEnabled) return;
                    if (button is RadioButton radio) ActivateTool(radio);
                    else button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                };
                AnnotationMenu.Items.Add(item);
            }
        }
        AutomationProperties.SetName(AnnotationMenu, AutomationProperties.GetName(launcher));
        AnnotationMenu.PlacementTarget = launcher;
        launcher.Focus();
        AnnotationMenu.IsOpen = true;
    }
}
