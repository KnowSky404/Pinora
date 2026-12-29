using System;
using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Pinora.App.Presentation;

internal sealed class TrayIcon : IDisposable
{
    private readonly Icon icon;
    private readonly Font menuFont = new(Ui.Chinese ? "Microsoft YaHei UI" : "Segoe UI", 10);
    private readonly Action? openSettings;
    private Forms.ToolStripMenuItem? unavailable, clipboardCommand;

    internal void UpdatePinShortcut(string? shortcut, int error)
    {
        if (clipboardCommand == null) return;
        clipboardCommand.ShortcutKeyDisplayString = error == 0 ? shortcut ?? ""
            : (Ui.Chinese ? $"{shortcut} 不可用" : $"{shortcut} unavailable");
    }

    internal void CaptureShortcutRestored(string shortcut)
    {
        if (unavailable == null) return;
        Menu.Items.Remove(unavailable);
        unavailable.Dispose();
        unavailable = null;
        ((Forms.ToolStripMenuItem)Menu.Items[0]).ShortcutKeyDisplayString = shortcut;
        UpdateHint(shortcut);
    }

    internal string Hint => notification.Text;

    private void UpdateHint(string? shortcut)
    {
        bool zh = Ui.Chinese;
        string capture = unavailable != null ? (zh ? "截图快捷键不可用" : "Capture shortcut unavailable")
            : shortcut == null ? (zh ? "截图快捷键已禁用" : "Capture shortcut disabled")
            : (zh ? $"按 {shortcut} 截图" : $"Capture with {shortcut}");
        string menu = zh ? $"右键 → {Ui.CaptureRegion}" : $"Right-click → {Ui.CaptureRegion}";
        string settings = openSettings == null ? "" : zh ? "\n左键双击打开设置" : "\nDouble-click (left) → Settings";
        notification.Text = $"{Ui.ProductName}\n{capture}\n{menu}{settings}";
    }

    internal void DoubleClick(Forms.MouseButtons button)
    {
        if (button == Forms.MouseButtons.Left) openSettings?.Invoke();
    }

