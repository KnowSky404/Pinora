using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Pinora.Platform.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow : Window
{
    private readonly Action<CapturePreferences> save;
    private readonly CapturePreferences current;
    private bool clearStyles;
    private bool recording;

    internal PreferencesWindow(CapturePreferences current, Action<CapturePreferences> save)
    {
        this.current = current;
        this.save = save;
        InitializeComponent();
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
        DefaultColor.ItemsSource = new[] { Ui.Red, Ui.Yellow, Ui.Blue, Ui.Green, Ui.White, Ui.Black };
        DefaultPattern.ItemsSource = new[] { Ui.Solid, Ui.Dashed, Ui.Dotted };
        SetPins(current);
        SetStyles(current);
        AlignmentChoice.ItemsSource = Ui.Chinese ? new[] { "右对齐", "左对齐" } : new[] { "Right", "Left" };
        SetCapture(current);
        Populate(current);
    }

    private void SetPins(CapturePreferences settings)
    {
        Above.IsChecked = settings.PinTopmost;
        Edges.IsChecked = settings.PinSnap;
        FreezePin.IsChecked = settings.PinLocked;
        Actual.IsChecked = settings.PinActualSize;
        Alpha.Value = settings.PinOpacity;
        FrameWidthBox.Text = settings.PinBorderWidth.ToString();
        FrameColor.Text = settings.PinBorderColor;
        DashFrame.IsChecked = settings.PinBorderDashed;
        ThumbSize.Text = settings.PinThumbnailSize.ToString();
        HistoryCount.Text = settings.RecoverableClosedPins.ToString();
    }

    private void SetStyles(CapturePreferences settings)
    {
        DefaultColor.SelectedIndex = settings.DefaultStyle.Color;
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
    }

    private void ClearStyles(object sender, RoutedEventArgs e)
    {
        clearStyles = true;
        ClearStylesButton.IsEnabled = false;
        Status.Text = Ui.Chinese ? "保存后清除已记忆的样式。" : "Save to clear remembered styles.";
    }

    private void SetCapture(CapturePreferences settings)
    {
        AlignmentChoice.SelectedIndex = settings.ToolbarAlignment == "left" ? 1 : 0;
        Delay.Text = settings.DelaySeconds.ToString();
        Smart.IsChecked = settings.SmartWindowSelection;
        Loupe.IsChecked = settings.StartWithLoupe;
        DoubleCopy.IsChecked = settings.DoubleClickCopy;
    }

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

    private void StartRecording(object sender, RoutedEventArgs e)
    {
        ((Button)sender).Focus();
        recording = true;
        Status.Text = Ui.UseCtrlOrAltWithLetters;
    }

    private void StopRecording(object? sender, EventArgs e)
    {
        if (recording)
            Status.Text = "";
        recording = false;
    }

    private void RecordKey(object sender, KeyEventArgs e)
    {
        if (!recording)
            return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (e.IsRepeat || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt)
            return;
        if (key == Key.Escape)
        {
            StopRecording(sender, e);
            return;
        }
        try
        {
            SelectShortcut(sender == Record ? Shortcut : PinKey, FromKey(key, Keyboard.Modifiers));
            StopRecording(sender, e);
            Status.Text = HasConflict ? "" : Ui.ShortcutRecordedSaveToApply;
        }
        catch (InvalidDataException)
        {
            Status.Text = Ui.UnsupportedShortcutTryCtrlAltS;
        }
    }

    internal static CaptureShortcut FromKey(Key key, ModifierKeys modifiers)
    {
        if (modifiers.HasFlag(ModifierKeys.Windows))
            throw new InvalidDataException("Windows combinations are reserved.");
        string code = key switch
        {
            >= Key.A and <= Key.Z => $"Key{key}",
            >= Key.D0 and <= Key.D9 => $"Digit{key - Key.D0}",
            >= Key.F1 and <= Key.F24 => key.ToString(),
            _ => ShortcutKeys.FromKey(key)
        };
        return CaptureShortcut.Parse((modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "")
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
            Sample.Text = OutputName.Render(pattern, DateTime.Now, 1);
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

    private async void Startup(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.IsEnabled = false;
        try
        {
            var state = await System.Threading.Tasks.Task.Run(() => LoginStartup.Change());
            if (!IsVisible)
                return;
            Status.Text = Ui.StartupState(state.Status);
            if (state.Enabled is not bool active)
                return;
            string question = active ? Ui.RemoveThisInstallationFromStartupNow :
                Ui.StartThisInstallationWhenYouSign;
            if (MessageBox.Show(this, Ui.StartupState(state.Status) + "\n" + question, Ui.PinoraStartup,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                Status.Text = Ui.StartupState((await System.Threading.Tasks.Task.Run(() => LoginStartup.Change(!active))).Status);
        }
        catch (Exception) { Status.Text = Ui.CannotManageStartupCheckWindowsPermissions; }
        finally { button.IsEnabled = true; }
    }

    private void ImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Ui.TauriSettingsSettingsJsonSettingsJson };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            Populate(CapturePreferences.Read(dialog.FileName, legacy: true));
            KeysPage.IsSelected = true;
            Status.Text = Ui.ImportedForReviewSaveToApply;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Status.Text = Ui.CannotImportCheckPermissionsVersionSupported;
        }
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
        });
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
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
        if (!int.TryParse(FrameWidthBox.Text, out int border) || border is < 1 or > 12)
        {
            Report(PinsPage, FrameWidthBox, Ui.FrameWidth);
            return;
        }
        if (FrameColor.Text.Length != 7 || !FrameColor.Text.StartsWith('#') || !FrameColor.Text.Skip(1).All(char.IsAsciiHexDigit))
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
                    OutputName.Render(pattern, DateTime.Now, 1000);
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
                if (!Path.IsPathFullyQualified(expanded) || !char.IsAsciiLetter(expanded[0]))
                {
                    Report(OutputPage, DirectoryField, Ui.UseALocalAbsoluteDirectory);
                    return;
                }
            }
            var style = current.DefaultStyle with
            {
                Color = DefaultColor.SelectedIndex, Width = (int)DefaultWidth.Value, Pattern = DefaultPattern.SelectedIndex
            };
            save(new CapturePreferences(null,
                Format.SelectedIndex == 2 ? "webp" : Format.SelectedIndex == 0 ? "png" : "jpeg", quality, delay, OutputNameTemplate: pattern,
                PinBinding: (PinKey.SelectedItem as CaptureShortcut)?.Serialize(), SaveDirectory: directory)
                {
                    Theme = ThemeChoice.SelectedIndex switch { 1 => "dark", 2 => "system", _ => "light" },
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
                    DefaultStyle = style,
                    RememberStyles = KeepStyles.IsChecked == true,
                    ToolStyles = KeepStyles.IsChecked == true && !clearStyles && style == current.DefaultStyle ? current.ToolStyles : null,
                    SmartWindowSelection = Smart.IsChecked == true,
                    StartWithLoupe = Loupe.IsChecked == true,
                    DoubleClickCopy = DoubleCopy.IsChecked == true
                }.WithShortcut(Shortcut.SelectedItem as CaptureShortcut));
            DialogResult = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            Status.Text = Ui.UnableToSaveCheckPermissionsAnd;
        }
        catch (InvalidOperationException)
        {
            Report(KeysPage, Shortcut, Ui.ShortcutUnavailableChooseAnotherShortcutOr);
        }
    }
}
