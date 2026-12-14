using System;
using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Pinora.App.Presentation;

internal sealed class TrayIcon : IDisposable
{
    private readonly Icon icon;
    private readonly Font symbols = new("Segoe MDL2 Assets", 12);

    private Forms.ToolStripMenuItem Command(string glyph, string label, Action? action = null)
    {
        var item = new Forms.ToolStripMenuItem(glyph)
        {
            Font = symbols, AccessibleName = label, AutoToolTip = false, ToolTipText = label,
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
        Func<(int Number, string Label, Guid Id)[]>? entries = null, Action<Guid>? recoverPin = null)
    {
        if (!SystemParameters.HighContrast)
        {
            Menu.Renderer = new Forms.ToolStripProfessionalRenderer(new TrayColors());
            Menu.ForeColor = Color.FromArgb(32, 56, 47);
            Menu.ShowImageMargin = false;
        }
        Menu.ShowItemToolTips = true;
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        var resource = new Uri("pack://application:,,,/Pinora;component/pinora.ico");
        using var stream = Application.GetResourceStream(resource).Stream;
        using Icon embedded = new(stream);
        icon = (Icon)embedded.Clone();

        try
        {
            void Add(string glyph, string label, Action handler) =>
                Menu.Items.Add(Command(glyph, label, handler));
            void Later(Action handler) => dispatcher.InvokeAsync(handler, DispatcherPriority.Background);

            var captureLabel = hotkeyError == 0 && shortcut != null ? $"{Ui.CaptureRegion} ({shortcut})" : Ui.CaptureRegion;
            Add("\uE722", captureLabel, () => { Menu.Close(); Later(capture); });
            if (hotkeyError != 0)
            {
                var warning = Command("\uE7BA", Ui.Chinese ? $"{shortcut} 不可用" : $"{shortcut} unavailable");
                warning.Enabled = false;
                Menu.Items.Add(warning);
            }
            if (graphics != null)
                Add("\uE7F4", Ui.CaptureViaWindowsGraphicsCapture, () => Later(graphics));
            if (cancel != null)
                Add("\uE711", Ui.CancelCapture, cancel);
            if (translate != null)
                Add("\uE8C1", Ui.TranslateTextLocallyDialog, () => Later(translate));
            if (recent != null)
                Add("\uE81C", Ui.RecentImagesDialog, () => Later(recent));
            if (board != null)
                Add("\uE710", Ui.NewWhiteboardDialog, () => Later(board));
            if (import != null)
            {
                Add("\uE8B7", Ui.PinImageFileDialog, () => Later(() => import(false)));
                Add("\uE77F", Ui.PinClipboardImageFileOrText, () => Later(() => import(true)));
            }
            if (hidePins != null && showPins != null && gather != null)
            {
                var pins = Command("\uE718", Ui.Pins);
                pins.DropDown.ShowItemToolTips = true;
                pins.DropDownItems.Add(Command("\uED1A", Ui.HideAll, hidePins));
                pins.DropDownItems.Add(Command("\uE890", Ui.ShowAll, showPins));
                pins.DropDownItems.Add(Command("\uE7F8", Ui.BringAllToThisDisplay, gather));
                if (recover != null)
                    pins.DropDownItems.Add(Command("\uE962", Ui.RestoreMouseInteraction, recover));
                if (retain != null && toggleRetain != null && reopen != null)
                {
                    var remember = Command("\uE74E", Ui.KeepLastClosedPinUntilExit, toggleRetain);
                    pins.DropDownOpening += (_, _) => remember.Checked = retain();
                    pins.DropDownItems.Add(remember);
                    pins.DropDownItems.Add(Command("\uE7A7", Ui.ReopenLastClosedSource, reopen));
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
                            var item = Command(((char)('①' + entry.Number - 1)).ToString(), entry.Label,
                                () => Later(() => recoverPin(entry.Id)));
                            item.Font = Menu.Font;
                            pins.DropDownItems.Add(item);
                        }
                    };
                }
                Menu.Items.Add(pins);
            }
            if (settings != null)
                Add("\uE713", Ui.SettingsDialog, settings);
            Menu.Items.Add(new Forms.ToolStripSeparator());
            Add("\uE7E8", Ui.ExitPinora, exit);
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
        symbols.Dispose();
        icon.Dispose();
    }
}
