using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Pinora.App.Workflows;
using Pinora.Core;

namespace Pinora.App.Presentation;

internal partial class UploadWindow : Window
{
    private readonly BitmapSource image;
    private MicroBin? attempt;
    private CancellationTokenSource? current;
    private bool closed;
    internal Action<string> WriteClipboard { get; init; } = Clipboard.SetText;

    public UploadWindow(BitmapSource image, IRemoteSlots? slots = null)
    {
        InitializeComponent();
        DialogLayout.Track(this, HeaderScroll);
        Credentials.Header = Ui.Chinese ? "登录与密码（可选）" : "Sign-in and password (optional)";
        Destination.Text = TransferSummary.Destination("");
        Notice.Text = Ui.Chinese ? $"上传整张图片 · PNG · {image.PixelWidth} × {image.PixelHeight}"
            : $"Upload the entire image · PNG · {image.PixelWidth} × {image.PixelHeight}";

        Picture.Source = this.image = image;
        Status.Text = (Ui.Chinese ? $"PNG · {image.PixelWidth} × {image.PixelHeight} · 申请不公开列出并保留一周。" : $"PNG · {image.PixelWidth} × {image.PixelHeight} · Requests unlisted access and one week of storage.");
        ProfileCommands.Add(this, Options, Status, ServiceKind.MicroBin,
            () => new(ServiceKind.MicroBin, Address.Text.Trim(), User: User.Text, AutoCopy: AutoCopy.IsChecked == true),
            profile =>
            {
                ResetSecret();
                Address.Text = profile.Address;
                User.Text = profile.User;
                AutoCopy.IsChecked = profile.AutoCopy;
            }, slots);
        Address.TextChanged += (_, _) =>
        {
            Destination.Text = TransferSummary.Destination(Address.Text);
            ResetSecret();
        };
        User.TextChanged += (_, _) => ResetSecret();
        Saved.Checked += (_, _) => { Secret.Clear(); Secret.IsEnabled = false; };
        Saved.Unchecked += (_, _) => Secret.IsEnabled = true;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && (Cancel.IsEnabled || e.IsRepeat))
            {
                e.Handled = true;
                if (!e.IsRepeat) current?.Cancel();
            }
        };
        Closed += (_, _) =>
        {
            closed = true;
            attempt = null;
            Copy.IsEnabled = Markdown.IsEnabled = false;
            Link.Clear();
            Secret.Clear();
            current?.Cancel();
        };
    }

    private void ResetSecret()
    {
        Saved.IsChecked = false;
        Secret.Clear();
    }

    private async void StoreClick(object sender, RoutedEventArgs e) => await Execute("Store");
    private async void ForgetClick(object sender, RoutedEventArgs e) => await Execute("Forget");
    private async void SendClick(object sender, RoutedEventArgs e) => await Execute("Send");
    private void CancelClick(object sender, RoutedEventArgs e) => current?.Cancel();

    // Synthetic confirmation is available only with an in-memory transport and proxy settings.
    internal Task SimulateSend(HttpMessageHandler transport, Func<RemoteProxy> readProxy, Func<string, bool> confirm) =>
        Execute("Send", transport ?? throw new ArgumentNullException(nameof(transport)),
            readProxy ?? throw new ArgumentNullException(nameof(readProxy)), confirm);

    private async Task Execute(string action, HttpMessageHandler? transport = null,
        Func<RemoteProxy>? readProxy = null, Func<string, bool>? confirm = null)
    {
        if (closed || current != null || !IsEnabled) return;
        // A lost receipt must not silently turn a second click into a new upload.
        if (attempt != null && (action != "Send" || attempt.Receipt == null || Link.Text.Length != 0)) return;
        using var cts = new CancellationTokenSource();
        var token = cts.Token;
        current = cts;
        RemoteRoute? route = null;
        var stage = attempt?.Receipt == null ? RemoteStage.Upload : RemoteStage.Attachment;
        long started = 0;
        try
        {
            var service = attempt ?? new MicroBin(Address.Text.Trim(), User.Text);
            bool checking = service.Receipt != null;
            bool saved = Saved.IsChecked == true;
            if (saved && transport != null) throw new InvalidOperationException();
            bool autoCopy = AutoCopy.IsChecked == true;
            string password = Secret.Password;
            string auth = service.User.Length != 0 ? Ui.AdminLogin
                : !checking && (saved || password.Length > 0) ? Ui.UploaderPassword : Ui.Anonymous;
            string prompt = action switch
            {
                "Store" => Ui.StoreOrReplaceThePasswordFor,
                "Forget" => Ui.RemoveTheSavedPasswordForThis,
                _ when checking => Ui.CheckTheAttachmentAgainWithoutRe,
                _ => Ui.UploadTheDisplayedPNGAsAn
            };
            Options.IsEnabled = AutoCopy.IsEnabled = Send.IsEnabled = false;
            if (action == "Send")
            {
                if (autoCopy) prompt += Ui.NTheVerifiedURLWillBeCopied;
                Cancel.Visibility = Visibility.Visible;
                Cancel.IsEnabled = true;
                route = await Task.Run(() => RemoteRoute.Read(ServiceKind.MicroBin, readProxy), token);
                token.ThrowIfCancellationRequested();
            }
            // Never display an unverified private attachment URL in the review prompt.
            var destination = checking ? service.Base.GetLeftPart(UriPartial.Authority) : service.UploadUri.AbsoluteUri;
            var scope = action != "Send" ? "" : checking
                ? Ui.Chinese ? "仅检查附件的 PNG 签名\n" : "Check the attachment’s PNG signature only\n"
                : Notice.Text + "\n";
            string review = $"MicroBin · {auth}\n{destination}\n\n{TransferSummary.Route(route)}{scope}{prompt}";
            bool approved = confirm?.Invoke(review) ?? MessageBox.Show(this, review, Title, MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
            if (!approved || closed)
            {
                if (!closed && action == "Send") Status.Text = checking
                    ? Ui.Cancelled + Ui.CheckTheAttachmentAgainWithoutUploading
                    : Ui.Chinese ? "已取消，图片未提交。" : "Cancelled. Image not submitted.";
                return;
            }
            Status.Text = Ui.WorkingDialog;
            if (action != "Send")
            {
                await Task.Run(() =>
                {
                    if (action == "Forget") service.Credential.Forget();
                    else { service.Validate(password); service.Credential.Store(password); }
                }, token);
                token.ThrowIfCancellationRequested();
                Secret.Clear();
                Saved.IsChecked = action == "Store";
                Status.Text = action == "Store" ? Ui.PasswordStored : Ui.SavedPasswordRemoved;
                return;
            }
            started = System.Diagnostics.Stopwatch.GetTimestamp();
            attempt = service;
            Uri receipt = await RequestDeadline.Run(async lifetime =>
            {
                route!.VerifyConsent(readProxy);
                var png = checking ? null : RemoteEndpoint.Png(image, lifetime);
                lifetime.ThrowIfCancellationRequested();
                var credential = checking && service.User.Length == 0 ? "" : saved ? service.Credential.Read() : password;
                return await service.Send(credential, png, lifetime, transport, route);
            }, token, RequestDeadline.Upload, waitForSubmission: true);
            token.ThrowIfCancellationRequested();
            CaptureDiagnostics.Session.Record(stage, new(RemoteOutcome.Completed), System.Diagnostics.Stopwatch.GetElapsedTime(started));
            Link.Text = receipt.AbsoluteUri;
            Link.Visibility = Copy.Visibility = Markdown.Visibility = Visibility.Visible;
            Copy.IsEnabled = Markdown.IsEnabled = true;
            Status.Text = Ui.PNGSignatureVerifiedKeepThisLink;
            if (autoCopy) CopyText(Link.Text);
        }
        catch (Exception error)
        {
            if (started != 0)
                CaptureDiagnostics.Session.Record(attempt?.Receipt != null ? RemoteStage.Attachment : stage,
                    RemoteDiagnostic.Failure(error, token.IsCancellationRequested), System.Diagnostics.Stopwatch.GetElapsedTime(started));
            if (closed) return;
            string reason = error is OperationCanceledException or TimeoutException
                ? (token.IsCancellationRequested ? Ui.Cancelled : Ui.TimedOut) : Ui.OperationFailed;
            var network = action == "Send" && !token.IsCancellationRequested ? TransferSummary.RouteFailure(error, route) : null;
            Status.Text = network != null && attempt?.Submitted != true
                ? network + (Ui.Chinese ? " 图片未提交。" : " Image not submitted.")
                : (network ?? reason) + (action == "Send" ? TransferSummary.UploadFailure(attempt) : Ui.CheckHTTPSURLCredentialsAndPNG);
        }
        finally
        {
            current = null;
            if (attempt?.Submitted != true) attempt = null;
            Options.IsEnabled = attempt == null;
            AutoCopy.IsEnabled = Send.IsEnabled = attempt == null || (attempt.Receipt != null && Link.Text.Length == 0);
            if (attempt?.Receipt != null) Send.Content = Ui.CheckAttachmentDialog;
            if (attempt != null) Notice.Text = TransferSummary.UploadNotice(attempt, Link.Text.Length != 0);
            Cancel.Visibility = Visibility.Collapsed;
            Cancel.IsEnabled = false;
        }
    }

    private void CopyClick(object sender, RoutedEventArgs e) => CopyText(Link.Text);
    private void MarkdownClick(object sender, RoutedEventArgs e) => CopyText($"![截图](<{Link.Text}>)");

    private void CopyText(string value)
    {
        if (closed || Link.Text.Length == 0) return;
        try { WriteClipboard(value); Status.Text = Ui.CopiedKeepThisLinkPrivate; }
        catch (Exception) { Status.Text = Ui.ClipboardUnavailableCopyAgainWhenReady; }
    }
}
