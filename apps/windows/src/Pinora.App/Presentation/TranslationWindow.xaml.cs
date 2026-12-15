using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text;
using System.Windows.Controls;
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
        DialogLayout.Track(this, HeaderScroll);
        this.settings = settings;
        Port.Text = settings.Port.ToString();
        Model.Text = settings.Model;
        TargetLanguage.ItemsSource = ModelClient.Targets;
        TargetLanguage.SelectedIndex = settings.Target;
        ProfileCommands.Add(this, Options, Status, ServiceKind.LocalTranslation,
            () => new(ServiceKind.LocalTranslation, Model: Model.Text.Trim(), Port: int.Parse(Port.Text),
                Target: TargetLanguage.SelectedIndex),
            profile =>
            {
                Model.Text = profile.Model;
                Port.Text = profile.Port.ToString();
                TargetLanguage.SelectedIndex = profile.Target;
                InvalidateTranslation();
            });
        Input.Text = text;
        Closed += (_, _) =>
        {
            closed = true;
            current?.Cancel();
        };
        Input.TextChanged += (_, _) => { InvalidateTranslation(); UpdateSource(); };
        Input.SelectionChanged += (_, _) => UpdateCopyLabels();
        Result.SelectionChanged += (_, _) => UpdateCopyLabels();
        UpdateSource();
        Model.TextChanged += (_, _) => InvalidateTranslation();
        Port.TextChanged += (_, _) => InvalidateTranslation();
        TargetLanguage.SelectionChanged += (_, _) => InvalidateTranslation();
    }

    private void UpdateSource()
    {
        int bytes = Encoding.UTF8.GetByteCount(Input.Text);
        Bytes.Text = Ui.Chinese ? $"{bytes} / 32768 字节" : $"{bytes} / 32768 bytes";
        Bytes.SetResourceReference(TextBlock.ForegroundProperty, bytes > 32768 ? "Warning" : "Muted");
        CopySource.IsEnabled = bytes > 0;
        if (current == null)
            Send.IsEnabled = bytes is > 0 and <= 32768 && !string.IsNullOrWhiteSpace(Input.Text);
    }

    internal static string CopyValue(TextBox box) => box.SelectionLength > 0 ? box.SelectedText : box.Text;

    private void UpdateCopyLabels()
    {
        CopySource.Content = Input.SelectionLength > 0
            ? (Ui.Chinese ? "复制选中原文" : "Copy source selection") : Ui.CopySourceText;
        Copy.Content = Result.SelectionLength > 0
            ? (Ui.Chinese ? "复制选中译文" : "Copy translated selection") : Ui.CopyTranslation;
    }

    private void InvalidateTranslation()
    {
        Result.Clear();
        Copy.IsEnabled = false;
        Status.Text = Ui.ReviewTheTextAndLocalDestination;
    }

    private void RemoteClick(object sender, RoutedEventArgs e) =>
        new RemoteWindow(null, Input.Text, TargetLanguage.SelectedIndex) { Owner = this }.ShowDialog();

    private async void SendClick(object sender, RoutedEventArgs e)
    {
        if (current != null || closed)
            return;
        if (!int.TryParse(Port.Text, out int port) || port is < 1 or > 65535 ||
            TargetLanguage.SelectedItem is not string target || string.IsNullOrWhiteSpace(Model.Text))
        {
            Status.Text = Ui.EnterAModelAndPortFrom;
            return;
        }

        using var source = new CancellationTokenSource();
        current = source;
        InvalidateTranslation();
        Options.IsEnabled = Remote.IsEnabled = Send.IsEnabled = false;
        Input.IsReadOnly = Cancel.IsEnabled = true;
        Status.Text = (Ui.Chinese ? $"正在发送文字至 127.0.0.1:{port}…" : $"Sending text to 127.0.0.1:{port}…");
        try
        {
            string model = Model.Text.Trim(), input = Input.Text;
            string translated = await RequestDeadline.Run(token =>
                ModelClient.Translate(port, model, input, target, token), source.Token, RequestDeadline.Model);
            source.Token.ThrowIfCancellationRequested();
            settings.Model = Model.Text.Trim();
            settings.Port = port;
            settings.Target = TargetLanguage.SelectedIndex;
            Result.Text = translated;
            Copy.IsEnabled = true;
            Status.Text = Ui.TranslationComplete;
        }
        catch (Exception error) when (error is OperationCanceledException or TimeoutException)
        {
            if (!closed)
                Status.Text = source.IsCancellationRequested ? Ui.RequestCancelled : Ui.TranslationTimedOut;
        }
        catch (ArgumentException)
        {
            if (!closed)
                Status.Text = Ui.CheckTheModelBytesAndSource;
        }
        catch (Exception)
        {
            if (!closed)
                Status.Text = Ui.TranslationFailedCheckTheLocalModel;
        }
        finally
        {
            current = null;
            if (!closed)
            {
                Options.IsEnabled = Remote.IsEnabled = Send.IsEnabled = true;
                Input.IsReadOnly = Cancel.IsEnabled = false;
            }
        }
    }

    private void CancelClick(object sender, RoutedEventArgs e) => current?.Cancel();

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(CopyValue(sender == CopySource ? Input : Result));
            Status.Text = Ui.Copied;
        }
        catch (ExternalException)
        {
            Status.Text = Ui.ClipboardUnavailableTryAgain;
        }
    }
}
