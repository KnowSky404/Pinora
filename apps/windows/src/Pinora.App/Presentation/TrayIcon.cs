using System;
using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Pinora.App.Presentation;

internal sealed class TrayIcon : IDisposable
{
    private readonly Icon icon;

    private Forms.ToolStripMenuItem Command(string label, Action? action = null)
    {
        var item = new Forms.ToolStripMenuItem(label.Replace("&", "&&"))
        {
            AccessibleName = label, AutoToolTip = false, ToolTipText = label,
            Padding = new Forms.Padding(6, 6, 6, 6)
        };
        if (action != null)
            item.Click += (_, _) => action();
        return item;
    }

    internal Forms.ContextMenuStrip Menu { get; } = new();
    private readonly Forms.NotifyIcon notification = new();

    public TrayIcon(Action capture, Action exit, int hotkeyError, string? shortcut = "Ctrl+Shift+9", Action? settings = null, Action? cancel = null,
        Action? hidePins = null, Action? showPins = null, Action? gather = null, Action? board = null,
        Action<bool>? import = null, Action? recent = null, Action? translate = null, Action? recover = null,
        Func<bool>? retain = null, Action? toggleRetain = null, Action? reopen = null, Action? graphics = null,
        Func<(int Number, string Label, Guid Id)[]>? entries = null, Action<Guid>? recoverPin = null, Action? groups = null)
    {
        if (!SystemParameters.HighContrast)
        {
            Menu.Renderer = new Forms.ToolStripProfessionalRenderer(new TrayColors(false));
            Menu.ForeColor = Color.FromArgb(32, 56, 47);
        }
        Menu.ShowImageMargin = false;
        Menu.ShowItemToolTips = false;
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        var resource = new Uri("pack://application:,,,/Pinora;component/pinora.ico");
        using var stream = Application.GetResourceStream(resource).Stream;
        using Icon embedded = new(stream);
        icon = (Icon)embedded.Clone();

        try
        {
            void Add(string label, Action handler) =>
                Menu.Items.Add(Command(label, handler));
            void Later(Action handler) => dispatcher.InvokeAsync(handler, DispatcherPriority.Background);

            var captureLabel = hotkeyError == 0 && shortcut != null ? $"{Ui.CaptureRegion} ({shortcut})" : Ui.CaptureRegion;
            Add(captureLabel, () => { Menu.Close(); Later(capture); });
            if (hotkeyError != 0)
            {
                var warning = Command(Ui.Chinese ? $"{shortcut} 不可用" : $"{shortcut} unavailable");
                warning.Enabled = false;
                Menu.Items.Add(warning);
            }
            if (graphics != null)
                Add(Ui.CaptureViaWindowsGraphicsCapture, () => Later(graphics));
            if (cancel != null)
                Add(Ui.CancelCapture, cancel);
            if (translate != null)
                Add(Ui.TranslateTextLocallyDialog, () => Later(translate));
            if (recent != null)
                Add(Ui.RecentImagesDialog, () => Later(recent));
            if (board != null)
                Add(Ui.NewWhiteboardDialog, () => Later(board));
            if (import != null)
            {
                Add(Ui.PinImageFileDialog, () => Later(() => import(false)));
                Add(Ui.PinClipboardImageFileOrText, () => Later(() => import(true)));
            }
            if (hidePins != null && showPins != null && gather != null)
            {
                var pins = Command(Ui.Pins);
                pins.DropDown.ShowItemToolTips = false;
                if (pins.DropDown is Forms.ToolStripDropDownMenu list) list.ShowImageMargin = false;
                pins.DropDownItems.Add(Command(Ui.HideAll, hidePins));
                pins.DropDownItems.Add(Command(Ui.ShowAll, showPins));
                pins.DropDownItems.Add(Command(Ui.BringAllToThisDisplay, gather));
                if (groups != null)
                    pins.DropDownItems.Add(Command(Ui.Chinese ? "管理贴图分组…" : "Manage pin groups…", () => Later(groups)));
                if (recover != null)
                    pins.DropDownItems.Add(Command(Ui.RestoreMouseInteraction, recover));
                if (retain != null && toggleRetain != null && reopen != null)
                {
                    var remember = Command(Ui.KeepLastClosedPinUntilExit, toggleRetain);
                    pins.DropDownOpening += (_, _) => remember.Checked = retain();
                    pins.DropDownItems.Add(remember);
                    pins.DropDownItems.Add(Command(Ui.ReopenLastClosedSource, reopen));
                }
                if (entries != null && recoverPin != null)
                {
                    int fixedCount = pins.DropDownItems.Count;
                    pins.DropDownOpening += (_, _) =>
                    {
                        while (pins.DropDownItems.Count > fixedCount)
                        {
                            var last = pins.DropDownItems[fixedCount];
                            pins.DropDownItems.RemoveAt(fixedCount);
                            last.Dispose();
                        }
                        var current = entries();
                        if (current.Length > 0)
                            pins.DropDownItems.Add(new Forms.ToolStripSeparator());
                        foreach (var entry in current)
                        {
                            var item = Command(entry.Label,
                                () => Later(() => recoverPin(entry.Id)));
                            item.Font = Menu.Font;
                            pins.DropDownItems.Add(item);
                        }
                    };
                }
                Menu.Items.Add(pins);
            }
            if (settings != null)
                Add(Ui.SettingsDialog, settings);
            Menu.Items.Add(new Forms.ToolStripSeparator());
            Add(Ui.ExitPinora, exit);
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

    internal void SetTheme(bool dark)
    {
        Menu.Renderer = SystemParameters.HighContrast ? new Forms.ToolStripSystemRenderer() :
            new Forms.ToolStripProfessionalRenderer(new TrayColors(dark));
        Menu.ForeColor = SystemParameters.HighContrast ? System.Drawing.SystemColors.MenuText :
            dark ? Color.FromArgb(226, 241, 232) : Color.FromArgb(32, 56, 47);
        foreach (Forms.ToolStripItem item in Menu.Items)
            if (item is Forms.ToolStripMenuItem menu && menu.HasDropDownItems)
                menu.DropDown.ForeColor = Menu.ForeColor;
    }

    private sealed class TrayColors(bool dark) : Forms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => dark ? Color.FromArgb(36, 49, 44) : Color.FromArgb(252, 253, 252);
        public override Color MenuItemSelected => dark ? Color.FromArgb(55, 87, 69) : Color.FromArgb(227, 239, 231);
        public override Color MenuItemBorder => MenuItemSelected;
        public override Color MenuBorder => dark ? Color.FromArgb(74, 97, 86) : Color.FromArgb(203, 216, 207);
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
