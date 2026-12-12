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
    private bool recording;

    internal PreferencesWindow(CapturePreferences current, Action<CapturePreferences> save)
    {
        this.save = save;
        InitializeComponent();
        foreach (var box in new[] { Shortcut, PinKey })
        {
            foreach (var digit in Enumerable.Range(0, 10))
                box.Items.Add(CaptureShortcut.Digit(digit));
            box.Items.Add("Disabled");
        }
        DirectoryField.Text = current.SaveDirectory ?? "";
        Deactivated += StopRecording;
        Format.ItemsSource = new[] { "PNG", "JPEG", "WebP" };
        Delay.Text = current.DelaySeconds.ToString();
        Populate(current);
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
            box.SelectedIndex = 10;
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
        Status.Text = "Use Ctrl or Alt with letters, digits, punctuation or navigation keys, or F1–F24 except F12. Shift is optional. Esc cancels.";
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
            Status.Text = "Shortcut recorded. Save to apply.";
        }
        catch (InvalidDataException)
        {
            Status.Text = "Unsupported shortcut. Try Ctrl+Alt+S or press Esc to cancel.";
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
            Sample.Text = "Invalid file name template.";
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
            Status.Text = state.Status;
            if (state.Enabled is not bool active)
                return;
            string question = active ? "Remove this installation from startup now?" :
                "Start this installation when you sign in? Applies immediately.";
            if (MessageBox.Show(this, state.Status + "\n" + question, "Pinora · Startup",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                Status.Text = (await System.Threading.Tasks.Task.Run(() => LoginStartup.Change(!active))).Status;
        }
        catch (Exception) { Status.Text = "Cannot manage startup. Check Windows permissions."; }
        finally { button.IsEnabled = true; }
    }

    private void ImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Tauri settings (settings.json)|settings.json" };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            Populate(CapturePreferences.Read(dialog.FileName, legacy: true));
            Status.Text = "Imported for review. Save to apply.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Status.Text = "Cannot import. Check permissions, version 1, supported shortcut and PNG/JPEG/WebP format.";
        }
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(Quality.Text, out int quality) || quality is < 1 or > 100
            || !int.TryParse(Delay.Text, out int delay) || delay is < 0 or > 30)
        {
            Status.Text = "Enter a delay from 0 to 30 and quality from 1 to 100.";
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
                    Status.Text = "Check quick save name. Use a valid template without a path or extension.";
                    return;
                }
            }
            if (PinKey.SelectedItem is CaptureShortcut pin && pin == Shortcut.SelectedItem as CaptureShortcut)
            {
                Status.Text = "Use different shortcuts for capture and clipboard pins.";
                return;
            }
            string? directory = DirectoryField.Text.Length == 0 ? null : DirectoryField.Text;
            if (directory != null)
            {
                string expanded = DirectoryPattern.Expand(directory, Environment.GetEnvironmentVariable);
                if (!Path.IsPathFullyQualified(expanded) || !char.IsAsciiLetter(expanded[0]))
                {
                    Status.Text = "Use a local absolute directory.";
                    return;
                }
            }
            save(new CapturePreferences(null,
                Format.SelectedIndex == 2 ? "webp" : Format.SelectedIndex == 0 ? "png" : "jpeg", quality, delay, OutputNameTemplate: pattern,
                PinBinding: (PinKey.SelectedItem as CaptureShortcut)?.Serialize(), SaveDirectory: directory)
                .WithShortcut(Shortcut.SelectedItem as CaptureShortcut));
            DialogResult = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            Status.Text = "Unable to save. Check permissions and the existing settings file.";
        }
        catch (InvalidOperationException)
        {
            Status.Text = "Shortcut unavailable. Choose another shortcut or disable it.";
        }
    }
}
