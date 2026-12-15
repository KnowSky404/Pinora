using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class ReplayServiceTests
{
    [Fact]
    public Task ReplayUsesOriginalPixelsAndResetsCropWhenNavigating() => StaThread.Run(() =>
    {
        var first = new Whiteboard(60, 40, true).Create();
        var other = new Whiteboard(120, 80, false).Create();
        var viewer = new HistoryReplay([new(first, DateTime.Now), new(other, DateTime.Now)]);
        try
        {
            viewer.Show();
            Assert.Same(first, HistoryReplay.Crop(first, viewer.Area));
            viewer.Select(new(20, 14), new(9, 4));
            Assert.Equal(new PixelRect(9, 4, 12, 11), viewer.Area);
            var crop = HistoryReplay.Crop(viewer.SourceImage, viewer.Area);
            Assert.Equal(12, crop.PixelWidth);
            Assert.Equal(11, crop.PixelHeight);
            var pixel = new byte[4];
            crop.CopyPixels(new Int32Rect(0,0,1,1), pixel, 4, 0);
            Assert.Equal(0, pixel[3]);
            viewer.Move(1);
            viewer.Move(1);
            Assert.Same(other, viewer.SourceImage);
            Assert.Equal(new PixelRect(0, 0, 120, 80), viewer.Area);
            viewer.Move(-1);
            Assert.Same(first, viewer.SourceImage);
            Assert.Equal(60, viewer.Area.Width);
            Assert.Null(viewer.Choice);
        }
        finally { viewer.Close(); }
    });

    [Fact]
    public Task ReturnToOverlayThenChooseOlderImageWithoutReplacingFrozenDesktop() => StaThread.Run(() =>
    {
        var work = NativeDesktop.EnumerateMonitors()[0].WorkArea;
        var bounds = new PixelRect(work.X, work.Y, 560, 360);
        var frame = new CapturedFrame(bounds, new byte[CapturedFrame.ByteCount(bounds)]);
        var first = new Whiteboard(48, 60, true).Create();
        var second = new Whiteboard(80, 32, false).Create();
        using var session = new SelectionSession([frame], [FrameBitmap.Create(frame)],
            cursorPosition: () => new(work.X + 10, work.Y + 10),
            imagesToReplay: [new(first, DateTime.Now), new(second, DateTime.Now)]);
        var result = session.Interact(Stopwatch.GetTimestamp());
        Assert.True(session.Resize(bounds));
        var dispatcher = Dispatcher.CurrentDispatcher;
        static void KeyPress(HistoryReplay dialog, Key key) =>
            dialog.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(dialog)!, 0, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        void Browse(Key action)
        {
            var scheduled = dispatcher.InvokeAsync(() =>
            {
                var viewer = PresentationSource.CurrentSources.Cast<PresentationSource>()
                    .Where(s => s.Dispatcher == dispatcher).Select(s => s.RootVisual).OfType<HistoryReplay>().Single();
                try
                {
                    KeyPress(viewer, Key.PageUp);
                    KeyPress(viewer, action);
                }
                finally { if (viewer.IsVisible) viewer.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            session.Browse();
            Assert.True(scheduled.Task.IsCompletedSuccessfully);
        }
        Browse(Key.Escape);
        Assert.False(result.IsCompleted);
        Assert.Null(session.HistoryImage);
        Browse(Key.C);
        Assert.True(result.IsCompletedSuccessfully);
        Assert.Same(second, session.HistoryImage);
        Assert.Same(frame, Assert.Single(session.Frames));
        Assert.Equal(new PixelRect(0, 0, 80, 32), result.GetAwaiter().GetResult()!.Value.Bounds);
    });

    [Fact]
    public void ProfileRoundTripsArePurposeBoundAndRejectUnknownFields()
    {
        ServiceProfile[] profiles = [
            new(ServiceKind.LocalTranslation, Model: "模型", Port: 11434, Target: 2),
            new(ServiceKind.RemoteTranslation, "https://example.invalid/v1", "text", Target: 4),
            new(ServiceKind.RemoteOcr, "https://example.invalid/v1", "vision"),
            new(ServiceKind.MicroBin, "https://example.invalid/sub", User: "admin", AutoCopy: true)
        ];
        foreach (var profile in profiles)
        {
            string json = profile.Encode(profile.Kind);
            Assert.Equal(profile, ServiceProfile.Decode(profile.Kind, json));
            Assert.Throws<ArgumentException>(() => ServiceProfile.Decode((ServiceKind)(((int)profile.Kind+1)%4), json));
            Assert.Throws<JsonException>(() => ServiceProfile.Decode(profile.Kind, json.Insert(1, "\"Password\":\"synthetic\",")));
        }
        Assert.Throws<ArgumentException>(() => (profiles[0] with { Port = 0 }).Encode(profiles[0].Kind));
        Assert.Throws<ArgumentException>(() => (profiles[1] with { Address = "http://example.invalid" }).Encode(profiles[1].Kind));
        Assert.Throws<ArgumentException>(() => (profiles[2] with { Model = "" }).Encode(profiles[2].Kind));
        Assert.Throws<ArgumentException>(() => (profiles[3] with { User = "a:b" }).Encode(profiles[3].Kind));
    }

    private sealed class SampleHandler(OcrSample sample) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var bytes = await request.Content!.ReadAsByteArrayAsync(token);
            using var doc = JsonDocument.Parse(bytes);
            var url = doc.RootElement.GetProperty("messages")[1].GetProperty("content")[1]
                .GetProperty("image_url").GetProperty("url").GetString()!;
            Assert.StartsWith("data:image/png;base64,", url);
            Assert.Equal(RemoteEndpoint.Png(sample.Image), Convert.FromBase64String(url.Split(',')[1]));
            Assert.DoesNotContain(sample.Code, doc.RootElement.ToString());
            return new HttpResponseMessage { Content = new StringContent(JsonSerializer.Serialize(new
            {
                choices = new[] { new { finish_reason = "stop", message = new { content = sample.Code } } }
            })) };
        }
    }

    [Fact]
    public async Task ModelCheckSendsGeneratedPngWithoutTranscriptionInPrompt()
    {
        OcrSample? created = null;
        await StaThread.Run(() => created = OcrSample.Create());
        var sample = created!;
        Assert.True(sample.Image.IsFrozen);
        var endpoint = new RemoteEndpoint("https://example.invalid/v1");
        var result = await sample.Test(endpoint, "synthetic", "vision", default, new SampleHandler(sample));
        Assert.True(sample.Matches(result));
        Assert.False(sample.Matches("different"));
        Assert.False(sample.Matches(""));
        Assert.Throws<OperationCanceledException>(() =>
        {
            _ = sample.Test(endpoint, "synthetic", "vision", new(true), new SampleHandler(sample));
        });
    }
}
