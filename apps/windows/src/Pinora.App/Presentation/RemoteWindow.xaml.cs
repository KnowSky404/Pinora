using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using Pinora.App.Workflows;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal partial class RemoteWindow : Window
{
    private readonly BitmapSource? image;
    private readonly string purpose;
    private CancellationTokenSource? current;
    private bool closed;

    public RemoteWindow(BitmapSource? image, string text, int target = 0)
    {
        InitializeComponent();
        this.image = image;
        purpose = image == null ? "Remote translation" : "Remote OCR";
        Title = "Pinora · " + purpose;
        Target.ItemsSource = ModelClient.Targets;
        Target.SelectedIndex = target;
        if (image != null)
        {
            Input.Visibility = Target.Visibility = ToLabel.Visibility = Visibility.Collapsed;
            Picture.Source = image;
            Notice.Text = $"Review this {image.PixelWidth} × {image.PixelHeight} image. The service will receive the entire PNG and may retain it.";
        }
        else
        {
            Picture.Visibility = Visibility.Collapsed;
            Input.Text = text;
            Notice.Text = "Review the text before sending. The service may retain it. No image will be sent.";
        }
        Address.TextChanged += (_, _) =>
        {
            Saved.IsChecked = false;
            Secret.Clear();
            InvalidateResult();
        };
        Saved.Checked += (_, _) => { Secret.Clear(); Secret.IsEnabled = false; InvalidateResult(); };
        Saved.Unchecked += (_, _) => { Secret.IsEnabled = true; InvalidateResult(); };
        Secret.PasswordChanged += (_, _) => InvalidateResult();
        Model.TextChanged += (_, _) => InvalidateResult();
        Target.SelectionChanged += (_, _) => InvalidateResult();
        Input.TextChanged += (_, _) => InvalidateResult();
        Closed += (_, _) => { closed = true; current?.Cancel(); Secret.Clear(); };
    }

    private void InvalidateResult()
    {
        Result.Clear();
        Copy.IsEnabled = false;
        Status.Text = "Check the service and content before sending.";
    }

    private async void StoreClick(object sender, RoutedEventArgs e) => await Execute("Store");
    private async void ForgetClick(object sender, RoutedEventArgs e) => await Execute("Forget");
    private async void SendClick(object sender, RoutedEventArgs e) => await Execute("Send");
    private void CancelClick(object sender, RoutedEventArgs e) => current?.Cancel();

    private async Task Execute(string action)
    {
        if (closed || current != null) return;
        using var cts = new CancellationTokenSource();
        current = cts;
        var token = cts.Token;
        try
        {
            var endpoint = new RemoteEndpoint(Address.Text.Trim());
            bool saved = Saved.IsChecked == true;
            string key = Secret.Password;
            string model = Model.Text.Trim(), text = Input.Text, target = (string)Target.SelectedItem;
            string prompt = action switch
            {
                "Store" => "Store or replace the key for this destination in Windows Credential Manager?",
                "Forget" => "Delete the saved key for this destination?",
                _ => $"Send the displayed {(image == null ? "text" : "PNG")} and {(saved ? "saved" : "entered")} key to this service? Cancelling cannot recall sent data."
            };
            if (MessageBox.Show(this, $"{prompt}\n\n{purpose}\n{endpoint.Chat.AbsoluteUri}", Title,
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes || closed) return;

            Options.IsEnabled = Send.IsEnabled = false;
            Input.IsReadOnly = true;
            InvalidateResult();
            Status.Text = "Working…";
            var vault = new WindowsSecret(purpose, endpoint.Chat);
            if (action != "Send")
            {
                await Task.Run(() =>
                {
                    if (action == "Forget") vault.Forget();
                    else { ModelClient.ValidateKey(key); vault.Store(key); }
                }, token);
                token.ThrowIfCancellationRequested();
                Secret.Clear();
                Saved.IsChecked = action == "Store";
                Status.Text = action == "Store" ? "Key stored." : "Saved key removed.";
                return;
            }
            Cancel.IsEnabled = true;
            var result = await Task.Run(async () =>
            {
                var png = image == null ? null : RemoteEndpoint.Png(image);
                token.ThrowIfCancellationRequested();
                return await ModelClient.Remote(endpoint, saved ? vault.Read() : key, model, text, target, png, token);
            }, token);
            token.ThrowIfCancellationRequested();
            Result.Text = result;
            Copy.IsEnabled = result.Length != 0;
            Status.Text = result.Length == 0 ? "No text found." : "Complete.";
        }
        catch (OperationCanceledException)
        {
            if (!closed) Status.Text = token.IsCancellationRequested ? "Cancelled." : "Request timed out.";
        }
        catch (ArgumentException)
        {
            Status.Text = "Check HTTPS base URL, key, model and input limits (32 KiB text or 16 MiB PNG).";
        }
        catch (Exception)
        {
            Status.Text = "Operation failed. Check the service, credential and response format.";
        }
        finally
        {
            current = null;
            Options.IsEnabled = Send.IsEnabled = true;
            Input.IsReadOnly = Cancel.IsEnabled = false;
        }
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(Result.Text); Status.Text = "Copied."; }
        catch (Exception) { Status.Text = "Clipboard unavailable."; }
    }
}
