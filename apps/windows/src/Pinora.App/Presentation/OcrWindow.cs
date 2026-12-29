using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal sealed class OcrWindow : Window
{
    private readonly Grid grid = new();
    private readonly TextBox text = new()
    {
        IsReadOnly = true, IsInactiveSelectionHighlightEnabled = true, TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12)
    };
    private readonly Button copy = new() { Content = Ui.CopyText, IsEnabled = false };
    private readonly Button translateButton = new() { Content = Ui.TranslateDialog, IsEnabled = false };
    internal readonly TextBlock CopyScope = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 6, 4, 2) };
    internal readonly Button LanguageSettings = new()
    {
        Content = Ui.Chinese ? "Windows 语言设置" : "Windows language settings",
        Visibility = Visibility.Collapsed
    };
    internal readonly Button StopRequest = new() { Content = Ui.CancelRequest, Visibility = Visibility.Collapsed };
    private readonly Button retry = new() { IsEnabled = false };
    private readonly ComboBox languages = new() { Width = 138, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock status = new() { Text = Ui.RecognizingLocallyDialog, TextWrapping = TextWrapping.Wrap };
    private readonly BitmapSource source;
    private readonly bool scan;
    internal readonly WordPreview Preview;
    internal readonly ComboBox LayoutMode = new() { MinWidth = 106, IsEnabled = false };
    private readonly Button reset = new() { Content = Ui.Chinese ? "恢复全文" : "Show all", IsEnabled = false };
    private Recognition? result;
    internal string Output => request != null || Preview.IsMouseCaptured ? "" : TextCopy.Value(text);
    private CancellationTokenSource? request;
    private bool closed;
    // A synchronous decoder can outlive WaitAsync. Do not stack additional images behind it.
    private static int decoding;

    public OcrWindow(BitmapSource source, bool scan, Action<string> translate)
    {
        this.source = source;
        this.scan = scan;
        SetResourceReference(StyleProperty, "Dialog");
        DialogLayout.Track(this);
        Title = scan ? Ui.PinoraOfflineBarcodeScan : Ui.PinoraWindowsOCR;
        Width = 760;
        Height = scan ? 360 : 640;
        MinWidth = 360;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var bar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var close = new Button { Content = Ui.Close, IsCancel = true };
        retry.Content = scan ? Ui.ScanAgain : Ui.Recognize;
        languages.Items.Add(Ui.UserLanguages);
        languages.SelectedIndex = 0;
        if (!scan)
        {
            AutomationProperties.SetName(languages, Ui.WindowsOCRLanguage);
            bar.Children.Add(languages);
            bar.Children.Add(LanguageSettings);
            LanguageSettings.Click += (_, _) => OpenLanguageSettings();
            var remote = new Button { Content = Ui.Chinese ? "远程识别整图…" : "Remote OCR · Full image…", Margin = new Thickness(4), Padding = new Thickness(8, 5, 8, 5) };
            remote.Click += (_, _) => new RemoteWindow(source, "") { Owner = this }.ShowDialog();
            remote.ToolTip = Ui.Chinese ? "远程 OCR 使用整张原图，需另行确认" : "Remote OCR uses the entire image and requires confirmation";
            bar.Children.Add(remote);
        }
        translateButton.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(Output))
                translate(Output);
        };
        text.SelectionChanged += (_, _) => UpdateActions();
        foreach (Button button in new[] { retry, StopRequest, translateButton, copy, close })
        {
            button.Margin = new Thickness(4);
            button.Padding = new Thickness(12, 5, 12, 5);
            bar.Children.Add(button);
        }
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(CopyScope, Dock.Bottom);
        AutomationProperties.SetLiveSetting(CopyScope, AutomationLiveSetting.Polite);
        DockPanel.SetDock(status, Dock.Top);
        status.Margin = new Thickness(0, 0, 0, 8);
        Preview = new WordPreview(source) { Width = source.PixelWidth, Height = source.PixelHeight };
        Preview.GotMouseCapture += (_, _) => UpdateActions();
        Preview.LostMouseCapture += (_, _) => UpdateActions();
        var view = new Viewbox { Child = Preview, Stretch = Stretch.Uniform };
        if (!scan)
        {
            var scroll = new ScrollViewer { Content = view, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var zoom = new CheckBox { Content = Ui.Chinese ? "原图大小" : "Actual size", Margin = new Thickness(8),
                VerticalAlignment = VerticalAlignment.Center };
            zoom.Checked += (_, _) =>
            {
                view.Stretch = Stretch.None;
                scroll.HorizontalScrollBarVisibility = scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            };
            zoom.Unchecked += (_, _) =>
            {
                view.Stretch = Stretch.Uniform;
                scroll.HorizontalScrollBarVisibility = scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            };
            LayoutMode.Items.Add(Ui.Chinese ? "原始分行" : "Original lines");
            LayoutMode.Items.Add(Ui.Chinese ? "合并段落" : "Join lines");
            LayoutMode.Items.Add(Ui.Chinese ? "按位置分列" : "Spatial columns");
            LayoutMode.SelectedIndex = 0;
            AutomationProperties.SetName(LayoutMode, Ui.Chinese ? "文字排版" : "Text layout");
            LayoutMode.SelectionChanged += (_, _) => RenderText();
            Preview.SelectionChanged += RenderText;
            reset.Click += (_, _) => { if (reset.IsEnabled) Preview.Select(null); };
            var modes = new WrapPanel { Margin = new Thickness(0, 6, 0, 6), Children = { LayoutMode, zoom, reset } };
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.Children.Add(scroll);
            Grid.SetRow(modes, 1);
            grid.Children.Add(modes);
            Grid.SetRow(text, 2);
        }
        PreviewKeyDown += (_, e) =>
        {
            if (LayoutMode.IsDropDownOpen || languages.IsDropDownOpen) return;
            if (e.Key == Key.Escape && (e.IsRepeat || request != null && result != null))
            {
                if (!e.IsRepeat) request?.Cancel();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && (Preview.Selection != null || Preview.IsMouseCaptured))
            {
                Preview.Select(null);
                e.Handled = true;
            }
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                if (!e.IsRepeat) CopyOutput();
            }
        };
        grid.Children.Add(text);
        Content = new DockPanel { Margin = new Thickness(12), Children = { bar, CopyScope, status, grid } };
        UpdateActions();
        copy.Click += (_, _) => CopyOutput();
        StopRequest.Click += (_, _) => request?.Cancel();
        retry.Click += async (_, _) => await Recognize();
        Closed += (_, _) =>
        {
            closed = true;
            request?.Cancel();
        };
        Loaded += async (_, _) =>
        {
            if (!scan)
                LoadLanguages();
            await Recognize();
        };
    }

    private void UpdateActions()
    {
        var output = Output;
        bool selected = text.SelectionLength > 0;
        bool available = !string.IsNullOrWhiteSpace(output);
        translateButton.IsEnabled = copy.IsEnabled = available;
        copy.Content = selected ? (Ui.Chinese ? "复制选中" : "Copy selection") : Ui.CopyText;
        var scope = selected ? (Ui.Chinese ? "选中文字" : "Text selection")
            : scan ? (Ui.Chinese ? "全部扫码结果" : "All scan results")
            : Preview.Selection.HasValue ? (Ui.Chinese ? "选中词框" : "Selected word boxes")
            : Ui.Chinese ? "全文" : "Full text";
        int count = available ? new StringInfo(output).LengthInTextElements : 0;
        CopyScope.Text = request != null ? "" : Preview.IsMouseCaptured
            ? Ui.Chinese ? "松开鼠标确定复制范围" : "Release to select text for copying"
            : Ui.Chinese ? $"复制与翻译 · {scope} · {count} 个字符"
            : $"Copy and translate · {scope} · {count} {(count == 1 ? "character" : "characters")}";
        AutomationProperties.SetHelpText(copy, CopyScope.Text);
        AutomationProperties.SetHelpText(translateButton, CopyScope.Text);
    }

    internal void ShowMissingLanguage()
    {
        LanguageSettings.Visibility = Visibility.Visible;
        status.Text = Ui.Chinese
            ? "请选择已安装的识别语言，或到 Windows 设置 → 时间和语言 → 语言和区域安装识别语言，再重试。"
            : "Choose an installed OCR language or install one in Windows Settings → Time & language → Language & region, then retry.";
    }

    private void OpenLanguageSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true })?.Dispose(); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowMissingLanguage();
        }
    }

    private void CopyOutput()
    {
        if (!copy.IsEnabled) return;
        try
        {
            Clipboard.SetText(Output);
            status.Text = Ui.Copied;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            status.Text = Ui.ClipboardUnavailableTryAgain;
        }
    }

    internal void ShowResult(Recognition recognition)
    {
        result = recognition;
        LanguageSettings.Visibility = Visibility.Collapsed;
        if (scan)
        {
            text.Text = recognition.Text;
            text.Select(0, 0);
            UpdateActions();
            status.Text = string.IsNullOrWhiteSpace(recognition.Text) ? Ui.NoCodeFound : Ui.ScannedLocallyCheckTheTextBefore;
            return;
        }
        LayoutMode.IsEnabled = recognition.Words.Count > 0;
        if (recognition.Words.Count == 0)
            LayoutMode.SelectedIndex = 0;
        Preview.SetWords(recognition.Words);
    }

    private void RenderText()
    {
        if (result == null) return;
        var area = Preview.Selection;
        reset.IsEnabled = area.HasValue;
        var layout = (RecognitionLayout)LayoutMode.SelectedIndex;
        text.TextWrapping = layout == RecognitionLayout.Columns ? TextWrapping.NoWrap : TextWrapping.Wrap;
        text.HorizontalScrollBarVisibility = layout == RecognitionLayout.Columns
            ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        text.Text = RecognitionText.Format(result, area, layout);
        text.Select(0, 0);
        text.ScrollToHome();
        UpdateActions();
        int count = area.HasValue ? result.Words.Count(w => RecognitionText.Includes(area.Value, w.Bounds)) : result.Words.Count;
        status.Text = area.HasValue
            ? (Ui.Chinese ? $"已选 {count} 个词框 · Esc 恢复全文" : $"{count} selected · Esc to show all")
            : string.IsNullOrEmpty(text.Text) ? Ui.NoTextFound
            : (Ui.Chinese ? $"{result.Language} · {count} 个词框 · 单击或拖框选词，Ctrl+C 复制" :
                $"{result.Language} · {count} boxes · Click or drag to select, Ctrl+C to copy");
    }

    private async void LoadLanguages()
    {
        try
        {
            var tags = await Task.Run(LocalOcr.Languages);
            if (!closed)
                foreach (string tag in tags)
                    if (!languages.Items.Contains(tag)) languages.Items.Add(tag);
        }
        catch (Exception)
        {
            // The default recognition attempt reports unavailable Windows components.
        }
    }

    internal async Task Recognize(Func<CancellationToken, Task<Recognition>>? read = null)
    {
        if (closed || request != null)
            return;
        if (!Recognition.Fits(source.PixelWidth, source.PixelHeight))
        {
            status.Text = Ui.SelectASmallerImageUpTo;
            return;
        }
        if (LanguageSettings.Visibility == Visibility.Visible)
        {
            LanguageSettings.Visibility = Visibility.Collapsed;
            if (read == null) LoadLanguages();
        }
        using var lifetime = new CancellationTokenSource();
        request = lifetime;
        StopRequest.Visibility = Visibility.Visible;
        retry.IsEnabled = languages.IsEnabled = grid.IsEnabled = false;
        UpdateActions();
        status.Text = scan ? Ui.ScanningLocallyDialog : Ui.RecognizingLocallyDialog;
        string? tag = languages.SelectedIndex > 0 ? (string)languages.SelectedItem : null;
        try
        {
            var next = await RunWithTimeout(read ?? (token => Decode(source, scan, tag, token)), lifetime.Token,
                TimeSpan.FromSeconds(15));
            lifetime.Token.ThrowIfCancellationRequested();
            if (!closed) ShowResult(next);
            return;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            if (!closed) status.Text = Ui.Cancelled;
        }
        catch (TimeoutException)
        {
            if (!closed)
                status.Text = Ui.RecognitionTimedOutTryASmaller;
        }
        catch (MissingOcrLanguageException)
        {
            if (!closed) ShowMissingLanguage();
        }
        catch (InvalidDataException)
        {
            if (!closed)
                status.Text = Ui.TooManyResultsSelectASmaller;
        }
        catch (Exception)
        {
            if (!closed)
                status.Text = scan ? Ui.ScannerBusyOrUnavailableRetryWith
                    : Ui.WindowsOCRUnavailableCheckInstalledOCR;
        }
        finally
        {
            request = null;
            StopRequest.Visibility = Visibility.Collapsed;
            if (!closed)
            {
                retry.IsEnabled = languages.IsEnabled = grid.IsEnabled = true;
                UpdateActions();
            }
        }
        if (closed || result == null) return;
        status.Text += Ui.Chinese ? " 仍显示上次结果" : " Showing the previous result";
        if (!string.IsNullOrWhiteSpace(result.Language)) status.Text += $" · {result.Language}";
    }

    internal static async Task<Recognition> Decode(BitmapSource bitmap, bool scan, string? language, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Recognition.Fits(bitmap.PixelWidth, bitmap.PixelHeight))
            throw new ArgumentException(Ui.InvalidImageDimensions, nameof(bitmap));
        if (scan && Interlocked.CompareExchange(ref decoding, 1, 0) != 0)
            throw new InvalidOperationException(Ui.APreviousScanIsStillFinishing);
        try
        {
            var pixels = FrameBitmap.WhitePixels(bitmap, token);
            token.ThrowIfCancellationRequested();
            return scan ? OfflineCodes.Scan(pixels, bitmap.PixelWidth, bitmap.PixelHeight, token) :
                await LocalOcr.ReadAsync(pixels, bitmap.PixelWidth, bitmap.PixelHeight, language, token).ConfigureAwait(false);
        }
        finally
        {
            if (scan)
                Interlocked.Exchange(ref decoding, 0);
        }
    }

    internal static async Task<T> RunWithTimeout<T>(Func<CancellationToken, Task<T>> recognize,
        CancellationToken lifetime, TimeSpan timeout)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        request.CancelAfter(timeout);
        try
        {
            var token = request.Token;
            T result = await Task.Run(() => recognize(token), token).WaitAsync(token);
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested && request.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }
}
