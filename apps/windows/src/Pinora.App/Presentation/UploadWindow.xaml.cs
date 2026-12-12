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
        Picture.Source = this.image = image;
        Status.Text = $"PNG · {image.PixelWidth} × {image.PixelHeight} · Requests unlisted access and one week of storage.";
        Address.TextChanged += (_, _) => ResetSecret();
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
            string auth = service.User.Length != 0 ? "Admin login" : saved || password.Length > 0 ? "Uploader password" : "Anonymous";
            string prompt = action switch
            {
                "Store" => "Store or replace the password for this service and user in Windows Credential Manager?",
                "Forget" => "Remove the saved password for this service and user?",
                _ when checking => "Check the attachment again without re-uploading the image?",
                _ => "Upload the displayed PNG as an unlisted attachment for one week? Cancelling cannot recall it."
            };
            if (action == "Send" && AutoCopy.IsChecked == true) prompt += "\nThe verified URL will be copied to your system clipboard.";
            if (MessageBox.Show(this, $"{prompt}\n\n{auth}\n{service.UploadUri.AbsoluteUri}", Title, MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes || closed) return;
            Options.IsEnabled = Send.IsEnabled = false;
            Status.Text = "Working…";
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
                Status.Text = action == "Store" ? "Password stored." : "Saved password removed.";
                return;
            }
            attempt = service;
            Cancel.IsEnabled = true;
            Uri receipt = await Task.Run(async () =>
            {
                var png = checking ? null : RemoteEndpoint.Png(image);
                token.ThrowIfCancellationRequested();
                return await service.Send(saved ? service.Credential.Read() : password, png, token);
            }, token);
            token.ThrowIfCancellationRequested();
            Link.Text = receipt.AbsoluteUri;
            Copy.IsEnabled = Markdown.IsEnabled = true;
            Status.Text = "PNG signature verified. Keep this link private.";
            if (AutoCopy.IsChecked == true) CopyText(Link.Text);
        }
        catch (Exception error)
        {
            if (closed) return;
            string reason = error is OperationCanceledException
                ? (token.IsCancellationRequested ? "Cancelled." : "Timed out.") : "Operation failed.";
            Status.Text = reason + (attempt?.Receipt != null ? " Check the attachment again without uploading."
                : attempt?.Submitted == true ? " Upload status unknown. Check the server before starting a new upload."
                : " Check HTTPS URL, credentials and PNG limits (16 MiB, 8192 per side, 16 Mi pixels).");
        }
        finally
        {
            current = null;
            if (attempt?.Submitted != true) attempt = null;
            Options.IsEnabled = attempt == null;
            Send.IsEnabled = attempt == null || (attempt.Receipt != null && Link.Text.Length == 0);
            if (attempt != null) Send.Content = "Check attachment…";
            Cancel.IsEnabled = false;
        }
    }

    private void CopyClick(object sender, RoutedEventArgs e) => CopyText(Link.Text);
    private void MarkdownClick(object sender, RoutedEventArgs e) => CopyText($"![截图](<{Link.Text}>)");

    private void CopyText(string value)
    {
        try { Clipboard.SetText(value); Status.Text = "Copied. Keep this link private."; }
        catch (Exception) { Status.Text = "Clipboard unavailable. Copy again when ready."; }
    }
}
