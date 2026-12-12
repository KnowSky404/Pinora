using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal sealed class TranslationOptions
{
    public int Port { get; set; } = 11434;
    public string Model { get; set; } = "";
    public int Target { get; set; }
}

internal partial class TranslationWindow : Window
{
    private readonly TranslationOptions settings;
    private CancellationTokenSource? current;
    private bool closed;

    public TranslationWindow(TranslationOptions settings, string text)
    {
        InitializeComponent();
        this.settings = settings;
        Port.Text = settings.Port.ToString();
        Model.Text = settings.Model;
        TargetLanguage.ItemsSource = LocalTranslation.Targets;
        TargetLanguage.SelectedIndex = settings.Target;
        Input.Text = text;
        Closed += (_, _) =>
        {
            closed = true;
            current?.Cancel();
        };
        Input.TextChanged += (_, _) => InvalidateTranslation();
        Model.TextChanged += (_, _) => InvalidateTranslation();
        Port.TextChanged += (_, _) => InvalidateTranslation();
        TargetLanguage.SelectionChanged += (_, _) => InvalidateTranslation();
    }

    private void InvalidateTranslation()
    {
        Result.Clear();
        Copy.IsEnabled = false;
        Status.Text = "Review the text and local destination before sending.";
    }

    private async void SendClick(object sender, RoutedEventArgs e)
    {
        if (current != null || closed)
            return;
        if (!int.TryParse(Port.Text, out int port) || port is < 1 or > 65535 ||
            TargetLanguage.SelectedItem is not string target || string.IsNullOrWhiteSpace(Model.Text))
        {
            Status.Text = "Enter a model and port from 1 to 65535.";
            return;
        }

        using var source = new CancellationTokenSource();
        current = source;
        InvalidateTranslation();
        Options.IsEnabled = Send.IsEnabled = false;
        Input.IsReadOnly = Cancel.IsEnabled = true;
        Status.Text = $"Sending text to 127.0.0.1:{port}…";
        try
        {
            string translated = await LocalTranslation.Translate(port, Model.Text.Trim(), Input.Text, target, source.Token);
            source.Token.ThrowIfCancellationRequested();
            settings.Model = Model.Text.Trim();
            settings.Port = port;
            settings.Target = TargetLanguage.SelectedIndex;
            Result.Text = translated;
            Copy.IsEnabled = true;
            Status.Text = "Translation complete.";
        }
        catch (OperationCanceledException)
        {
            if (!closed)
                Status.Text = source.IsCancellationRequested ? "Request cancelled." : "Translation timed out.";
        }
        catch (ArgumentException)
        {
            if (!closed)
                Status.Text = "Check the model (192 bytes) and source text (1–32768 bytes).";
        }
        catch (Exception)
        {
            if (!closed)
                Status.Text = "Translation failed. Check the local model service and response.";
        }
        finally
        {
            current = null;
            if (!closed)
            {
                Options.IsEnabled = Send.IsEnabled = true;
                Input.IsReadOnly = Cancel.IsEnabled = false;
            }
        }
    }

    private void CancelClick(object sender, RoutedEventArgs e) => current?.Cancel();

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Result.Text);
            Status.Text = "Copied.";
        }
        catch (ExternalException)
        {
            Status.Text = "Clipboard unavailable. Try again.";
        }
    }
}