    private Forms.ToolStripMenuItem Command(string label, Action? action = null)
    {
        var item = new Forms.ToolStripMenuItem(label.Replace("&", "&&"))
        {
            AccessibleName = label, AutoToolTip = false, ToolTipText = label,
            Padding = new Forms.Padding(10, 7, 10, 7)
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
        Func<(int Number, string Label, Guid Id)[]>? entries = null, Action<Guid>? recoverPin = null, Action? groups = null, Action? about = null,
        Func<int>? clickThroughCount = null, Func<bool>? hasQuickSave = null, Action? revealQuickSave = null)
    {
        openSettings = settings;
        Menu.Font = menuFont;
        Menu.Padding = new Forms.Padding(4, 5, 4, 5);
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

            var start = Command(Ui.CaptureRegion, () => { Menu.Close(); Later(capture); });
            if (hotkeyError == 0 && shortcut != null) start.ShortcutKeyDisplayString = shortcut;
            Menu.Items.Add(start);
            if (hotkeyError != 0)
            {
                var warning = Command(Ui.Chinese ? $"{shortcut} 不可用" : $"{shortcut} unavailable");
                warning.Enabled = false;
                Menu.Items.Add(unavailable = warning);
            }
            if (graphics != null)
                Add(Ui.CaptureViaWindowsGraphicsCapture, () => Later(graphics));
            if (cancel != null)
                Add(Ui.CancelCapture, cancel);
            if (translate != null || recent != null || board != null)
                Menu.Items.Add(new Forms.ToolStripSeparator());
            if (translate != null)
                Add(Ui.TranslateTextLocallyDialog, () => Later(translate));
            if (recent != null)
                Add(Ui.RecentImagesDialog, () => Later(recent));
            if (hasQuickSave != null && revealQuickSave != null)
            {
                var reveal = Command(Ui.Chinese ? "定位上次快存文件" : "Show last quick save in folder",
                    () => Later(revealQuickSave));
                Menu.Items.Add(reveal);
                Menu.Opening += (_, _) => reveal.Visible = hasQuickSave();
            }
            if (board != null)
                Add(Ui.NewWhiteboardDialog, () => Later(board));
            if (import != null)
            {
                Menu.Items.Add(new Forms.ToolStripSeparator());
                Add(Ui.PinImageFileDialog, () => Later(() => import(false)));
                clipboardCommand = Command(Ui.PinClipboardImageFileOrText, () => Later(() => import(true)));
                Menu.Items.Add(clipboardCommand);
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
                {
                    pins.DropDownItems.Add(Command(Ui.RestoreMouseInteraction, recover));
                    if (clickThroughCount != null)
                    {
                        var restore = Command(Ui.RestoreMouseInteraction, recover);
                        restore.Available = false;
                        Menu.Items.Add(restore);
                        Menu.Opening += (_, _) =>
                        {
                            int count = clickThroughCount();
                            restore.Available = count > 0;
                            restore.Text = restore.AccessibleName = Ui.Chinese
                                ? $"恢复鼠标操作 · {count} 张穿透贴图"
                                : $"Restore mouse interaction · {count} click-through pin(s)";
                        };
                    }
                }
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
                            item.AccessibleDescription = Ui.Chinese
                                ? "仅显示这张贴图并恢复鼠标操作。屏幕外的贴图会移回当前屏幕，保留原有锁定和透明度。"
                                : "Show this pin and restore mouse interaction. Bring it back if off-screen. Keep its lock and opacity.";
                            pins.DropDownItems.Add(item);
                        }
                    };
                }
                Menu.Items.Add(pins);
            }
            Menu.Items.Add(new Forms.ToolStripSeparator());
            if (settings != null) Add(Ui.SettingsDialog, () => Later(settings));
            if (about != null) Add(Ui.About, () => Later(about));
            Add(Ui.ExitPinora, exit);
            notification.Icon = icon;
            notification.ContextMenuStrip = Menu;
            UpdateHint(shortcut);
            SetTheme(false);
            notification.MouseDoubleClick += (_, e) => DoubleClick(e.Button);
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
            new TrayRenderer(new TrayColors(dark));
        Menu.ForeColor = SystemParameters.HighContrast ? System.Drawing.SystemColors.MenuText :
            dark ? Color.FromArgb(226, 241, 232) : Color.FromArgb(32, 56, 47);
        foreach (Forms.ToolStripItem item in Menu.Items)
            if (item is Forms.ToolStripMenuItem menu && menu.HasDropDownItems)
            {
                menu.DropDown.Renderer = Menu.Renderer;
                menu.DropDown.ForeColor = Menu.ForeColor;
                menu.DropDown.Font = menuFont;
                menu.DropDown.Padding = Menu.Padding;
            }
    }

    private sealed class TrayRenderer(TrayColors colors) : Forms.ToolStripProfessionalRenderer(colors)
    {
        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e) =>
            e.Graphics.Clear(colors.ToolStripDropDownBackground);

        protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(colors.MenuBorder);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Enabled || !(e.Item.Selected || e.Item.Pressed)) return;
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            var rect = new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
            if (rect.Width <= 0 || rect.Height <= 0) return;
            path.AddRoundedRectangle(rect, new System.Drawing.Size(6, 6));
            using var brush = new SolidBrush(colors.MenuItemSelected);
            var state = e.Graphics.Save();
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.FillPath(brush, path);
            e.Graphics.Restore(state);
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(colors.MenuBorder);
            int y = e.Item.Height / 2;
            e.Graphics.DrawLine(pen, 12, y, e.Item.Width - 12, y);
        }

        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
        {
            if (e.Item != null) e.ArrowColor = e.Item.ForeColor;
            base.OnRenderArrow(e);
        }
    }

    private sealed class TrayColors(bool dark) : Forms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => dark ? Color.FromArgb(36, 49, 44) : Color.FromArgb(252, 253, 252);
        public override Color MenuItemSelected => dark ? Color.FromArgb(55, 87, 69) : Color.FromArgb(227, 239, 231);
        public override Color MenuItemBorder => MenuItemSelected;
        public override Color MenuBorder => dark ? Color.FromArgb(74, 97, 86) : Color.FromArgb(203, 216, 207);
    }

    public void ShowMessage(string message, Forms.ToolTipIcon kind) =>
        notification.ShowBalloonTip(5000, Ui.ProductName, message, kind);

    public void Dispose()
    {
        notification.Visible = false;
        notification.Dispose();
        Menu.Dispose();
        menuFont.Dispose();
        icon.Dispose();
    }
}
