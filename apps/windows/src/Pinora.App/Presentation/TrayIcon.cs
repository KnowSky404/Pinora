using System;
using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Pinora.App.Presentation;

internal readonly record struct TrayAvailability(bool SettingsActive, bool CaptureBusy, bool ImportBusy)
{
    internal static bool IsSettingsActive(Window? settings) =>
        settings is { IsVisible: true, WindowState: not WindowState.Minimized };

    internal bool Idle => !CaptureBusy && !ImportBusy;
    internal bool CanManagePins => !CaptureBusy && !SettingsActive;
    internal bool CanStartTool => Idle && !SettingsActive;

    internal string Hint => (Idle, SettingsActive) switch
    {
        (false, true) => Ui.Chinese ? "完成或取消操作，并最小化设置" : "Finish or cancel, then minimize Settings.",
        (false, false) => Ui.Chinese ? "操作进行中，完成或取消后再试" : "Busy. Finish or cancel the current task.",
        (true, true) => Ui.Chinese ? "设置已打开，最小化或关闭后可用" : "Minimize or close Settings to enable more actions.",
        _ => ""
    };
}

internal sealed class TrayIcon : IDisposable
{
    private enum Requirement { Idle, Tool, ManagePins }
    private readonly Func<TrayAvailability>? availability;
    private TrayAvailability State => availability?.Invoke() ?? default;
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;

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

    private static bool Allowed(Requirement requirement, TrayAvailability state) => requirement switch
    {
        Requirement.Idle => state.Idle,
        Requirement.Tool => state.CanStartTool,
        Requirement.ManagePins => state.CanManagePins,
        _ => false
    };

    private static void Refresh(Forms.ToolStripItemCollection items, TrayAvailability state)
    {
        foreach (Forms.ToolStripItem item in items)
            if (item.Tag is Requirement requirement)
                item.Enabled = Allowed(requirement, state);
    }

    private Forms.ToolStripMenuItem Command(string label, Action? action = null, Requirement? requirement = null,
        bool later = false)
    {
        var item = new Forms.ToolStripMenuItem(label.Replace("&", "&&"))
        {
            Tag = requirement, AccessibleName = label, AutoToolTip = false, ToolTipText = label,
            Padding = new Forms.Padding(10, 7, 10, 7)
        };
        if (action != null)
        {
            bool CanRun() => requirement == null || Allowed(requirement.Value, State);
            item.Click += (_, _) =>
            {
                // Never defer a click made while busy, even if the app becomes idle again.
                if (!CanRun()) return;
                if (!later) action();
                else dispatcher.InvokeAsync(() =>
                {
                    if (CanRun()) action();
                }, DispatcherPriority.Background);
            };
        }
        return item;
    }

    internal Forms.ContextMenuStrip Menu { get; } = new();
    private readonly Forms.NotifyIcon notification = new();

