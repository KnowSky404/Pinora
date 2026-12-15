using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Pinora.App.Presentation;

internal sealed class HomeWindow : Window
{
    internal HomeWindow(string? shortcut, Action capture, Action recent, Action board,
        Action clipboard, Action file, Action settings)
    {
        Title = Ui.Chinese ? "Pinora · 主页" : "Pinora · Home";
        SetResourceReference(StyleProperty, "Dialog");
        Width = 470;
        Height = 365;
        MinWidth = 330;
        MinHeight = 220;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        DialogLayout.Track(this);
        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 20) };
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Button Command(string title, Action action)
        {
            var button = new Button { Content = title, MinHeight = 48 };
            button.Click += (_, _) =>
            {
                Close();
                Dispatcher.InvokeAsync(action, System.Windows.Threading.DispatcherPriority.Background);
            };
            return button;
        }
        var header = new DockPanel { Margin = new Thickness(3, 0, 3, 16) };
        var preferences = Command(Ui.Settings, settings);
        preferences.MinHeight = 32;
        DockPanel.SetDock(preferences, Dock.Right);
        header.Children.Add(preferences);
        header.Children.Add(new TextBlock { Text = "Pinora", FontSize = 26,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(header);
        var start = Command(shortcut == null ? Ui.CaptureRegion : $"{Ui.CaptureRegion}     {shortcut}", capture);
        start.SetResourceReference(StyleProperty, "Primary");
        start.FontSize = 16;
        start.MinHeight = 62;
        panel.Children.Add(start);
        var shortcuts = new UniformGrid { Columns = 2, Margin = new Thickness(0, 10, 0, 0) };
        shortcuts.Children.Add(Command(Ui.RecentImagesDialog, recent));
        shortcuts.Children.Add(Command(Ui.NewWhiteboardDialog, board));
        shortcuts.Children.Add(Command(Ui.Chinese ? "剪贴板贴图" : "Pin clipboard", clipboard));
        shortcuts.Children.Add(Command(Ui.PinImageFileDialog, file));
        panel.Children.Add(shortcuts);
        var hint = new TextBlock { Text = Ui.Chinese ? "关闭主页后，Pinora 仍在系统托盘运行。" :
            "Pinora stays in the system tray when you close Home.", TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4, 16, 4, 0), FontSize = 12 };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        panel.Children.Add(hint);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}
