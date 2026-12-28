using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal partial class UploadWindow : Window
{
    private readonly BitmapSource image;
    private MicroBin? attempt;
    private CancellationTokenSource? current;
    private bool closed;

    public UploadWindow(BitmapSource image)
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
            });
        Address.TextChanged += (_, _) =>
        {
            Destination.Text = TransferSummary.Destination(Address.Text);
            ResetSecret();
        };
        User.TextChanged += (_, _) => ResetSecret();
        Saved.Checked += (_, _) => { Secret.Clear(); Secret.IsEnabled = false; };
        Saved.Unchecked += (_, _) => Secret.IsEnabled = true;
        Closed += (_, _) => { closed = true; current?.Cancel(); Secret.Clear(); };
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

    private async Task Execute(string action)
    {
        if (closed || current != null) return;
        using var cts = new CancellationTokenSource();
        var token = cts.Token;
        current = cts;
        try
        {
            var service = attempt ?? new MicroBin(Address.Text.Trim(), User.Text);
            bool checking = service.Receipt != null;
            bool saved = Saved.IsChecked == true;
            string password = Secret.Password;
            string auth = service.User.Length != 0 ? Ui.AdminLogin : saved || password.Length > 0 ? Ui.UploaderPassword : Ui.Anonymous;
            string prompt = action switch
            {
                "Store" => Ui.StoreOrReplaceThePasswordFor,
                "Forget" => Ui.RemoveTheSavedPasswordForThis,
                _ when checking => Ui.CheckTheAttachmentAgainWithoutRe,
                _ => Ui.UploadTheDisplayedPNGAsAn
            };
            if (action == "Send" && AutoCopy.IsChecked == true) prompt += Ui.NTheVerifiedURLWillBeCopied;
            if (MessageBox.Show(this, $"{prompt}\n\n{auth}\n{service.UploadUri.AbsoluteUri}", Title, MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes || closed) return;
            Options.IsEnabled = Send.IsEnabled = false;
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
            attempt = service;
            Cancel.Visibility = Visibility.Visible;
            Cancel.IsEnabled = true;
            Uri receipt = await RequestDeadline.Run(async lifetime =>
            {
                var png = checking ? null : RemoteEndpoint.Png(image, lifetime);
                lifetime.ThrowIfCancellationRequested();
                return await service.Send(saved ? service.Credential.Read() : password, png, lifetime);
            }, token, RequestDeadline.Upload, waitForSubmission: true);
            token.ThrowIfCancellationRequested();
            Link.Text = receipt.AbsoluteUri;
            Link.Visibility = Copy.Visibility = Markdown.Visibility = Visibility.Visible;
            Copy.IsEnabled = Markdown.IsEnabled = true;
            Status.Text = Ui.PNGSignatureVerifiedKeepThisLink;
            if (AutoCopy.IsChecked == true) CopyText(Link.Text);
        }
        catch (Exception error)
        {
            if (closed) return;
            string reason = error is OperationCanceledException or TimeoutException
                ? (token.IsCancellationRequested ? Ui.Cancelled : Ui.TimedOut) : Ui.OperationFailed;
            Status.Text = reason + (attempt?.Receipt != null ? Ui.CheckTheAttachmentAgainWithoutUploading
                : attempt?.Submitted == true ? Ui.UploadStatusUnknownCheckTheServer
                : Ui.CheckHTTPSURLCredentialsAndPNG);
        }
        finally
        {
            current = null;
            if (attempt?.Submitted != true) attempt = null;
            Options.IsEnabled = attempt == null;
            Send.IsEnabled = attempt == null || (attempt.Receipt != null && Link.Text.Length == 0);
            if (attempt != null) Send.Content = Ui.CheckAttachmentDialog;
            if (attempt?.Receipt != null)
                Notice.Text = Ui.Chinese ? "附件已提交 · 复核链接不会再次上传" : "Attachment submitted · Link checks do not upload again";
            Cancel.Visibility = Visibility.Collapsed;
            Cancel.IsEnabled = false;
        }
    }

    private void CopyClick(object sender, RoutedEventArgs e) => CopyText(Link.Text);
    private void MarkdownClick(object sender, RoutedEventArgs e) => CopyText($"![截图](<{Link.Text}>)");

    private void CopyText(string value)
    {
        try { Clipboard.SetText(value); Status.Text = Ui.CopiedKeepThisLinkPrivate; }
        catch (Exception) { Status.Text = Ui.ClipboardUnavailableCopyAgainWhenReady; }
    }
}
