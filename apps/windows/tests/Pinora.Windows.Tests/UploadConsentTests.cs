using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class UploadConsentTests
{
    private sealed class Attachment : HttpMessageHandler
    {
        internal int Requests;
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Requests);
            if (request.Method == HttpMethod.Post)
            {
                var response = new HttpResponseMessage(HttpStatusCode.SeeOther);
                response.Headers.Location = new("/upload/private-receipt", UriKind.Relative);
                return response;
            }
            Started.TrySetResult();
            // A response already in flight may still arrive after the user has closed the window.
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(5));
            return new HttpResponseMessage { Content = new ByteArrayContent([137, 80, 78, 71, 13, 10, 26, 10]) };
        }
    }

    [Theory]
    [InlineData("decline")]
    [InlineData("escape-before-review")]
    [InlineData("route-changed")]
    [InlineData("saved")]
    [InlineData("loading-profile")]
    [InlineData("close")]
    public Task RequiresApprovalForTheCurrentRouteAndIgnoresLateSuccess(string outcome) => StaThread.Run(() =>
    {
        var copies = new List<string>();
        using var resume = new ManualResetEventSlim();
        using var handler = new Attachment();
        var window = new UploadWindow(new Whiteboard(32, 24, false).Create(), new LoadSlots())
        {
            WriteClipboard = copies.Add
        };
        try
        {
            window.Show();
            window.Address.Text = "https://example.invalid/";
            window.AutoCopy.IsChecked = true;
            window.Saved.IsChecked = outcome == "saved";
            window.IsEnabled = outcome != "loading-profile";
            int reads = 0, before = -1;
            string review = "";
            RemoteProxy Read()
            {
                int step = Interlocked.Increment(ref reads);
                if (outcome == "escape-before-review" && !resume.Wait(TimeSpan.FromSeconds(5)))
                    throw new TimeoutException();
                return step == 2 && outcome == "route-changed" ? new(ProxyMode.System) : new();
            }
            var run = window.Dispatcher.InvokeAsync<Task>(() => window.SimulateSend(handler, Read, message =>
            {
                review = message;
                before = Volatile.Read(ref handler.Requests);
                return outcome != "decline";
            })).Task.Unwrap();
            if (outcome == "escape-before-review")
            {
                StaThread.Until(() => Volatile.Read(ref reads) > 0);
                Assert.True(window.Cancel.IsEnabled);
                Assert.False(window.AutoCopy.IsEnabled);
                Assert.False(window.Send.IsEnabled);
                var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Escape)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                window.RaiseEvent(escape);
                Assert.True(escape.Handled);
                resume.Set();
            }
            StaThread.Until(() => handler.Started.Task.IsCompleted || run.IsCompleted);
            if (outcome == "loading-profile")
            {
                Assert.Empty(review);
                Assert.False(window.IsEnabled);
            }
            else if (outcome is "saved" or "escape-before-review")
            {
                Assert.Empty(review);
                Assert.True(window.Options.IsEnabled && window.Send.IsEnabled && window.AutoCopy.IsEnabled);
            }
            else
            {
                Assert.Equal(0, before);
                Assert.Contains("https://example.invalid/upload", review);
                Assert.Contains("32 × 24", review);
                Assert.Contains(Ui.NTheVerifiedURLWillBeCopied, review);
            }
            if (outcome == "close")
            {
                Assert.False(run.IsCompleted);
                window.Close();
                handler.Release.TrySetResult();
            }
            StaThread.Until(() => run.IsCompleted);
            Assert.True(run.IsCompletedSuccessfully);
            Assert.Equal(outcome == "close" ? 2 : 0, handler.Requests);
            Assert.Equal(outcome switch
            {
                "saved" or "loading-profile" => 0,
                "decline" or "escape-before-review" => 1,
                _ => 2
            }, reads);
            Assert.Empty(copies);
            Assert.Empty(window.Link.Text);
            Assert.False(window.Copy.IsEnabled);
            Assert.False(window.Markdown.IsEnabled);
            Assert.DoesNotContain("private-receipt", window.Status.Text);
            Assert.Equal(outcome != "close", window.IsVisible);
        }
        finally
        {
            resume.Set();
            handler.Release.TrySetResult();
            if (window.IsVisible) window.Close();
        }
    });
}
