using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Data;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class EditorWindow
{
    private readonly ToolbarLayout toolbarLayout;
    private readonly Dictionary<string, ButtonBase> toolbarActions = [];
    private readonly Dictionary<Button, IReadOnlyList<ToolbarGroup>> launchers = [];
    private ToolbarSurface toolbarSurface;
    private double expandedToolbarWidth;
    private bool compactToolbar;
    internal ContextMenu AnnotationMenu { get; } = new() { Placement = PlacementMode.Bottom };

    private void InitializeToolbar()
    {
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

        // One radio group must span both direct and menu tools, even before the window is shown.
        foreach (var button in toolButtons.Values)
        {
            button.Style = (Style)Tools.Resources[typeof(RadioButton)];
            Tools.Children.Remove(button);
        }
        foreach (var button in DrawingRow.Children.OfType<Button>().ToArray()) DrawingRow.Children.Remove(button);
        DrawingRow.Visibility = Visibility.Collapsed;
        ToolStripFrame.SetBinding(VisibilityProperty, new Binding(nameof(Visibility)) { Source = Options });
        ProjectToolbar(ToolbarSurface.Editor);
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

    private void ProjectToolbar(ToolbarSurface context)
    {
        toolbarSurface = context;
        compactToolbar = false;
        RenderToolbar(toolbarLayout.Project(context));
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
        RenderToolbar(toolbarLayout.Project(toolbarSurface, compact));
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
        foreach (var id in projection.Row)
        {
            if (id == "rescue") AddLauncher(id, projection.Groups);
            else if (ToolbarRegistry.Groups.Contains(id)) AddLauncher(id, [projection.Groups.Single(g => g.Id == id)]);
            else
            {
                var button = id == "apply-to-pin" ? PinCommand : toolbarActions[id];
                button.Visibility = Visibility.Visible;
                Commands.Children.Add(button);
            }
        }
        foreach (var id in projection.Groups.SelectMany(group => group.Children))
        {
            var button = toolbarActions[id];
            button.Visibility = Visibility.Collapsed;
            // Hidden radio buttons remain siblings for WPF's mutual exclusion.
            if (button is RadioButton) Commands.Children.Add(button);
        }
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
        foreach (var (launcher, groups) in launchers)
        {
            var selected = groups.SelectMany(g => g.Children).Select(id => toolbarActions[id])
                .OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true);
            AutomationProperties.SetItemStatus(launcher, selected == null ? "" : AutomationProperties.GetName(selected));
            if (selected == null) launcher.ClearValue(BackgroundProperty);
            else launcher.SetResourceReference(BackgroundProperty, "Selected");
        }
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
                var item = CommandIcon.ActionItem(button, id, AutomationProperties.GetName(button), prefix);
                item.Click += (_, _) =>
                {
                    if (!Workspace.IsEnabled || !button.IsEnabled) return;
                    if (button is RadioButton radio) radio.IsChecked = true;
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
