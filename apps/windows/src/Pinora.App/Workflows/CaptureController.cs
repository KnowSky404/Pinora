using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Workflows;

internal sealed class CaptureController(PinWindows pins, Action<string, Exception> reportError, Action<string>? notice = null,
    Func<PreferencesWindow?>? settingsWindow = null, AutoHistory? cache = null)
{
    private CancellationTokenSource? current;
    private SelectionSession? session;
    private ScrollCapture? scrolling;
    private readonly TranslationOptions translation = new();
    private readonly SelectionMemory memory = new();
    private readonly RegionHistory history = new();
    private readonly AutoHistory automatic = cache ?? new();
    internal RecentImages Recent { get; } = new();
    private bool stopping;
    private readonly Stack<Window> dialogs = new();
    public CapturePreferences Preferences { get; set; } = new();
    internal Func<Dictionary<string, AnnotationPreset>, Task>? StylesChanged { get; set; }
    private Task? cacheWrite;
    private bool exiting;
    private bool browsingHistory;
    public bool IsBusy => current != null || exiting;

    private async Task SaveHistory()
    {
        var entries = Recent.Entries.ToArray();
        int limit = Recent.Limit;
        try
        {
            await Task.Run(() => automatic.Save(entries, limit, CancellationToken.None));
        }
        catch (Exception)
        {
            if (!stopping && !exiting) notice?.Invoke(Ui.CacheUnsaved);
        }
    }

    // Serialize normal tray exit with cache writes. Never save after Stop clears the list.
    internal async Task<bool> PrepareExit(Func<bool> discard)
    {
        if (exiting) return false;
        if (browsingHistory || (current != null && cacheWrite == null && automatic.PendingSave))
        {
            notice?.Invoke(Ui.Chinese ? "请先结束当前操作，再退出以同步最近图片。" :
                "Finish the current operation before exiting to sync recent images.");
            return false;
        }
        exiting = true;
        try
        {
            if (cacheWrite != null) await cacheWrite;
            if (automatic.PendingSave) await SaveHistory();
            return !automatic.PendingSave || discard();
        }
        finally { exiting = false; }
    }

    internal void PauseScroll() => scrolling?.Pause();

    public void Start()
    {
        if (scrolling != null)
            scrolling.Pause();
        else
            StartSession();
    }

    public void StartGraphicsCapture() => StartSession(graphics: true);
    public void StartWhiteboard() => StartSession(whiteboard: true);
    public void Translate() => StartSession(translate: true);
    public void ShowRecent() => StartSession(recent: true);

    internal Func<SaveFileDialog, bool?> ShowSaveDialog { get; init; } = dialog => dialog.ShowDialog();
    internal string? LastQuickSave { get; private set; }

    internal void RevealQuickSave()
    {
        try
        {
            if (LastQuickSave is { } path && File.Exists(path))
            {
                using var process = Process.Start(new ProcessStartInfo(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                    $"/select,\"{path}\"") { UseShellExecute = false });
                if (process != null) return;
            }
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException)
        {
            CaptureMetrics.Log.OperationFailed(error.HResult);
        }
        notice?.Invoke(Ui.Chinese ? "无法定位上次快存的文件，请检查保存目录。" :
            "Cannot locate the last quick save. Check the save folder.");
    }

    internal void PinOutput(CaptureAction action, BitmapSource source)
    {
        if (IsBusy || stopping)
        {
            notice?.Invoke(Ui.Chinese ? "当前操作尚未完成，贴图已保留。请稍后重试。" :
                "Another operation is in progress. Your pin is unchanged. Try again shortly.");
            return;
        }
        StartSession(pin: source, operation: action);
    }

    private async void StartSession(bool whiteboard = false, bool recent = false, bool translate = false, bool graphics = false,
        BitmapSource? pin = null, CaptureAction operation = CaptureAction.Copy)
    {
        if (IsBusy || stopping)
            return;

        using CancellationTokenSource cancellation = new();
        current = cancellation;
        long before = Recent.Revision;
        int previousLimit = Recent.Limit;
        try
        {
            if (!automatic.Initialized && !translate)
            {
                try
                {
                    var stored = await Task.Run(() => automatic.Open(CancellationToken.None));
                    if (!stopping && stored != null)
                    {
                        Recent.Configure(true, automatic.Current!.Limit);
                        Recent.Restore(stored);
                    }
                }
                catch (Exception)
                {
                    if (!stopping) notice?.Invoke(Ui.AutoHistoryFailure);
                }
                cancellation.Token.ThrowIfCancellationRequested();
            }
            if (automatic.Enabled)
            {
                before = Recent.Revision;
                previousLimit = Recent.Limit;
            }
            if (pin != null)
            {
                bool completed = await Output(new Selection(new(0, 0, pin.PixelWidth, pin.PixelHeight), NativeDesktop.CursorPosition(), operation),
                    pin, cancellation.Token);
                if (completed && operation == CaptureAction.Save && !stopping)
                    notice?.Invoke(Ui.Chinese ? "贴图已保存。" : "Pin saved.");
                return;
            }
            if (translate)
            {
                ShowDialog(new TranslationWindow(translation, ""));
                return;
            }
            if (recent)
            {
                browsingHistory = true;
                var gallery = BrowseRecent();
                if (cancellation.IsCancellationRequested)
                    return;
                if (gallery.Batch is { } batch)
                {
                    pins.AddBatch(batch, NativeDesktop.CursorPosition());
                    foreach (var item in batch.Reverse())
                        Recent.Remember(item.Image, Ui.Pin);
                    return;
                }
                if (gallery.Choice is not { } choice)
                    return;
                var image = choice.Item.Image;
                var selection = new Selection(new(0, 0, image.PixelWidth, image.PixelHeight),
                    NativeDesktop.CursorPosition(), choice.Action);
                await Deliver(selection, image, cancellation.Token);
                return;
            }
            if (whiteboard)
            {
                var dialog = new WhiteboardWindow();
                ShowDialog(dialog);
                if (dialog.Choice is not { } choice || cancellation.IsCancellationRequested)
                    return;
                var bitmap = await Task.Run(choice.Create, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                var board = new Selection(new(0, 0, choice.Width, choice.Height), NativeDesktop.CursorPosition(), CaptureAction.Edit);
                await Output(board, bitmap, cancellation.Token);
                return;
            }
            var result = await Select(cancellation.Token, graphics);
            if (result != null && !cancellation.IsCancellationRequested)
            {
                var (selection, bitmap) = result.Value;
                await Deliver(selection, bitmap, cancellation.Token);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Display changes and application exit cancel the active capture.
        }
        catch (Exception error) when (error is Win32Exception or ExternalException or IOException or InvalidDataException
                                      or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            if (!stopping)
            {
                string message = error is InvalidOperationException or ArgumentOutOfRangeException
                    ? error.Message : Ui.PinoraCouldNotCompleteThisCapture;
                reportError(message, error);
            }
        }
        finally
        {
            try
            {
                if (!stopping && automatic.Enabled && Recent.Enabled &&
                    (automatic.PendingSave || previousLimit != Recent.Limit || before != Recent.Revision))
                {
                    cacheWrite = SaveHistory();
                    browsingHistory = false;
                    await cacheWrite;
                }
            }
            finally
            {
                cacheWrite = null;
                browsingHistory = false;
                current = null;
            }
        }
    }

    public void LayoutChanged()
    {
        memory.Clear();
        dialogs.TryPeek(out var top);
        if (scrolling?.PreserveReview(top as ScrollReview) == true) return;
        // Once cropped, an image can still be edited after moving or unplugging a display.
        if (top == null || scrolling != null)
            Cancel();
    }

    internal ScrollCapture BeginScrolling() => scrolling = new ScrollCapture(ShowDialog);

    public void Cancel()
    {
        current?.Cancel();
        session?.Cancel();
        // Close nested translation and OCR dialogs before returning to their gallery or editor.
        foreach (Window dialog in dialogs.ToArray())
            if (dialog.IsVisible)
                dialog.Close();
    }

    public void Stop()
    {
        stopping = true;
        memory.Clear();
        Recent.Configure(false, Recent.Limit);
        Cancel();
    }

    internal async Task<(long RequestedAt, nint Settings)> BeginDesktopCapture(CancellationToken cancellation, bool refresh = false)
    {
        if (!refresh && Preferences.DelaySeconds > 0)
            await Task.Delay(TimeSpan.FromSeconds(Preferences.DelaySeconds), cancellation);
        // Resolve after the countdown and again on F5. Selection still requires a visible HWND.
        var settings = settingsWindow?.Invoke() is { IsVisible: true, WindowState: not WindowState.Minimized } window
            ? new WindowInteropHelper(window).Handle : 0;
        return (Stopwatch.GetTimestamp(), settings);
    }

    private async Task<(Selection Selection, BitmapSource Bitmap)?> Select(CancellationToken cancellation, bool graphics)
    {
        var capture = await BeginDesktopCapture(cancellation);
        Window[] hidden = pins.HideForCapture();
        try
        {
            Selection? selected;
            BitmapSource? historical;
            CapturedFrame[] frames;
            ScrollTarget? scrollTarget = null;
            while (true)
            {
                var desktop = await Task.Run(() => PrepareDesktop(cancellation, graphics), cancellation);
                cancellation.ThrowIfCancellationRequested();
                var targets = ScrollTarget.ForSelection(desktop.After, capture.Settings);
                using var active = new SelectionSession(desktop.Frames, desktop.Images, history, memory, targets,
                    preferences: Preferences, imagesToReplay: Recent.Entries);
                active.CreateEditor = (choice, source) => CreateEditor(choice, source, active);
                session = active;
                selected = await active.Interact(capture.RequestedAt);
                if (active.EditedBounds is { } bounds)
                    history.Remember(bounds);
                if (!stopping && active.EditedStyles != null && Preferences.RememberStyles && StylesChanged != null)
                    await StylesChanged(active.EditedStyles);
                cancellation.ThrowIfCancellationRequested();
                if (active.Refresh)
                {
                    capture = await BeginDesktopCapture(cancellation, refresh: true);
                    continue;
                }
                historical = active.HistoryImage;
                if (historical == null && selected is { Action: not CaptureAction.Scroll } choice &&
                    active.WholeDisplay(choice.Bounds) is { } frozen)
                {
                    history.Remember(choice.Bounds);
                    return (choice, frozen);
                }
                frames = historical == null ? active.Frames : [];
                if (selected is { Action: CaptureAction.Scroll } scroll)
                    scrollTarget = ScrollTarget.FromFreeze(scroll.Bounds, desktop.Before, desktop.After);
                break;
            }
            session = null;
            if (selected == null)
                return null;

            var selection = selected.Value;
            if (historical != null)
            {
                var image = await Task.Run(() => HistoryReplay.Crop(historical, selection.Bounds), cancellation);
                return (selection, image);
            }
            if (selection.Action == CaptureAction.Scroll)
            {
                if (!ScrollStitcher.CanStart(selection.Bounds))
                    throw new InvalidOperationException(Ui.ScrollSelectionSize);
                if (scrollTarget is not { } target)
                    throw new InvalidOperationException(Ui.ScrollNeedsSameWindow);
                var first = await Task.Run(() => FrameCrop.Compose(frames, selection.Bounds), cancellation);
                // The sequence retains only the selected region.
                frames = [];
                cancellation.ThrowIfCancellationRequested();
                var captureSession = BeginScrolling();
                var stitched = await captureSession.Run(first, target, cancellation);
                if (stitched == null)
                    return null;
                if (captureSession.LayoutInvalidated)
                    selection = selection with { FromDesktop = false, Endpoint = default };
                else history.Remember(selection.Bounds);
                return (selection with { Action = CaptureAction.Edit }, stitched);
            }
            BitmapSource cropped = await Task.Run(() => FrameBitmap.Crop(frames, selection.Bounds, cancellation),
                cancellation);
            history.Remember(selection.Bounds);
            return (selection, cropped);
        }
        finally
        {
            session = null;
            scrolling = null;
            if (!stopping)
                pins.RestoreAfterCapture(hidden);
        }
    }

    private static async Task<(CapturedFrame[] Frames, BitmapSource[] Images, ScrollTarget[] Before, ScrollTarget[] After)>
        PrepareDesktop(CancellationToken cancellation, bool graphics)
    {
        MonitorInfo[] monitors = NativeDesktop.EnumerateMonitors();
        long started = Stopwatch.GetTimestamp();
        NativeDesktop.WaitForComposition();
        var before = ScrollTarget.CaptureStack();
        CapturedFrame[] frames;
        try
        {
            frames = graphics ? await GraphicsCapture.Freeze(monitors, cancellation) : DesktopCapture.Freeze(monitors, cancellation);
        }
        catch (InvalidOperationException error) when (graphics && Ui.Chinese)
        {
            throw new InvalidOperationException("Windows 图形捕获失败。请检查权限和显示器布局，或从托盘选择普通区域截图。", error);
        }
        var after = ScrollTarget.CaptureStack();
        CaptureMetrics.Log.DesktopFrozen(CaptureMetrics.Elapsed(started), frames.Length);

        var images = new BitmapSource[frames.Length];
        for (int index = 0; index < frames.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            images[index] = FrameBitmap.Create(frames[index]);
        }

        return (frames, images, before, after);
    }

    internal RecentWindow BrowseRecent()
    {
        var gallery = new RecentWindow(Recent, pins.CanAdd, automatic);
        gallery.OcrRequested += image =>
        {
            if (stopping || current?.IsCancellationRequested == true) return;
            try { ShowOcr(image, scan: false, owner: gallery); }
            catch (Exception error) when (error is Win32Exception or ExternalException or InvalidOperationException
                or ArgumentException or IOException or UnauthorizedAccessException)
            {
                if (!stopping)
                    reportError(Ui.Chinese ? "无法打开本机文字识别，请重试。" : "Could not open local OCR. Try again.", error);
            }
        };
        ShowDialog(gallery);
        return gallery;
    }

    internal Func<BitmapSource, bool, Action<string>, OcrWindow> CreateOcr { get; init; } =
        static (image, scan, translate) => new OcrWindow(image, scan, translate);

    private void ShowOcr(BitmapSource image, bool scan, Window? owner = null)
    {
        OcrWindow? reader = null;
        reader = CreateOcr(image, scan, text =>
        {
            if (reader?.IsVisible != true || stopping) return;
            var dialog = new TranslationWindow(translation, text);
            if (reader.Owner != null) dialog.Owner = reader;
            ShowDialog(dialog);
        });
        if (owner != null) reader.Owner = owner;
        ShowDialog(reader);
    }

    internal void ShowDialog(Window window)
    {
        var hidden = pins.HideForDialog();
        dialogs.Push(window);
        try
        {
            window.ShowDialog();
        }
        finally
        {
            dialogs.Pop();
            if (!stopping) pins.RestoreAfterDialog(hidden);
        }
    }

    // Direct output has no editor to return to on failure. Keep the original crop for retry.
    internal async Task Deliver(Selection selection, BitmapSource bitmap, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (stopping) return;
        bool completed;
        try
        {
            completed = await Output(selection, bitmap, token);
        }
        catch (Exception error) when (selection.Action is (CaptureAction.Copy or CaptureAction.Save or CaptureAction.QuickSave or CaptureAction.Pin)
            && error is (ExternalException or IOException or InvalidDataException or InvalidOperationException
                or ArgumentException or UnauthorizedAccessException or NotSupportedException or Win32Exception))
        {
            token.ThrowIfCancellationRequested();
            if (stopping) return;
            CaptureMetrics.Log.OperationFailed(error.HResult);
            await ShowEditor(RecoveryEditor(selection, bitmap));
            return;
        }
        if (!completed && selection.Action == CaptureAction.Save && !stopping && !token.IsCancellationRequested)
        {
            var editor = CreateEditor(selection, bitmap);
            bool zh = Ui.Chinese;
            string KeyHint(string command)
            {
                string key = editor.DisplayShortcut(command);
                return key.Length == 0 ? "" : zh ? $"（{key}）" : $" ({key})";
            }
            string copy = KeyHint("copy"), save = KeyHint("save");
            editor.Status.Text = zh
                ? $"已取消另存。截图仍在编辑器中，可以复制{copy}或重新另存{save}。"
                : $"Save canceled. Your capture is still open. You can copy it{copy} or save it again{save}.";
            await ShowEditor(editor);
        }
    }

    private async Task ShowEditor(EditorWindow editor)
    {
        ShowDialog(editor);
        if (!stopping && Preferences.RememberStyles && StylesChanged != null)
            await StylesChanged(editor.StyleSnapshot());
    }

    private EditorWindow CreateEditor(Selection selection, BitmapSource bitmap, SelectionSession? overlays = null)
    {
        var initial = Preferences;
        return new EditorWindow(bitmap, (action, rendered, token) =>
        {
            // Keep the advertised encoding, but never reuse a superseded destination or filename.
            Task<bool> Submit() => Output(selection with { Action = action }, rendered, token,
                Preferences with { Format = initial.Format, JpegQuality = initial.JpegQuality });
            return overlays == null ? Submit() : overlays.WithoutOverlays(Submit);
        }, initial, commandKeys: overlays?.CommandKeys);
    }

    internal EditorWindow RecoveryEditor(Selection selection, BitmapSource bitmap)
    {
        var editor = CreateEditor(selection, bitmap);
        editor.Status.Text = selection.Action switch
        {
            CaptureAction.Pin => Ui.Chinese ? "贴图失败。截图已保留，请检查贴图数量和图像大小，或改用复制或保存。" :
                "Pin failed. Check the pin count and image size, or copy or save the capture instead.",
            CaptureAction.Copy => Ui.Chinese ? "复制失败。截图已保留，请检查输出样式和剪贴板后重试。" :
                "Copy failed. Check export options and clipboard availability, then retry.",
            _ => Ui.Chinese ? "保存失败。截图已保留，请检查输出样式或换一个位置保存。" :
                "Save failed. Check export options or choose a different location."
        };
        return editor;
    }

    internal Task<bool> Output(Selection selection, BitmapSource bitmap, CancellationToken token) =>
        Output(selection, bitmap, token, Preferences);

    private async Task<bool> Output(Selection selection, BitmapSource bitmap, CancellationToken token, CapturePreferences settings)
    {
        long started;
        switch (selection.Action)
        {
            case CaptureAction.Edit:
                await ShowEditor(CreateEditor(selection, bitmap));
                return true;
            case CaptureAction.Upload:
                ShowDialog(new UploadWindow(bitmap));
                return false;
            case CaptureAction.Scan:
            case CaptureAction.Ocr:
                ShowOcr(bitmap, selection.Action == CaptureAction.Scan);
                return false;
            case CaptureAction.Copy:
                started = Stopwatch.GetTimestamp();
                await CaptureOutput.Copy(bitmap, token);
                CaptureMetrics.Log.CopyCompleted(CaptureMetrics.Elapsed(started));
                break;
            case CaptureAction.QuickSave:
                started = Stopwatch.GetTimestamp();
                var timestamp = DateTime.Now;
                LastQuickSave = await Task.Run(() => CaptureOutput.QuickSave(bitmap, settings.SaveDirectory == null ? QuickSaveFolder.Downloads() : "", settings, timestamp, token), token);
                CaptureMetrics.Log.SaveCompleted(CaptureMetrics.Elapsed(started));
                if (!stopping)
                    notice?.Invoke(Ui.QuickSaveComplete);
                break;
            case CaptureAction.Save:
                var dialog = new SaveFileDialog
                {
                    Title = Ui.SavePinoraCapture,
                    Filter = Ui.PNGImagePngPngJPEGImage,
                    FilterIndex = settings.Format == "webp" ? 3 : settings.Format == "jpeg" ? 2 : 1,
                    DefaultExt = string.Empty,
                    AddExtension = true,
                    FileName = $"Pinora-{DateTime.Now:yyyyMMdd-HHmmss}"
                };
                SaveTarget? target;
                var hidden = pins.HideForDialog();
                try { target = await SaveDialog.Choose(dialog, ShowSaveDialog, token); }
                finally { if (!stopping) pins.RestoreAfterDialog(hidden); }
                if (target == null || stopping || token.IsCancellationRequested)
                    return false;

                started = Stopwatch.GetTimestamp();
                await Task.Run(() => CaptureOutput.Save(bitmap, target, settings.JpegQuality, token), token);
                CaptureMetrics.Log.SaveCompleted(CaptureMetrics.Elapsed(started));
                break;
            case CaptureAction.Pin:
                started = Stopwatch.GetTimestamp();
                pins.Add(bitmap, selection.Endpoint, captureBounds: selection.FromDesktop ? selection.Bounds : null);
                CaptureMetrics.Log.PinCreated(CaptureMetrics.Elapsed(started));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(selection));
        }
        if (!stopping && !token.IsCancellationRequested && Recent.Enabled && !Recent.Remember(bitmap, selection.Action switch
        {
            CaptureAction.Copy => Ui.Copy,
            CaptureAction.Pin => Ui.Pin,
            CaptureAction.QuickSave => Ui.QuickSave,
            _ => Ui.Save
        }))
            notice?.Invoke(Ui.OutputCompleteImageExceedsTheRecent);
        return true;
    }
}