    public TrayIcon(Action capture, Action exit, int hotkeyError, string? shortcut = "Ctrl+Shift+9", Action? settings = null, Action? cancel = null,
        Action? hidePins = null, Action? showPins = null, Action? gather = null, Action? board = null,
        Action<bool>? import = null, Action? recent = null, Action? translate = null, Action? recover = null,
        Func<bool>? retain = null, Action? toggleRetain = null, Action? reopen = null, Action? graphics = null,
        Func<(int Number, string Label, Guid Id)[]>? entries = null, Action<Guid>? recoverPin = null, Action? groups = null, Action? about = null,
        Func<int>? clickThroughCount = null, Func<bool>? hasQuickSave = null, Action? revealQuickSave = null,
        Func<TrayAvailability>? availability = null)
    {
        this.availability = availability;
        openSettings = settings;
        Menu.Font = menuFont;
        Menu.Padding = new Forms.Padding(4, 5, 4, 5);
        Menu.ShowImageMargin = false;
        Menu.ShowItemToolTips = false;
        var resource = new Uri("/Pinora;component/pinora.ico", UriKind.Relative);
        using var stream = Application.GetResourceStream(resource).Stream;
        using Icon embedded = new(stream);
        icon = (Icon)embedded.Clone();

        try
        {
            void AddLater(string label, Action handler, Requirement requirement) =>
                Menu.Items.Add(Command(label, handler, requirement, later: true));

            var start = Command(Ui.CaptureRegion, capture, Requirement.Idle, later: true);
            start.Click += (_, _) => Menu.Close();
            if (hotkeyError == 0 && shortcut != null) start.ShortcutKeyDisplayString = shortcut;
            Menu.Items.Add(start);
            if (hotkeyError != 0)
            {
                var warning = Command(Ui.Chinese ? $"{shortcut} 不可用" : $"{shortcut} unavailable");
                warning.Enabled = false;
                Menu.Items.Add(unavailable = warning);
            }
            var cancelCommand = cancel == null ? null : Command(Ui.CancelCapture, cancel);
            if (availability != null)
            {
                var hint = Command("");
                hint.AccessibleRole = Forms.AccessibleRole.StaticText;
                hint.Enabled = hint.Available = false;
                Menu.Items.Add(hint);
                Menu.Opening += (_, _) =>
                {
                    var state = State;
                    Refresh(Menu.Items, state);
                    string reason = state.Hint;
                    hint.Text = hint.AccessibleName = hint.ToolTipText = reason;
                    hint.Available = reason.Length != 0;
                    if (cancelCommand != null)
                    {
                        string label = state.ImportBusy && !state.CaptureBusy
                            ? (Ui.Chinese ? "取消导入" : "Cancel import") : Ui.CancelCapture;
                        cancelCommand.Text = cancelCommand.AccessibleName = cancelCommand.ToolTipText = label;
                    }
                };
            }
            if (graphics != null)
                AddLater(Ui.CaptureViaWindowsGraphicsCapture, graphics, Requirement.Tool);
            if (cancelCommand != null)
                Menu.Items.Add(cancelCommand);
            if (translate != null || recent != null || board != null)
                Menu.Items.Add(new Forms.ToolStripSeparator());
            if (translate != null)
                AddLater(Ui.TranslateTextLocallyDialog, translate, Requirement.Tool);
            if (recent != null)
                AddLater(Ui.RecentImagesDialog, recent, Requirement.Tool);
            if (hasQuickSave != null && revealQuickSave != null)
            {
                var reveal = Command(Ui.Chinese ? "定位上次快存文件" : "Show last quick save in folder",
                    revealQuickSave, later: true);
                Menu.Items.Add(reveal);
                Menu.Opening += (_, _) => reveal.Visible = hasQuickSave();
            }
            if (board != null)
                AddLater(Ui.NewWhiteboardDialog, board, Requirement.Tool);
            if (import != null)
            {
                Menu.Items.Add(new Forms.ToolStripSeparator());
                AddLater(Ui.PinImageFileDialog, () => import(false), Requirement.Tool);
                clipboardCommand = Command(Ui.PinClipboardImageFileOrText, () => import(true), Requirement.Tool, later: true);
                Menu.Items.Add(clipboardCommand);
            }
            if (hidePins != null && showPins != null && gather != null)
            {
                var pins = Command(Ui.Pins);
                pins.DropDown.ShowItemToolTips = false;
                if (pins.DropDown is Forms.ToolStripDropDownMenu list) list.ShowImageMargin = false;
                pins.DropDownItems.Add(Command(Ui.HideAll, hidePins, Requirement.ManagePins));
                pins.DropDownItems.Add(Command(Ui.ShowAll, showPins, Requirement.ManagePins));
                pins.DropDownItems.Add(Command(Ui.BringAllToThisDisplay, gather, Requirement.ManagePins));
                if (groups != null)
                    pins.DropDownItems.Add(Command(Ui.Chinese ? "管理贴图分组…" : "Manage pin groups…", groups, Requirement.ManagePins, later: true));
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
                    var remember = Command(Ui.KeepLastClosedPinUntilExit, toggleRetain, Requirement.ManagePins);
                    pins.DropDownOpening += (_, _) => remember.Checked = retain();
                    pins.DropDownItems.Add(remember);
                    pins.DropDownItems.Add(Command(Ui.ReopenLastClosedSource, reopen, Requirement.ManagePins));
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
                                () => recoverPin(entry.Id), Requirement.ManagePins, later: true);
                            item.Font = Menu.Font;
                            item.AccessibleDescription = Ui.Chinese
                                ? "仅显示这张贴图并恢复鼠标操作。屏幕外的贴图会移回当前屏幕，保留原有锁定和透明度。"
                                : "Show this pin and restore mouse interaction. Bring it back if off-screen. Keep its lock and opacity.";
                            pins.DropDownItems.Add(item);
                        }
                    };
                }
                pins.DropDownOpening += (_, _) => Refresh(pins.DropDownItems, State);
                Menu.Items.Add(pins);
            }
            Menu.Items.Add(new Forms.ToolStripSeparator());
            if (settings != null) AddLater(Ui.SettingsDialog, settings, Requirement.Idle);
            if (about != null) AddLater(Ui.About, about, Requirement.Idle);
            Menu.Items.Add(Command(Ui.ExitPinora, exit));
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
