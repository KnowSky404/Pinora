using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
    private string? sending;
    private bool closed;
    internal Action<string> CopyText { get; init; } = Clipboard.SetText;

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
        bool valid = ModelClient.ValidSource(Input.Text, out int bytes);
        string count = $"{bytes} / {ModelClient.TranslationByteLimit}";
        Bytes.Text = Ui.Chinese ? $"{count} 字节" : $"{count} bytes";
        Bytes.SetResourceReference(TextBlock.ForegroundProperty, bytes > ModelClient.TranslationByteLimit ? "Warning" : "Muted");
        CopySource.IsEnabled = bytes > 0;
        if (current == null)
            Send.IsEnabled = valid;
    }

    private void UpdateCopyLabels()
    {
        CopySource.Content = Input.SelectionLength > 0
            ? (Ui.Chinese ? "复制选中原文" : "Copy source selection") : Ui.CopySourceText;
        Copy.Content = Result.SelectionLength > 0
            ? (Ui.Chinese ? "复制选中译文" : "Copy translated selection") : Ui.CopyTranslation;
    }

    private void InvalidateTranslation()
    {
        current?.Cancel();
        Result.Clear();
        ResultLabel.Content = Ui.Translation;
        Copy.IsEnabled = false;
        Status.Text = Ui.ReviewTheTextAndLocalDestination;
    }

    private void RemoteClick(object sender, RoutedEventArgs e)
    {
        if (closed || !Remote.IsEnabled) return;
        new RemoteWindow(null, Input.Text, TargetLanguage.SelectedIndex) { Owner = this }.ShowDialog();
    }

    private async void SendClick(object sender, RoutedEventArgs e) => await SendAsync();

    internal async Task SendAsync(Func<CancellationToken, Task<string>>? translate = null)
    {
        if (current != null || closed || !Send.IsEnabled)
            return;
        if (!int.TryParse(Port.Text, out int port) || port is < 1 or > 65535 ||
            TargetLanguage.SelectedItem is not string target || string.IsNullOrWhiteSpace(Model.Text))
        {
            Status.Text = Ui.EnterAModelAndPortFrom;
            return;
        }

        using var source = new CancellationTokenSource();
        current = source;
        if (Result.Text.Length > 0)
            ResultLabel.Content = Ui.Chinese ? "上次译文" : "Previous translation";
        Result.IsEnabled = Copy.IsEnabled = false;
        Options.IsEnabled = Remote.IsEnabled = Send.IsEnabled = false;
        Input.IsReadOnly = Cancel.IsEnabled = true;
        Status.Text = sending = Ui.Chinese ? $"正在发送文字至 127.0.0.1:{port}…" : $"Sending text to 127.0.0.1:{port}…";
        try
        {
            string model = Model.Text.Trim(), input = Input.Text;
            string translated = await RequestDeadline.Run(translate ?? (token =>
                ModelClient.Translate(port, model, input, target, token)), source.Token, RequestDeadline.Model);
            source.Token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(translated))
            {
                Status.Text = Ui.TranslationFailedCheckTheLocalModel;
                return;
            }
            settings.Model = model;
            settings.Port = port;
            settings.Target = TargetLanguage.SelectedIndex;
            Result.Text = translated;
            Result.Select(0, 0);
            ResultLabel.Content = Ui.Translation;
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
            sending = null;
            if (!closed)
            {
                Result.IsEnabled = Options.IsEnabled = Remote.IsEnabled = true;
                Copy.IsEnabled = Result.Text.Length > 0;
                Input.IsReadOnly = Cancel.IsEnabled = false;
                UpdateSource();
            }
        }
    }

    private void CancelClick(object sender, RoutedEventArgs e) => current?.Cancel();

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        if (closed || sender is not Button { IsEnabled: true }) return;
        string feedback;
        try
        {
            CopyText(TextCopy.Value(sender == CopySource ? Input : Result));
            feedback = Ui.Copied;
        }
        catch (ExternalException)
        {
            feedback = Ui.ClipboardUnavailableTryAgain;
        }
        Status.Text = sending == null ? feedback : $"{sending} {feedback}";
    }
}
