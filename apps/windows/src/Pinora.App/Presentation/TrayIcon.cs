using System;
using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Pinora.App.Presentation;

internal sealed class TrayIcon : IDisposable
{
    private readonly Icon icon;
    internal Forms.ContextMenuStrip Menu { get; } = new();
    private readonly Forms.NotifyIcon notification = new();

    public TrayIcon(Action capture, Action exit, int hotkeyError, string? shortcut = "Ctrl+Shift+9", Action? settings = null, Action? cancel = null,
        Action? hidePins = null, Action? showPins = null, Action? gather = null, Action? board = null,
        Action<bool>? import = null, Action? recent = null, Action? translate = null, Action? recover = null,
        Func<bool>? retain = null, Action? toggleRetain = null, Action? reopen = null, Action? graphics = null)
    {
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        var resource = new Uri("pack://application:,,,/Pinora;component/pinora.ico");
        using var stream = Application.GetResourceStream(resource).Stream;
        using Icon embedded = new(stream);
        icon = (Icon)embedded.Clone();

        try
        {
            Menu.Items.Add(hotkeyError == 0 && shortcut != null ? $"Capture region ({shortcut})" : "Capture region",
                null, (_, _) =>
                {
                    Menu.Close();
                    dispatcher.InvokeAsync(capture, DispatcherPriority.Background);
                });
            if (hotkeyError != 0)
                Menu.Items.Add($"{shortcut} unavailable").Enabled = false;

            if (graphics != null)
                Menu.Items.Add("Capture via Windows Graphics Capture", null, (_, _) =>
                    dispatcher.InvokeAsync(graphics, DispatcherPriority.Background));
            if (cancel != null)
                Menu.Items.Add("Cancel capture", null, (_, _) => cancel());
            if (translate != null)
                Menu.Items.Add("Translate text locally…", null, (_, _) => dispatcher.InvokeAsync(translate, DispatcherPriority.Background));
            if (recent != null)
                Menu.Items.Add("Recent images…", null, (_, _) => dispatcher.InvokeAsync(recent, DispatcherPriority.Background));
            if (board != null)
                Menu.Items.Add("New whiteboard…", null, (_, _) => dispatcher.InvokeAsync(board, DispatcherPriority.Background));
            if (import != null)
            {
                Menu.Items.Add("Pin image file…", null, (_, _) => dispatcher.InvokeAsync(() => import(false)));
                Menu.Items.Add("Pin clipboard image, file or text", null, (_, _) => dispatcher.InvokeAsync(() => import(true)));
            }
            if (hidePins != null && showPins != null && gather != null)
            {
                var pins = new Forms.ToolStripMenuItem("Pins");
                pins.DropDownItems.Add("Hide all", null, (_, _) => hidePins());
                pins.DropDownItems.Add("Show all", null, (_, _) => showPins());
                pins.DropDownItems.Add("Bring all to this display", null, (_, _) => gather());
                if (recover != null)
                    pins.DropDownItems.Add("Restore mouse interaction", null, (_, _) => recover());
                if (retain != null && toggleRetain != null && reopen != null)
                {
                    var remember = new Forms.ToolStripMenuItem("Keep last closed pin until exit");
                    remember.Click += (_, _) => toggleRetain();
                    pins.DropDownOpening += (_, _) => remember.Checked = retain();
                    pins.DropDownItems.Add(remember);
                    pins.DropDownItems.Add("Reopen last closed source", null, (_, _) => reopen());
                }
                Menu.Items.Add(pins);
            }
            if (settings != null)
                Menu.Items.Add("Settings…", null, (_, _) => settings());
            Menu.Items.Add(new Forms.ToolStripSeparator());
            Menu.Items.Add("Exit Pinora", null, (_, _) => exit());
            notification.Icon = icon;
            notification.ContextMenuStrip = Menu;
            notification.Text = "Pinora Native";
            notification.DoubleClick += (_, _) => capture();
            notification.Visible = true;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void ShowMessage(string message, Forms.ToolTipIcon kind) =>
        notification.ShowBalloonTip(5000, "Pinora Native", message, kind);

    public void Dispose()
    {
        notification.Visible = false;
        notification.Dispose();
        Menu.Dispose();
        icon.Dispose();
    }
}
