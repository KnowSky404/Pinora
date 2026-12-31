using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Pinora.Platform.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Pinora.Core;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow : Window
{
    private readonly Action<CapturePreferences> save;
    private CapturePreferences current;
    private ToolbarLayout toolbarLayout;
    private bool clearStyles;
    private ComboBox? recording;
    // RegisterHotKey can consume a combination before the focused recorder receives KeyDown.
    internal bool RecordRegistered(CaptureShortcut? shortcut)
    {
        if (recording == null) return false;
        if (shortcut != null)
        {
            SelectShortcut(recording, shortcut);
            StopRecording(this, EventArgs.Empty);
            if (!HasConflict) ShowNotice(Ui.ShortcutRecordedSaveToApply);
        }
        return true;
    }

    internal PreferencesWindow(CapturePreferences current, Action<CapturePreferences> save,
        Func<bool?, LoginStartupState>? changeLoginStartup = null,
        Func<string, UpdateChannel, RemoteProxy, CancellationToken, Task<ReleaseCheck.Match?>>? checkRelease = null, Action? startCapture = null,
        IRemoteSlots? remoteSlots = null)
    {
        this.current = current;
        toolbarLayout = current.EffectiveToolbar;
        this.save = save;
        this.changeLoginStartup = changeLoginStartup ?? LoginStartup.Change;
        this.checkRelease = checkRelease ?? ReleaseCheck.Check;
        this.remoteSlots = remoteSlots ?? RemoteProxyStore.Slots;
        InitializeComponent();
        DialogLayout.Track(this);
        InitializeSystemAndAbout();
        InitializeServices();
        InitializeNetwork();
        CaptureNow.Content = Ui.Chinese ? "开始截图" : "Start capture";
        SetCaptureGuide(current);
        CaptureNow.Visibility = CaptureScope.Visibility = startCapture == null ? Visibility.Collapsed : Visibility.Visible;
        // The capture controller uses saved preferences, even when this draft changes the delay.
        string timing = current.DelaySeconds == 0
            ? (Ui.Chinese ? "立即截图。" : "Capture starts immediately.")
            : (Ui.Chinese ? $"延迟 {current.DelaySeconds} 秒，倒计时可从托盘选择「{Ui.CancelCapture}」。"
                : $"Capture starts in {current.DelaySeconds} s. During the countdown, choose “{Ui.CancelCapture}” in the tray.");
        CaptureScope.Text = Ui.Chinese
            ? $"使用此按钮或截图快捷键，设置窗口的可见部分会入镜。托盘「{Ui.CaptureRegion}」会隐藏设置并保留草稿。{timing}选区中按 Esc 取消。"
            : $"This button and the capture shortcut include visible parts of Settings. “{Ui.CaptureRegion}” in the tray hides Settings and keeps your draft. {timing} Press Esc to cancel selection.";
        DelayHelp.Text = Ui.Chinese
            ? $"保存后生效。倒计时可从托盘选择「{Ui.CancelCapture}」。按 F5 刷新画面无需再等待。"
            : $"Save to apply. Choose “{Ui.CancelCapture}” in the tray during the countdown. F5 refreshes without another delay.";
        AutomationProperties.SetHelpText(CaptureNow, CaptureScope.Text);
        AutomationProperties.SetHelpText(Delay, DelayHelp.Text);
        CaptureNow.Click += (_, _) =>
        {
            StopRecording(this, EventArgs.Empty);
            startCapture?.Invoke();
        };
        foreach (var box in new[] { Shortcut, PinKey })
        {
            foreach (var digit in Enumerable.Range(0, 10))
                box.Items.Add(CaptureShortcut.Digit(digit));
            box.Items.Add(Ui.Disabled);
            box.SelectionChanged += (_, _) => UpdateShortcutState();
        }
        DirectoryField.Text = current.SaveDirectory ?? "";
        Deactivated += StopRecording;
        Format.ItemsSource = new[] { "PNG", "JPEG", "WebP" };
        Navigation.SelectionChanged += (_, _) =>
        {
            StopRecording(this, EventArgs.Empty);
            PageScroll.ScrollToTop();
        };
        ThemeChoice.ItemsSource = Ui.Chinese ? new[] { "浅色", "深色", "跟随系统" } : new[] { "Light", "Dark", "System" };
        ThemeChoice.SelectedIndex = current.Theme switch { "dark" => 1, "system" => 2, _ => 0 };
        CommandIcon.Describe(ColorUp, Ui.Chinese ? "在调色板中前移此色" : "Move color earlier");
        CommandIcon.Describe(ColorDown, Ui.Chinese ? "在调色板中后移此色" : "Move color later");
        DefaultPattern.ItemsSource = new[] { Ui.Solid, Ui.Dashed, Ui.Dotted };
        ToolCaption.Content = Ui.Chinese ? "打开编辑器时的工具" : "Initial editor tool";
        StartTool.ItemsSource = InitialTools.Select(Ui.Choice).ToArray();
        ShowOptions.Content = Ui.Chinese ? "按所选工具自动展开详情（默认开启）"
            : "Show available tool details automatically (on by default)";
        PathAsText.Content = Ui.Chinese ? "剪贴板文件直接贴为路径文字" : "Pin clipboard files as path text";
        EditDone.Content = Ui.Chinese ? "完成截图后展开标注栏，暂不复制" : "Show annotation tools on Done without copying";
        SetPins(current);
        SetStyles(current);
        AlignmentChoice.ItemsSource = Ui.Chinese ? new[] { "右对齐", "左对齐" } : new[] { "Right", "Left" };
        LoupeMode.ItemsSource = Ui.Chinese ? new[] { "手动开启 (M)", "自动开启", "禁用" } : new[] { "Manual (M)", "Automatic", "Disabled" };
        GridSize.ItemsSource = new[] { "5 × 5", "9 × 9", "15 × 15" };
        CenterMarker.ItemsSource = new[] { Ui.LoupeOutline, Ui.LoupeCrosshair, Ui.LoupeHidden };
        TipMode.ItemsSource = Ui.Chinese ? new[] { "自动（紧凑时隐藏）", "显示", "隐藏" } : new[] { "Auto (hide at 7× or below)", "Show", "Hide" };
        SetLoupe(current);
        InitializeToolbar();
        SetCapture(current);
        Populate(current);
        WatchDraft();
    }

    private void NavigateSettings(object sender, KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        if (recording != null || e.Key != Key.Tab ||
            (modifiers != ModifierKeys.Control && modifiers != (ModifierKeys.Control | ModifierKeys.Shift))) return;
        e.Handled = true;
        if (!e.IsRepeat) CyclePage(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
    }

    internal void CyclePage(bool reverse)
    {
        int count = Navigation.Items.Count;
        Navigation.SelectedIndex = (Navigation.SelectedIndex + (reverse ? count - 1 : 1)) % count;
        var page = (ListBoxItem)Navigation.SelectedItem;
        page.BringIntoView();
        page.Focus();
    }

    private void SetPins(CapturePreferences settings)
    {
        Above.IsChecked = settings.PinTopmost;
        Edges.IsChecked = settings.PinSnap;
        FreezePin.IsChecked = settings.PinLocked;
        Actual.IsChecked = settings.PinActualSize;
        Alpha.Value = settings.PinOpacity;
        PathAsText.IsChecked = settings.FilePathAsText;
        FrameWidthBox.Text = settings.PinBorderWidth.ToString();
        FrameColor.Text = settings.PinBorderColor;
        DashFrame.IsChecked = settings.PinBorderDashed;
        ThumbSize.Text = settings.PinThumbnailSize.ToString();
        HistoryCount.Text = settings.RecoverableClosedPins.ToString();
    }

    private static readonly string[] InitialTools = Enum.GetNames<MarkTool>()
        .Where(tool => tool is not ("Select" or "Eraser" or "Redact")).ToArray();
    private char[] palette = [];

    private void MoveColor(object sender, RoutedEventArgs e)
    {
        int index = DefaultColor.SelectedIndex, to = index + (sender == ColorUp ? -1 : 1);
        if (index < 0 || to < 0 || to >= palette.Length) return;
        (palette[index], palette[to]) = (palette[to], palette[index]);
        ShowColors(to);
        UpdateDraft();
    }

    private void ShowColors(int index)
    {
        string[] colors = [Ui.Red, Ui.Yellow, Ui.Blue, Ui.Green, Ui.White, Ui.Black];
        DefaultColor.ItemsSource = palette.Select(i => colors[i - '0']).ToArray();
        DefaultColor.SelectedIndex = index;
    }

    internal void SetStyleSavePending(bool pending) => SaveButton.IsEnabled = !pending && !requiresReopen;

    internal void RefreshRememberedStyles(CapturePreferences latest)
    {
        // Tool styles are the only setting written by capture. Do not repopulate
        // controls or reset a pending clear, even if the window is temporarily hidden.
        current = current with { ToolStyles = latest.ToolStyles };
        ClearStylesButton.IsEnabled = current.ToolStyles?.Count > 0 && !clearStyles;
        UpdateDraft();
    }

    private void SetStyles(CapturePreferences settings)
    {
        StartTool.SelectedIndex = Array.IndexOf(InitialTools, settings.StartTool);
        ShowOptions.IsChecked = settings.AutoExpandTools;
        palette = settings.PaletteOrder.ToCharArray();
        ShowColors(Array.IndexOf(palette, (char)('0' + settings.DefaultStyle.Color)));
        DefaultWidth.Value = settings.DefaultStyle.Width;
        DefaultPattern.SelectedIndex = settings.DefaultStyle.Pattern;
        KeepStyles.IsChecked = settings.RememberStyles;
        ClearStylesButton.IsEnabled = settings.ToolStyles?.Count > 0 && !clearStyles;
    }

    private void ResetPins(object sender, RoutedEventArgs e) => SetPins(new());
    private void ResetStyles(object sender, RoutedEventArgs e)
    {
        clearStyles = true;
        SetStyles(new());
        UpdateDraft();
    }

    private void ClearStyles(object sender, RoutedEventArgs e)
    {
        clearStyles = true;
        ClearStylesButton.IsEnabled = false;
        UpdateDraft();
        ShowNotice(Ui.Chinese ? "保存后清除已记忆的样式。" : "Save to clear remembered styles.");
    }

    private void SetCapture(CapturePreferences settings)
    {
        AlignmentChoice.SelectedIndex = settings.ToolbarAlignment == "left" ? 1 : 0;
        Delay.Text = settings.DelaySeconds.ToString();
        Smart.IsChecked = settings.SmartWindowSelection;
        SelectionWidthBox.Text = settings.SelectionBorderWidth.ToString();
        SelectionColorBox.Text = settings.SelectionBorderColor;
        EditDone.IsChecked = settings.EditOnDone;
        DoubleCopy.IsChecked = settings.DoubleClickCopy;
    }

    private void SetLoupe(CapturePreferences settings)
    {
        var loupe = settings.Loupe;
        LoupeMode.SelectedIndex = loupe.Disabled ? 2 : settings.StartWithLoupe ? 1 : 0;
        GridSize.SelectedIndex = loupe.GridSize switch { 5 => 0, 15 => 2, _ => 1 };
        LoupeScale.Value = loupe.Scale;
        CenterMarker.SelectedIndex = loupe.Marker switch { "crosshair" => 1, "hidden" => 2, _ => 0 };
        Guides.IsChecked = loupe.GridLines;
        Coordinates.IsChecked = loupe.Coordinates;
        TipMode.SelectedIndex = loupe.Tips switch { "show" => 1, "hide" => 2, _ => 0 };
    }

    private LoupePreferences ReadLoupe() => new(LoupeMode.SelectedIndex == 2,
        GridSize.SelectedIndex switch { 0 => 5, 2 => 15, _ => 9 }, (int)LoupeScale.Value,
        CenterMarker.SelectedIndex switch { 1 => "crosshair", 2 => "hidden", _ => "outline" },
        Guides.IsChecked == true, Coordinates.IsChecked == true,
        TipMode.SelectedIndex switch { 1 => "show", 2 => "hide", _ => "auto" });

    private void SetScale(object sender, RoutedEventArgs e) => LoupeScale.Value = int.Parse((string)((Button)sender).Tag);
    private void ResetLoupe(object sender, RoutedEventArgs e) => SetLoupe(new());

    private void ResetCapture(object sender, RoutedEventArgs e) => SetCapture(new());
    private void SetDelay(object sender, RoutedEventArgs e) => Delay.Text = (string)((Button)sender).Tag;

    private bool HasConflict => Shortcut.SelectedItem is CaptureShortcut capture &&
        capture == PinKey.SelectedItem as CaptureShortcut;

    private void UpdateShortcutState()
    {
        Conflict.Visibility = HasConflict ? Visibility.Visible : Visibility.Collapsed;
        Swap.IsEnabled = !Equals(Shortcut.SelectedItem, PinKey.SelectedItem);
        Status.Text = "";
    }

    private void SwapKeys(object sender, RoutedEventArgs e)
    {
        var capture = Shortcut.SelectedItem as CaptureShortcut;
        var pin = PinKey.SelectedItem as CaptureShortcut;
        SelectShortcut(Shortcut, pin);
        SelectShortcut(PinKey, capture);
    }

    private void ResetKeys(object sender, RoutedEventArgs e)
    {
        var defaults = new CapturePreferences();
        SelectShortcut(Shortcut, defaults.Shortcut);
        SelectShortcut(PinKey, defaults.PinShortcut);
    }

    private void Populate(CapturePreferences settings)
    {
        SelectShortcut(Shortcut, settings.Shortcut);
        SelectShortcut(PinKey, settings.PinShortcut);
        Format.SelectedIndex = settings.Format == "webp" ? 2 : settings.Format == "png" ? 0 : 1;
        Quality.Text = settings.JpegQuality.ToString();
        NamePattern.Text = settings.OutputNameTemplate ?? "";
        PreviewName();
    }

    private static void SelectShortcut(ComboBox box, CaptureShortcut? value)
    {
        if (value == null)
            box.SelectedItem = Ui.Disabled;
        else
        {
            if (!box.Items.Contains(value))
                box.Items.Add(value);
            box.SelectedItem = value;
        }
    }

    private void CancelSettings(object sender, RoutedEventArgs e) => Close();

    private void StartRecording(object sender, RoutedEventArgs e)
    {
        ((Button)sender).Focus();
        recording = sender == Record ? Shortcut : PinKey;
        Status.Text = Ui.UseCtrlOrAltWithLetters;
    }

    private void StopRecording(object? sender, EventArgs e)
    {
        if (recording != null)
            Status.Text = "";
        recording = null;
    }

    private void RecordKey(object sender, KeyEventArgs e)
    {
        if (recording == null)
            return;
        e.Handled = true;
        var key = ShortcutKeys.EventKey(e);
        if (e.IsRepeat || key is Key.LWin or Key.RWin or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt)
            return;
        if (key == Key.Escape)
        {
            StopRecording(sender, e);
            return;
        }
        try
        {
            RecordRegistered(FromKey(key, Keyboard.Modifiers));
        }
        catch (InvalidDataException)
        {
            Status.Text = Ui.UnsupportedShortcutTryCtrlAltS;
        }
    }

    internal static CaptureShortcut FromKey(Key key, ModifierKeys modifiers)
    {
        string code = key switch
        {
            >= Key.A and <= Key.Z => $"Key{key}",
            >= Key.D0 and <= Key.D9 => $"Digit{key - Key.D0}",
            >= Key.F1 and <= Key.F24 => key.ToString(),
            _ => ShortcutKeys.FromKey(key)
        };
        return CaptureShortcut.Parse((modifiers.HasFlag(ModifierKeys.Windows) ? "Win+" : "")
            + (modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "")
            + (modifiers.HasFlag(ModifierKeys.Alt) ? "Alt+" : "")
            + (modifiers.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + code);
    }

    private void PreviewName(object? sender = null, System.Windows.Controls.TextChangedEventArgs? e = null)
    {
        if (Sample == null)
            return;
        try
        {
            string pattern = NamePattern.Text.Length == 0 ? OutputName.Default : NamePattern.Text;
            Sample.Text = OutputName.Preview(pattern, DateTime.Now);
        }
        catch (InvalidDataException)
        {
            Sample.Text = Ui.InvalidFileNameTemplate;
        }
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { AddToRecent = false };
        if (dialog.ShowDialog(this) == true)
            DirectoryField.Text = dialog.FolderName.Replace("$", "$$").Replace("%", "%%");
    }

    private void Report(ListBoxItem page, Control field, string message)
    {
        page.IsSelected = true;
        Status.Text = message;
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsVisible || !page.IsSelected) return;
            field.BringIntoView();
            field.Focus();
            if (field is TextBox box)
                box.SelectAll();
            else if (field is HexColorField color)
                color.FocusInput();
        });
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (!SaveButton.IsEnabled) return;
        // Replace the previous file error on retry. Keep unrelated notices such as paused sending.
        if (NoticeText.Text == Ui.UnableToSaveCheckPermissionsAnd)
        {
            Notice.BeginAnimation(OpacityProperty, null);
            Notice.Visibility = Visibility.Collapsed;
            NoticeText.Text = "";
        }
        if (HasConflict)
        {
            Report(KeysPage, PinKey, Ui.UseDifferentShortcutsForCaptureAnd);
            return;
        }
        if (!int.TryParse(Delay.Text, out int delay) || delay is < 0 or > 30)
        {
            Report(CapturePage, Delay, Ui.Chinese ? "请输入 0–30 秒的整数延迟。" : "Enter a whole number from 0 to 30 seconds.");
            return;
        }
        if (!int.TryParse(SelectionWidthBox.Text, out int width) || width is < 1 or > 12)
        {
            Report(CapturePage, SelectionWidthBox, Ui.SelectionWidth);
            return;
        }
        if (!ExportPreset.IsHex(SelectionColorBox.Text))
        {
            Report(CapturePage, SelectionColorBox, Ui.SelectionColor + " · #RRGGBB");
            return;
        }
        if (!int.TryParse(FrameWidthBox.Text, out int border) || border is < 0 or > 12)
        {
            Report(PinsPage, FrameWidthBox, Ui.FrameWidth);
            return;
        }
        if (!ExportPreset.IsHex(FrameColor.Text))
        {
            Report(PinsPage, FrameColor, Ui.BorderColor + " · #RRGGBB");
            return;
        }
        if (!int.TryParse(ThumbSize.Text, out int thumb) || thumb is < 32 or > 1024)
        {
            Report(PinsPage, ThumbSize, Ui.PinThumb);
            return;
        }
        if (!int.TryParse(HistoryCount.Text, out int count) || count is < 1 or > 10)
        {
            Report(PinsPage, HistoryCount, Ui.PinHistoryLimit);
            return;
        }
        if (!int.TryParse(Quality.Text, out int quality) || quality is < 1 or > 100)
        {
            Report(OutputPage, Quality, Ui.Chinese ? "JPEG 质量须为 1–100 的整数。" : "Enter a JPEG quality from 1 to 100.");
            return;
        }
        try
        {
            string? pattern = NamePattern.Text.Length == 0 ? null : NamePattern.Text;
            if (pattern != null)
            {
                try
                {
                    OutputName.Preview(pattern, DateTime.Now);
                }
                catch (InvalidDataException)
                {
                    Report(OutputPage, NamePattern, Ui.CheckQuickSaveNameUseA);
                    return;
                }
            }
            string? directory = DirectoryField.Text.Length == 0 ? null : DirectoryField.Text;
            if (directory != null)
            {
                string expanded;
                try { expanded = DirectoryPattern.Expand(directory, Environment.GetEnvironmentVariable); }
                catch (InvalidDataException)
                {
                    Report(OutputPage, DirectoryField, Ui.UseALocalAbsoluteDirectory);
                    return;
                }
                if (!Path.IsPathFullyQualified(expanded) || !DirectoryPattern.HasValidDriveSyntax(expanded))
                {
                    Report(OutputPage, DirectoryField, Ui.UseALocalAbsoluteDirectory);
                    return;
                }
            }
            var style = current.DefaultStyle with
            {
                Color = palette[DefaultColor.SelectedIndex] - '0', Width = (int)DefaultWidth.Value, Pattern = DefaultPattern.SelectedIndex
            };
            Status.Text = "";
            if (!SaveWithServices(new CapturePreferences(null,
                Format.SelectedIndex == 2 ? "webp" : Format.SelectedIndex == 0 ? "png" : "jpeg", quality, delay, OutputNameTemplate: pattern,
                PinBinding: (PinKey.SelectedItem as CaptureShortcut)?.Serialize(), SaveDirectory: directory)
                {
                    UpdateChannel = ChannelToSave(),
                    Theme = ThemeChoice.SelectedIndex switch { 1 => "dark", 2 => "system", _ => "light" },
                    Toolbar = current.Toolbar,
                    ToolbarOverrides = current.ToolbarOverrides,
                    CollapseInlineStyle = current.CollapseInlineStyle,
                    ToolbarLayout = toolbarLayout,
                    ToolbarAlignment = AlignmentChoice.SelectedIndex == 1 ? "left" : "right",
                    PinBorderWidth = border,
                    PinBorderColor = FrameColor.Text,
                    PinBorderDashed = DashFrame.IsChecked == true,
                    PinThumbnailSize = thumb,
                    RecoverableClosedPins = count,
                    PinTopmost = Above.IsChecked == true,
                    PinSnap = Edges.IsChecked == true,
                    PinLocked = FreezePin.IsChecked == true,
                    PinActualSize = Actual.IsChecked == true,
                    PinOpacity = (int)Alpha.Value,
                    FilePathAsText = PathAsText.IsChecked == true,
                    EditOnDone = EditDone.IsChecked == true,
                    StartTool = InitialTools[StartTool.SelectedIndex],
                    ShowToolOptions = current.ShowToolOptions,
                    AutoExpandTools = ShowOptions.IsChecked == true,
                    PaletteOrder = new string(palette),
                    DefaultStyle = style,
                    RememberStyles = KeepStyles.IsChecked == true,
                    ToolStyles = KeepStyles.IsChecked == true && !clearStyles && style == current.DefaultStyle ? current.ToolStyles : null,
                    SmartWindowSelection = Smart.IsChecked == true,
                    StartWithLoupe = LoupeMode.SelectedIndex == 1,
                    Loupe = ReadLoupe(),
                    SelectionBorderWidth = width,
                    SelectionBorderColor = SelectionColorBox.Text,
                    Export = current.Export,
                    DoubleClickCopy = DoubleCopy.IsChecked == true
                }.WithShortcut(Shortcut.SelectedItem as CaptureShortcut))) return;
            Close();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            ShowNotice(Ui.UnableToSaveCheckPermissionsAnd, persistent: true);
        }
        catch (ShortcutRegistrationException error)
        {
            Report(KeysPage, error.Target == ShortcutTarget.Capture ? Shortcut : PinKey,
                Ui.ShortcutUnavailable(error.Target, error.Shortcut));
        }
        catch (InvalidOperationException)
        {
            Status.Text = Ui.CouldNotApplySettings;
        }
    }
}
