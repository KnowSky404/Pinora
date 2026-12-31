using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal partial class RemoteWindow : Window
{
    private readonly BitmapSource? image;
    private readonly string purpose, displayPurpose;
    private CancellationTokenSource? current;
    private bool closed;
    private int revision;
    internal Button SampleButton { get; } = new();
    internal Action<string> CopyText { get; init; } = Clipboard.SetText;

    public RemoteWindow(BitmapSource? image, string text, int target = 0, IRemoteSlots? slots = null)
    {
        InitializeComponent();
        DialogLayout.Track(this, HeaderScroll);
        Credentials.Header = Ui.Chinese ? "API 密钥与凭据管理" : "API key and credentials";
        Destination.Text = TransferSummary.Destination("");

        this.image = image;
        purpose = image == null ? "Remote translation" : "Remote OCR";
        displayPurpose = image == null ? Ui.RemoteTranslation : Ui.RemoteOCR;
        Title = "Pinora · " + displayPurpose;
        Target.ItemsSource = ModelClient.Targets;
        Target.SelectedIndex = target;
        if (image != null)
        {
            Input.Visibility = Target.Visibility = ToLabel.Visibility = Visibility.Collapsed;
            Picture.Source = image;
            Notice.Text = (Ui.Chinese ? $"发送整张图片 · {image.PixelWidth} × {image.PixelHeight} PNG。服务可能保留原图，文字选区不会裁剪图片。" : $"Send the entire {image.PixelWidth} × {image.PixelHeight} PNG. Text selection does not crop it. The service may retain the image.");
        }
        else
        {
            Picture.Visibility = Visibility.Collapsed;
            Input.Text = text;
            UpdateTranslation(Input.Text);
        }
        var kind = image == null ? ServiceKind.RemoteTranslation : ServiceKind.RemoteOcr;
        var commands = new WrapPanel();
        Options.Children.Add(commands);
        ProfileCommands.Add(this, commands, Status, kind,
            () => new(kind, Address.Text.Trim(), Model.Text.Trim(), Target: image == null ? Target.SelectedIndex : 0),
            profile =>
            {
                Secret.Clear();
                Saved.IsChecked = false;
                Address.Text = profile.Address;
                Model.Text = profile.Model;
                Target.SelectedIndex = profile.Target;
                InvalidateResult();
            }, slots);
        SampleButton.Content = image == null
            ? (Ui.Chinese ? "测试翻译（仅样例）…" : "Test translation with sample…")
            : (Ui.Chinese ? "测试模型（仅样图）" : "Test model with sample");
        AutomationProperties.SetAutomationId(SampleButton, image == null ? "TestTranslationSample" : "TestOcrSample");
        if (image == null)
            CommandIcon.DescribeAction(SampleButton, (string)SampleButton.Content, Ui.Chinese
                ? "确认后只发送固定样例和翻译指令，不发送输入框原文。服务可能计费。"
                : "Only the fixed sample and translation instructions are sent after confirmation. Charges may apply.");
        SampleButton.Click += async (_, _) => await Execute("Test");
        commands.Children.Add(SampleButton);
        Address.TextChanged += (_, _) =>
        {
            Destination.Text = TransferSummary.Destination(Address.Text);
            Saved.IsChecked = false;
            Secret.Clear();
            InvalidateResult();
        };
        Saved.Checked += (_, _) => { Secret.Clear(); Secret.IsEnabled = false; InvalidateResult(); };
        Saved.Unchecked += (_, _) => { Secret.IsEnabled = true; InvalidateResult(); };
        Secret.PasswordChanged += (_, _) => InvalidateResult();
        Model.TextChanged += (_, _) => InvalidateResult();
        Target.SelectionChanged += (_, _) => InvalidateResult();
        Result.SelectionChanged += (_, _) => Copy.Content =
            Result.SelectionLength > 0 ? Ui.CopySelection : Ui.CopyAllResults;
        Input.TextChanged += (_, _) =>
        {
            if (image == null && current == null) UpdateTranslation(Input.Text);
            InvalidateResult();
        };
        Closed += (_, _) => { closed = true; current?.Cancel(); Secret.Clear(); };
    }

    private bool UpdateTranslation(string text)
    {
        Notice.Text = TransferSummary.Translation(text, out bool valid);
        Send.IsEnabled = valid;
        return valid;
    }

    private void InvalidateResult()
    {
        revision++;
        Result.Clear();
        Copy.IsEnabled = false;
        Status.Text = Ui.CheckTheServiceAndContentBefore;
    }

    private async void StoreClick(object sender, RoutedEventArgs e) => await Execute("Store");
    private async void ForgetClick(object sender, RoutedEventArgs e) => await Execute("Forget");
    private async void SendClick(object sender, RoutedEventArgs e) => await Execute("Send");
    private void CancelClick(object sender, RoutedEventArgs e) => current?.Cancel();

    // Simulated confirmation must always be paired with a fake transport.
    internal Task SimulateTest(HttpMessageHandler transport, Func<RemoteProxy> readProxy, Func<string, bool> confirm)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(readProxy);
        ArgumentNullException.ThrowIfNull(confirm);
        return Execute("Test", transport, readProxy, confirm);
    }

    private async Task Execute(string action, HttpMessageHandler? transport = null,
        Func<RemoteProxy>? readProxy = null, Func<string, bool>? confirm = null)
    {
        if (closed || current != null || !IsEnabled) return;
        bool sending = action == "Send";
        string text = sending && image == null ? Input.Text : "";
        if (sending && image == null && !UpdateTranslation(text)) return;
        using var cts = new CancellationTokenSource();
        current = cts;
        var token = cts.Token;
        string notice = Notice.Text;
        bool testing = action == "Test";
        long started = 0;
        var stage = image == null
            ? testing ? RemoteStage.TranslationSample : RemoteStage.Translation
            : testing ? RemoteStage.OcrSample : RemoteStage.Ocr;
        void Record(RemoteDiagnostic result)
        {
            if (started != 0)
                CaptureDiagnostics.Session.Record(stage, result, System.Diagnostics.Stopwatch.GetElapsedTime(started));
        }
        bool translationTest = testing && image == null;
        int reviewedRevision = revision;
        RemoteRoute? route = null;
        var submission = sending || testing ? new ModelSubmission() : null;
        try
        {
            var endpoint = new RemoteEndpoint(Address.Text.Trim());
            bool saved = Saved.IsChecked == true;
            if (transport != null && (!testing || saved)) throw new InvalidOperationException();
            string key = Secret.Password;
            string model = Model.Text.Trim(), target = (string)Target.SelectedItem;
            if (submission != null)
            {
                Options.IsEnabled = Send.IsEnabled = false;
                Input.IsReadOnly = true;
                route = await Task.Run(() => RemoteRoute.Read(image == null
                    ? ServiceKind.RemoteTranslation : ServiceKind.RemoteOcr, readProxy), token);
                token.ThrowIfCancellationRequested();
            }
            var sample = testing && image != null ? OcrSample.Create() : null;
            string prompt = action switch
            {
                "Test" when translationTest => TranslationSample.Prompt(model, target, saved),
                "Test" => Ui.Chinese
                    ? $"仅发送本机生成的样图「{sample!.Code}」和{(saved ? "已保存" : "输入")}的密钥以测试模型 {model}？不会发送当前截图，服务可能计费。"
                    : $"Test {model} using the generated sample “{sample!.Code}” and the {(saved ? "saved" : "entered")} key? Your screenshot stays local. Charges may apply.",
                "Store" => Ui.StoreOrReplaceTheKeyFor,
                "Forget" => Ui.DeleteTheSavedKeyForThis,
                _ when Ui.Chinese => $"将{(image == null ? "当前文字" : "整张 PNG 图片")}和{(saved ? "已保存" : "本次输入")}的密钥发送到此服务吗？取消无法撤回已发送的数据。",
                _ => $"Send the {(image == null ? "displayed text" : "entire PNG image")} and {(saved ? "saved" : "entered")} key to this service? Cancelling cannot recall sent data."
            };
            if (action is "Store" or "Forget")
                prompt += Ui.Chinese ? "\n同一用途下，使用上述完整接口地址的所有配置共用此密钥。"
                    : "\nAll profiles for this task using the full endpoint above share this key.";
            string scope = TransferSummary.Route(route);
            if (sending) scope += $"{Ui.Model} {model}\n{notice}\n\n";
            string review = $"{displayPurpose}\n{endpoint.Chat.AbsoluteUri}\n\n{scope}{prompt}";
            bool approved = confirm?.Invoke(review) ?? MessageBox.Show(this, review, Title, MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
            if (!approved || closed || revision != reviewedRevision)
            {
                if (!closed && submission != null) Status.Text = TransferSummary.ModelFailure(Ui.Cancelled, submission);
                return;
            }

            Options.IsEnabled = Send.IsEnabled = false;
            Input.IsReadOnly = true;
            if (!testing) InvalidateResult();
            Status.Text = Ui.WorkingDialog;
            var vault = new WindowsSecret(purpose, endpoint.Chat);
            if (action is "Store" or "Forget")
            {
                await Task.Run(() =>
                {
                    if (action == "Forget") vault.Forget();
                    else { ModelClient.ValidateKey(key); vault.Store(key); }
                }, token);
                token.ThrowIfCancellationRequested();
                Secret.Clear();
                Saved.IsChecked = action == "Store";
                Status.Text = action == "Store" ? Ui.KeyStored : Ui.SavedKeyRemoved;
                return;
            }
            Cancel.IsEnabled = true;
            if (translationTest)
                Notice.Text = Ui.Chinese ? "仅发送固定翻译样例" : "Sending the fixed translation sample only";
            else if (sample != null)
            {
                Picture.Source = sample.Image;
                Notice.Text = Ui.Chinese ? "仅发送测试样图" : "Sending the generated sample only";
            }
            started = System.Diagnostics.Stopwatch.GetTimestamp();
            var result = await RequestDeadline.Run(async lifetime =>
            {
                route!.VerifyConsent(readProxy);
                if (translationTest)
                {
                    await TranslationSample.Test(endpoint, saved ? vault.Read() : key, model, target,
                        lifetime, transport, submission, route);
                    return "";
                }
                if (sample != null)
                    return await sample.Test(endpoint, saved ? vault.Read() : key, model, lifetime, transport, submission, route);
                var png = image == null ? null : RemoteEndpoint.Png(image, lifetime);
                lifetime.ThrowIfCancellationRequested();
                return await ModelClient.Remote(endpoint, saved ? vault.Read() : key, model, text,
                    target, png, lifetime, submission: submission, route: route);
            }, token, RequestDeadline.Model);
            token.ThrowIfCancellationRequested();
            Record(new(sample != null && !sample.Matches(result) ? RemoteOutcome.InvalidResponse : RemoteOutcome.Completed));
            if (translationTest)
            {
                Status.Text = Ui.Chinese ? "翻译测试通过。模型返回了非空文本，未评估翻译质量。"
                    : "Translation test passed. The model returned text. Translation quality was not checked.";
                return;
            }
            if (sample != null)
            {
                Status.Text = sample.Matches(result)
                    ? (Ui.Chinese ? "测试通过，模型正确识别了样图。" : "Test passed. Sample recognized.")
                    : (Ui.Chinese ? "样图识别结果不匹配，请检查视觉模型。" : "Sample mismatch. Check the vision model.");
                return;
            }
            Result.Text = result;
            Copy.IsEnabled = result.Length != 0;
            Status.Text = result.Length == 0 ? Ui.NoTextFound : Ui.Complete;
        }
        catch (Exception error) when (error is OperationCanceledException or TimeoutException)
        {
            Record(RemoteDiagnostic.Failure(error, token.IsCancellationRequested));
            if (!closed) Status.Text = TransferSummary.ModelFailure(token.IsCancellationRequested ? Ui.Cancelled : Ui.RequestTimedOut,
                submission);
        }
        catch (ArgumentException)
        {
            Record(new(RemoteOutcome.Configuration));
            if (!closed) Status.Text = TransferSummary.ModelFailure(Ui.CheckHTTPSBaseURLKeyModel, submission);
        }
        catch (Exception error)
        {
            Record(RemoteDiagnostic.Failure(error, token.IsCancellationRequested));
            if (!closed) Status.Text = TransferSummary.ModelFailure(
                TransferSummary.RouteFailure(error, route) ?? Ui.OperationFailedCheckTheServiceCredential, submission);
        }
        finally
        {
            submission?.Stop();
            Picture.Source = image;
            if (testing && reviewedRevision != revision)
                Status.Text = Ui.CheckTheServiceAndContentBefore;
            current = null;
            if (image == null) UpdateTranslation(Input.Text);
            else
            {
                Notice.Text = notice;
                Send.IsEnabled = true;
            }
            Options.IsEnabled = true;
            Input.IsReadOnly = Cancel.IsEnabled = false;
        }
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        if (closed || !Copy.IsEnabled) return;
        try { CopyText(TextCopy.Value(Result)); Status.Text = Ui.Copied; }
        catch (Exception) { Status.Text = Ui.ClipboardUnavailable; }
    }
}
