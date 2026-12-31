using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class RemoteTranslationInputTests
{
    private static readonly string Boundary = " " + new string('中', 10922) + " ";

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public Task InvalidTextBlocksEvenForcedSendBeforeAddressValidation(string language) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var slots = new LoadSlots();
        var window = new RemoteWindow(null, "", 5, slots);
        try
        {
            window.Show();
            string empty = Ui.Chinese ? "请输入要翻译的文字" : "Enter text to translate";
            CheckBlocked("", 0, empty);
            window.Input.Text = "\t\u3000";
            CheckBlocked("\t\u3000", 4, empty);
            string longBlank = new(' ', 32769);
            window.Input.Text = longBlank;
            CheckBlocked(longBlank, 32769, empty);
            window.Input.Text = Boundary + "x";
            CheckBlocked(Boundary + "x", 32769, Ui.Chinese ? "分段翻译" : "translate it in parts");

            window.Input.Text = Boundary;
            Assert.True(window.Send.IsEnabled);
            window.Input.Select(1, 2);
            Assert.Equal(Boundary, window.Input.Text);
            Assert.Equal(5, window.Target.SelectedIndex);
            Assert.Contains("32768 / 32768", window.Notice.Text);
            Assert.Contains(Ui.Chinese ? "发送全部文字" : "All text", window.Notice.Text);
            Assert.Contains(Ui.Chinese ? "不发送图片" : "No image is sent", window.Notice.Text);
            Assert.Equal(window.Notice.Text, AutomationProperties.GetHelpText(window.Input));
            Assert.Empty(slots.Reads);
            Assert.Empty(slots.Writes);

            void CheckBlocked(string source, int bytes, string correction)
            {
                Assert.Equal(source, window.Input.Text);
                Assert.False(window.Send.IsEnabled);
                Assert.True(window.SampleButton.IsEnabled && window.Credentials.IsEnabled);
                Assert.Contains($"{bytes} / 32768", window.Notice.Text);
                Assert.Contains(correction, window.Notice.Text);
                // The blank address would change the status if Execute reached the endpoint.
                string before = window.Status.Text;
                window.Send.IsEnabled = true;
                window.Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(window.Send.IsEnabled);
                Assert.Equal(before, window.Status.Text);
            }
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task CredentialActionsStillValidateTheEndpointWithoutSourceText() => StaThread.Run(() =>
    {
        var window = new RemoteWindow(null, "", slots: new LoadSlots());
        try
        {
            var panel = (StackPanel)window.Credentials.Content;
            var buttons = panel.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().ToArray();
            Assert.Equal(2, buttons.Length);
            foreach (var button in buttons)
            {
                window.Status.Text = "";
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(Ui.CheckHTTPSBaseURLKeyModel, window.Status.Text);
                Assert.False(window.Send.IsEnabled);
            }
        }
        finally { window.Close(); }
    });

    private sealed class Transport(bool pause = false) : HttpMessageHandler
    {
        internal readonly TaskCompletionSource<string> Source = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Source.SetResult(body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
            if (pause) await Resume.Task.WaitAsync(token);
            return new HttpResponseMessage
            {
                Content = new StringContent("""{"choices":[{"finish_reason":"stop","message":{"content":"ok"}}]}""")
            };
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothTransportsValidateTheSameUtf8LimitWithoutTrimming(bool local)
    {
        using var transport = new Transport();
        Task<string> Translate(string source) => local
            ? ModelClient.Translate(11434, "model", source, "French", default, transport)
            : ModelClient.Remote(new RemoteEndpoint("https://example.invalid/v1"), "synthetic", "model", source,
                "French", null, default, transport);
        foreach (string invalid in new[] { "", "\u3000", Boundary + "x" })
            await Assert.ThrowsAsync<ArgumentException>(() => Translate(invalid));
        Assert.False(transport.Source.Task.IsCompleted);
        Assert.Equal("ok", await Translate(Boundary));
        Assert.Equal(Boundary, await transport.Source.Task);
    }

    [Theory]
    [InlineData("complete")]
    [InlineData("cancel")]
    [InlineData("correct")]
    [InlineData("invalidate")]
    public Task SampleRestoresSendForTheCurrentInputOnly(string action) => StaThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var window = new RemoteWindow(null, action == "invalidate" ? "valid" : Boundary + "x", slots: new LoadSlots());
        using var transport = new Transport(pause: true);
        try
        {
            window.Address.Text = "https://example.invalid/v1";
            window.Secret.Password = "synthetic-key";
            window.Model.Text = "model";
            var run = window.SimulateTest(transport, () => new RemoteProxy(), _ => true);
            StaThread.Until(() => transport.Source.Task.IsCompleted || run.IsCompleted);
            Assert.False(run.IsCompleted);
            Assert.Equal(TranslationSample.Text, transport.Source.Task.GetAwaiter().GetResult());
            if (action == "correct") window.Input.Text = "译";
            if (action == "invalidate") window.Input.Text = " ";
            Assert.Contains(Ui.Chinese ? "固定翻译样例" : "fixed translation sample", window.Notice.Text);
            Assert.False(window.Send.IsEnabled);
            Assert.True(window.Input.IsReadOnly && window.Cancel.IsEnabled);
            if (action == "cancel") window.Cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else transport.Resume.SetResult();
            StaThread.Until(() => run.IsCompleted);
            Assert.True(run.IsCompletedSuccessfully);
            Assert.False(window.Input.IsReadOnly || window.Cancel.IsEnabled);
            Assert.True(window.SampleButton.IsEnabled);
            Assert.Equal(action == "correct", window.Send.IsEnabled);
            int bytes = action switch { "correct" => 3, "invalidate" => 1, _ => 32769 };
            Assert.Contains($"{bytes} / 32768", window.Notice.Text);
            if (action == "cancel") Assert.Contains(Ui.Cancelled, window.Status.Text);
        }
        finally
        {
            transport.Resume.TrySetCanceled();
            window.Close();
        }
    });
}
