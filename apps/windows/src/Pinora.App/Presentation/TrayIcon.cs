using System;
using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Pinora.App.Presentation;

internal sealed class TrayIcon : IDisposable
{
    private readonly Icon icon;
    private readonly Forms.ContextMenuStrip menu = new();
    private readonly Forms.NotifyIcon notification = new();

    public TrayIcon(Action capture, Action exit, int hotkeyError)
    {
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/pinora.ico")).Stream;
        using Icon embedded = new(stream);
        icon = (Icon)embedded.Clone();

        try
        {
            menu.Items.Add(hotkeyError == 0 ? "Capture region (Ctrl+Shift+9)" : "Capture region",
                null, (_, _) =>
                {
                    menu.Close();
                    Application.Current.Dispatcher.InvokeAsync(capture, DispatcherPriority.Background);
                });
            if (hotkeyError != 0)
                menu.Items.Add("Ctrl+Shift+9 unavailable").Enabled = false;

            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit Pinora", null, (_, _) => exit());
            notification.Icon = icon;
            notification.ContextMenuStrip = menu;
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
        menu.Dispose();
        icon.Dispose();
    }
}
