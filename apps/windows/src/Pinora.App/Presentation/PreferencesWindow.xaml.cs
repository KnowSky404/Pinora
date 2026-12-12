using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class PreferencesWindow : Window
{
    private readonly Action<CapturePreferences> save;

    internal PreferencesWindow(CapturePreferences current, Action<CapturePreferences> save)
    {
        this.save = save;
        InitializeComponent();
        Shortcut.ItemsSource = Enumerable.Range(0, 10).Select(n => $"Ctrl+Shift+{n}").Append("Disabled");
        Format.ItemsSource = new[] { "PNG", "JPEG" };
        Delay.Text = current.DelaySeconds.ToString();
        Populate(current);
    }

    private void Populate(CapturePreferences settings)
    {
        Shortcut.SelectedIndex = settings.ShortcutDigit ?? 10;
        Format.SelectedIndex = settings.Format == "png" ? 0 : 1;
        Quality.Text = settings.JpegQuality.ToString();
        NamePattern.Text = settings.OutputNameTemplate ?? "";
        PreviewName();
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
            Status.Text = "Cannot import. Check permissions, version 1, Ctrl+Shift+digit and PNG/JPEG format.";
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
            save(new CapturePreferences(Shortcut.SelectedIndex == 10 ? null : Shortcut.SelectedIndex,
                Format.SelectedIndex == 0 ? "png" : "jpeg", quality, delay, OutputNameTemplate: pattern));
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
