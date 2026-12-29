using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class UploadReceiptTests
{
    private const string Site = "https://example.invalid/";
    private const string Link = Site + "file/synthetic";

    private sealed class Transport(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            send(request, token);
    }

    [Theory]
    [InlineData("escape")]
    [InlineData("failed-check")]
    [InlineData("lost-receipt")]
    public Task OnlyAReceiptCanBeRecheckedAndCopyRequiresCurrentConsent(string failure) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var writes = new List<string>();
        var reviews = new List<string>();
        var calls = new List<string>();
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var image = new Whiteboard(32, 24, false).Create();
        var window = new UploadWindow(image, new RemoteSettingsDraftTests.MemorySlots()) { WriteClipboard = writes.Add };

        async Task<HttpResponseMessage> Respond(HttpRequestMessage request, CancellationToken token)
        {
            calls.Add($"{request.Method} {request.RequestUri}");
            if (request.Method == HttpMethod.Post)
            {
                if (failure == "lost-receipt") throw new HttpRequestException();
                var response = new HttpResponseMessage(HttpStatusCode.SeeOther);
                response.Headers.Location = new Uri(Site + "upload/synthetic");
                return response;
            }
            if (checking.TrySetResult())
            {
                if (failure == "escape") await Task.Delay(Timeout.Infinite, token);
                return new(HttpStatusCode.ServiceUnavailable);
            }
            return new() { Content = new ByteArrayContent([137, 80, 78, 71, 13, 10, 26, 10]) };
        }

        Task Send() => window.SimulateSend(new Transport(Respond), () => new(), review =>
        {
            reviews.Add(review);
            return true;
        });

        try
        {
            window.Address.Text = Site;
            window.AutoCopy.IsChecked = true;
            window.Credentials.IsExpanded = failure == "failed-check";
            window.Show();
            var first = Send();
            if (failure == "escape")
            {
                StaThread.Until(() => checking.Task.IsCompleted);
                Assert.False(window.AutoCopy.IsEnabled);
                Assert.False(window.Send.IsEnabled);
                var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Escape)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                window.RaiseEvent(escape);
                Assert.True(escape.Handled);
            }
            Wait(first);
            Assert.True(window.IsVisible);
            Assert.Empty(writes);
            Assert.Empty(window.Link.Text);
            Assert.False(window.Copy.IsEnabled);
            Assert.Contains(Ui.NTheVerifiedURLWillBeCopied, Assert.Single(reviews));

            if (failure == "lost-receipt")
            {
                Assert.False(window.Send.IsEnabled);
                Assert.False(window.AutoCopy.IsEnabled);
                Wait(Send());
                Assert.Single(reviews);
                Assert.Equal($"POST {Site}upload", Assert.Single(calls));
                Assert.Empty(writes);
                return;
            }

            Assert.Equal([$"POST {Site}upload", $"GET {Link}"], calls);
            Assert.True(window.Send.IsEnabled);
            Assert.Equal(Ui.CheckAttachmentDialog, window.Send.Content);
            Assert.False(window.Options.IsEnabled);
            Assert.False(window.Address.IsEnabled);
            Assert.False(window.Credentials.IsEnabled);
            if (!window.Credentials.IsExpanded)
            {
                // A collapsed Expander may not yet have attached the controls to its visual tree.
                Assert.False(window.User.IsVisible);
                window.Credentials.IsExpanded = true;
                window.UpdateLayout();
            }
            Assert.True(window.User.IsVisible);
            Assert.False(window.User.IsEnabled);
            Assert.False(window.Secret.IsEnabled);
            Assert.False(window.Saved.IsEnabled);
            Assert.True(window.AutoCopy.IsEnabled);
            Assert.True(window.AutoCopy.IsChecked);
            bool automatic = failure == "failed-check";
            if (!automatic) window.AutoCopy.IsChecked = false;
            Wait(Send());
            Assert.Equal([$"POST {Site}upload", $"GET {Link}", $"GET {Link}"], calls);
            Assert.Equal(2, reviews.Count);
            Assert.DoesNotContain("synthetic", reviews[1]);
            Assert.Equal(automatic, reviews[1].Contains(Ui.NTheVerifiedURLWillBeCopied));
            Assert.Equal(Link, window.Link.Text);
            Assert.False(window.AutoCopy.IsEnabled);
            Assert.False(window.Send.IsEnabled);
            Assert.True(window.Copy.IsEnabled);
            if (automatic) Assert.Equal(Link, Assert.Single(writes));
            else
            {
                Assert.Empty(writes);
                Assert.True(window.Markdown.IsEnabled);
                window.Copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.Markdown.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Collection(writes, url => Assert.Equal(Link, url), markdown => Assert.Contains($"(<{Link}>)", markdown));
            }
        }
        finally { window.Close(); }
    });

    private static void Wait(Task task)
    {
        StaThread.Until(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }
}
