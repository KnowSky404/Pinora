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
        if (!SystemParameters.HighContrast)
        {
            Menu.Renderer = new Forms.ToolStripProfessionalRenderer(new TrayColors());
            Menu.ForeColor = Color.FromArgb(32, 56, 47);
            Menu.ShowImageMargin = false;
        }
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        var resource = new Uri("pack://application:,,,/Pinora;component/pinora.ico");
        using var stream = Application.GetResourceStream(resource).Stream;
        using Icon embedded = new(stream);
        icon = (Icon)embedded.Clone();

        try
        {
            Menu.Items.Add(hotkeyError == 0 && shortcut != null ? (Ui.Chinese ? $"区域截图 ({shortcut})" : $"Capture region ({shortcut})") : Ui.CaptureRegion,
                null, (_, _) =>
                {
                    Menu.Close();
                    dispatcher.InvokeAsync(capture, DispatcherPriority.Background);
                });
            if (hotkeyError != 0)
                Menu.Items.Add((Ui.Chinese ? $"{shortcut} 不可用" : $"{shortcut} unavailable")).Enabled = false;

            if (graphics != null)
                Menu.Items.Add(Ui.CaptureViaWindowsGraphicsCapture, null, (_, _) =>
                    dispatcher.InvokeAsync(graphics, DispatcherPriority.Background));
            if (cancel != null)
                Menu.Items.Add(Ui.CancelCapture, null, (_, _) => cancel());
            if (translate != null)
                Menu.Items.Add(Ui.TranslateTextLocallyDialog, null, (_, _) => dispatcher.InvokeAsync(translate, DispatcherPriority.Background));
            if (recent != null)
                Menu.Items.Add(Ui.RecentImagesDialog, null, (_, _) => dispatcher.InvokeAsync(recent, DispatcherPriority.Background));
            if (board != null)
                Menu.Items.Add(Ui.NewWhiteboardDialog, null, (_, _) => dispatcher.InvokeAsync(board, DispatcherPriority.Background));
            if (import != null)
            {
                Menu.Items.Add(Ui.PinImageFileDialog, null, (_, _) => dispatcher.InvokeAsync(() => import(false)));
                Menu.Items.Add(Ui.PinClipboardImageFileOrText, null, (_, _) => dispatcher.InvokeAsync(() => import(true)));
            }
            if (hidePins != null && showPins != null && gather != null)
            {
                var pins = new Forms.ToolStripMenuItem(Ui.Pins);
                pins.DropDownItems.Add(Ui.HideAll, null, (_, _) => hidePins());
                pins.DropDownItems.Add(Ui.ShowAll, null, (_, _) => showPins());
                pins.DropDownItems.Add(Ui.BringAllToThisDisplay, null, (_, _) => gather());
                if (recover != null)
                    pins.DropDownItems.Add(Ui.RestoreMouseInteraction, null, (_, _) => recover());
                if (retain != null && toggleRetain != null && reopen != null)
                {
                    var remember = new Forms.ToolStripMenuItem(Ui.KeepLastClosedPinUntilExit);
                    remember.Click += (_, _) => toggleRetain();
                    pins.DropDownOpening += (_, _) => remember.Checked = retain();
                    pins.DropDownItems.Add(remember);
                    pins.DropDownItems.Add(Ui.ReopenLastClosedSource, null, (_, _) => reopen());
                }
                Menu.Items.Add(pins);
            }
            if (settings != null)
                Menu.Items.Add(Ui.SettingsDialog, null, (_, _) => settings());
            Menu.Items.Add(new Forms.ToolStripSeparator());
            Menu.Items.Add(Ui.ExitPinora, null, (_, _) => exit());
            foreach (Forms.ToolStripItem item in Menu.Items)
                if (item is Forms.ToolStripMenuItem)
                    item.Padding = new Forms.Padding(6, 5, 6, 5);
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

    private sealed class TrayColors : Forms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(252, 253, 252);
        public override Color MenuItemSelected => Color.FromArgb(227, 239, 231);
        public override Color MenuItemBorder => MenuItemSelected;
        public override Color MenuBorder => Color.FromArgb(203, 216, 207);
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
