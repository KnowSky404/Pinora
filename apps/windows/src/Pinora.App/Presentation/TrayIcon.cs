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

    public TrayIcon(Action capture, Action exit, int hotkeyError)
    {
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        var resource = new Uri("pack://application:,,,/Pinora;component/pinora.ico");
        using var stream = Application.GetResourceStream(resource).Stream;
        using Icon embedded = new(stream);
        icon = (Icon)embedded.Clone();

        try
        {
            Menu.Items.Add(hotkeyError == 0 ? "Capture region (Ctrl+Shift+9)" : "Capture region",
                null, (_, _) =>
                {
                    Menu.Close();
                    dispatcher.InvokeAsync(capture, DispatcherPriority.Background);
                });
            if (hotkeyError != 0)
                Menu.Items.Add("Ctrl+Shift+9 unavailable").Enabled = false;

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
