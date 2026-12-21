using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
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
        foreach (var command in ToolbarRegistry.Commands.Where(c => c.Segment == "drawing"))
            toolbarActions.Add(command.Id, ToolButton(Enum.Parse<MarkTool>(ToolbarRegistry.DrawingName(command.Id))));
        foreach (var (id, button) in toolbarActions)
            if (button is Button) AutomationProperties.SetAutomationId(button, $"AnnotationAction-{id}");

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
        DrawingRow.Measure(unconstrained);
        Commands.Measure(unconstrained);
        // Include the surrounding frame, and reserve the inline grip before it is attached.
        expandedToolbarWidth = inline
            ? Math.Max(DrawingRow.DesiredSize.Width + 18, Commands.DesiredSize.Width + 44)
            : Math.Max(DrawingRow.DesiredSize.Width + 38, Commands.DesiredSize.Width + 34);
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
        bool restoreFocus = Commands.IsKeyboardFocusWithin || DrawingRow.IsKeyboardFocusWithin;
        var focused = Keyboard.FocusedElement as FrameworkElement;
        AnnotationMenu.IsOpen = false;
        launchers.Clear();
        // Keep the grip, and preserve the existing command instances and their event handlers.
        foreach (var button in Commands.Children.OfType<Button>().ToArray()) Commands.Children.Remove(button);
        foreach (var button in DrawingRow.Children.OfType<Button>().ToArray()) DrawingRow.Children.Remove(button);
        foreach (var button in toolButtons.Values) Tools.Children.Remove(button);

        Commands.Children.Add(CancelCommand);
        if (inline) Commands.Children.Add(toolsToggle);
        var edit = inline ? Commands : DrawingRow;
        foreach (var id in projection.Primary)
        {
            var button = toolbarActions[id];
            button.Visibility = Visibility.Visible;
            if (button is RadioButton) Tools.Children.Add(button);
            else if (ToolbarRegistry.Get(id).Segment == "edit") edit.Children.Add(button);
        }
        // Hidden radio buttons remain siblings so selecting a menu tool or pressing V
        // deselects the previous tool through the same WPF radio group.
        foreach (var id in projection.Groups.SelectMany(group => group.Children))
        {
            var button = toolbarActions[id];
            button.Visibility = Visibility.Collapsed;
            if (button is RadioButton) Tools.Children.Add(button);
        }
        if (!applyToPin) edit.Children.Add(ExportButton);
        ToolSeparator.Visibility = inline || !Tools.Children.OfType<RadioButton>().Any(b => b.Visibility == Visibility.Visible)
            ? Visibility.Collapsed : Visibility.Visible;

        bool alphaQuickSave = !toolbarLayout.SharedOrder && projection.Primary.Contains("quick-save");
        foreach (var id in projection.Primary)
            if (ToolbarRegistry.Get(id).Segment == "common" && !(alphaQuickSave && id == "quick-save"))
                Commands.Children.Add(toolbarActions[id]);
        if (compactToolbar && projection.Groups.Count != 0)
            AddLauncher("rescue", projection.Groups);
        else
            foreach (var group in projection.Groups) AddLauncher(group.Id, [group]);
        if (!applyToPin) Commands.Children.Add(PinCommand);
        if (alphaQuickSave) Commands.Children.Add(QuickSaveCommand);
        Commands.Children.Add(SaveCommand);
        Commands.Children.Add(CopyCommand);
        if (applyToPin) Commands.Children.Add(PinCommand);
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
            if (AnnotationMenu.Items.Count != 0) AnnotationMenu.Items.Add(new Separator());
            foreach (var id in group.Children)
            {
                var button = toolbarActions[id];
                var item = new MenuItem { MinHeight = 30, IsEnabled = button.IsEnabled };
                if (button is RadioButton tool)
                {
                    var icon = new System.Windows.Shapes.Path
                    {
                        Data = (Geometry)tool.Tag, Width = 20, Height = 20, StrokeThickness = 1.65,
                        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                        StrokeLineJoin = PenLineJoin.Round
                    };
                    icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Ink");
                    item.Header = icon;
                    item.IsChecked = tool.IsChecked == true;
                }
                else item.Header = CommandIcon.Symbol(((TextBlock)button.Content).Text);
                string prefix = compactToolbar ? ToolbarLabels.Group(group.Id) + " · " : "";
                CommandIcon.DescribeAction(item, prefix + AutomationProperties.GetName(button),
                    prefix + AutomationProperties.GetHelpText(button));
                AutomationProperties.SetAutomationId(item, AutomationProperties.GetAutomationId(button) + "MenuItem");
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
