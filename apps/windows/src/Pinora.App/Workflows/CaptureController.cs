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
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Pinora.App.Presentation;
using Pinora.Core;
using Pinora.Platform.Windows;

namespace Pinora.App.Workflows;

internal sealed class CaptureController(PinWindows pins, Action<string, Exception> reportError, Action<string>? notice = null)
{
    private CancellationTokenSource? current;
    private SelectionSession? session;
    private ScrollCapture? scrolling;
    private readonly TranslationOptions translation = new();
    private readonly SelectionMemory memory = new();
    private readonly RegionHistory history = new();
    private readonly AutoHistory automatic = new();
    internal RecentImages Recent { get; } = new();
    private bool stopping;
    private readonly Stack<Window> dialogs = new();
    public CapturePreferences Preferences { get; set; } = new();
    internal Func<Dictionary<string, AnnotationPreset>, Task>? StylesChanged { get; set; }
    public bool IsBusy => current != null;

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

    internal void PinOutput(CaptureAction action, BitmapSource source) => StartSession(pin: source, operation: action);

    private async void StartSession(bool whiteboard = false, bool recent = false, bool translate = false, bool graphics = false,
        BitmapSource? pin = null, CaptureAction operation = CaptureAction.Copy)
    {
        if (current != null || stopping)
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
                await Output(new Selection(new(0, 0, pin.PixelWidth, pin.PixelHeight), NativeDesktop.CursorPosition(), operation),
                    pin, cancellation.Token);
                return;
            }
            if (translate)
            {
                ShowDialog(new TranslationWindow(translation, ""));
                return;
            }
            if (recent)
            {
                var gallery = new RecentWindow(Recent, pins.CanAdd, automatic);
                ShowDialog(gallery);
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
            if (Preferences.DelaySeconds > 0)
                await Task.Delay(TimeSpan.FromSeconds(Preferences.DelaySeconds), cancellation.Token);
            var result = await Select(Stopwatch.GetTimestamp(), cancellation.Token, graphics);
            if (result != null && !cancellation.IsCancellationRequested)
            {
                var (selection, bitmap, fromHistory) = result.Value;
                await Deliver(selection, bitmap, cancellation.Token, fromHistory ? null : Preferences.Export);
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
                    (previousLimit != Recent.Limit || before != Recent.Revision))
                {
                    var entries = Recent.Entries.ToArray();
                    int limit = Recent.Limit;
                    await Task.Run(() => automatic.Save(entries, limit, CancellationToken.None));
                }
            }
            catch (Exception)
            {
                if (!stopping) notice?.Invoke(Ui.AutoHistoryFailure);
            }
            finally { current = null; }
        }
    }

    public void LayoutChanged()
    {
        memory.Clear();
        // Once cropped, an image can still be edited after moving or unplugging a display.
        if (dialogs.Count == 0 || scrolling != null)
            Cancel();
    }

    public void Cancel()
    {
        current?.Cancel();
        session?.Cancel();
        // Close OCR before its editor. Closing just the child would resume the edit session.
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

    private async Task<(Selection Selection, BitmapSource Bitmap, bool FromHistory)?> Select(long requestedAt, CancellationToken cancellation, bool graphics)
    {
        Window[] hidden = pins.HideForCapture();
        try
        {
            Selection? selected;
            BitmapSource? historical;
            CapturedFrame[] frames;
            while (true)
            {
                var desktop = await Task.Run(() => PrepareDesktop(cancellation, graphics), cancellation);
                cancellation.ThrowIfCancellationRequested();
                using var active = new SelectionSession(desktop.Frames, desktop.Images, history, memory, desktop.Targets,
                    preferences: Preferences, imagesToReplay: Recent.Entries);
                active.CreateEditor = (choice, source) => new EditorWindow(source,
                    (action, rendered, token) => active.WithoutOverlays(() =>
                        Output(choice with { Action = action }, rendered, token)), Preferences);
                session = active;
                selected = await active.Interact(requestedAt);
                if (active.EditedBounds is { } bounds)
                    history.Remember(bounds);
                if (!stopping && active.EditedStyles != null && Preferences.RememberStyles && StylesChanged != null)
                    await StylesChanged(active.EditedStyles);
                cancellation.ThrowIfCancellationRequested();
                if (active.Refresh)
                {
                    requestedAt = Stopwatch.GetTimestamp();
                    continue;
                }
                historical = active.HistoryImage;
                if (historical == null && selected is { Action: not CaptureAction.Scroll } choice &&
                    active.WholeDisplay(choice.Bounds) is { } frozen)
                {
                    history.Remember(choice.Bounds);
                    return (choice, frozen, false);
                }
                frames = historical == null ? active.Frames : [];
                break;
            }
            session = null;
            if (selected == null)
                return null;

            var selection = selected.Value;
            if (historical != null)
            {
                var image = await Task.Run(() => HistoryReplay.Crop(historical, selection.Bounds), cancellation);
                return (selection, image, true);
            }
            if (selection.Action == CaptureAction.Scroll)
            {
                if (!ScrollStitcher.Fits(selection.Bounds))
                    throw new InvalidOperationException(Ui.SelectOrMoreRowsUpTo);
                var first = await Task.Run(() => FrameCrop.Compose(frames, selection.Bounds), cancellation);
                // The sequence retains only the selected region.
                frames = [];
                cancellation.ThrowIfCancellationRequested();
                scrolling = new ScrollCapture(ShowDialog);
                var stitched = await scrolling.Run(first, cancellation);
                if (stitched == null)
                    return null;
                history.Remember(selection.Bounds);
                return (selection with { Action = CaptureAction.Edit }, stitched, false);
            }
            BitmapSource cropped = await Task.Run(() => FrameBitmap.Crop(frames, selection.Bounds),
                cancellation);
            history.Remember(selection.Bounds);
            return (selection, cropped, false);
        }
        finally
        {
            session = null;
            scrolling = null;
            if (!stopping)
                pins.RestoreAfterCapture(hidden);
        }
    }

    private static async Task<(CapturedFrame[] Frames, BitmapSource[] Images, ScrollTarget[] Targets)> PrepareDesktop(CancellationToken cancellation, bool graphics)
    {
        MonitorInfo[] monitors = NativeDesktop.EnumerateMonitors();
        long started = Stopwatch.GetTimestamp();
        NativeDesktop.WaitForComposition();
        CapturedFrame[] frames;
        try
        {
            frames = graphics ? await GraphicsCapture.Freeze(monitors, cancellation) : DesktopCapture.Freeze(monitors, cancellation);
        }
        catch (InvalidOperationException error) when (graphics && Ui.Chinese)
        {
            throw new InvalidOperationException("Windows 图形捕获失败。请检查权限和显示器布局，或从托盘选择普通区域截图。", error);
        }
        CaptureMetrics.Log.DesktopFrozen(CaptureMetrics.Elapsed(started), frames.Length);

        var images = new BitmapSource[frames.Length];
        for (int index = 0; index < frames.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            images[index] = FrameBitmap.Create(frames[index]);
        }

        ScrollTarget[] targets;
        try { targets = ScrollTarget.Snapshot(); }
        catch (Exception) { targets = []; }
        return (frames, images, targets);
    }

    internal void ShowDialog(Window window)
    {
        dialogs.Push(window);
        try
        {
            window.ShowDialog();
        }
        finally
        {
            dialogs.Pop();
        }
    }

    // Only fresh captures pass through here. Editor output and history are already rendered.
    internal static Task<BitmapSource> StyleCapture(CaptureAction action, BitmapSource bitmap,
        ExportPreset preset, CancellationToken token)
    {
        if (action is not (CaptureAction.Copy or CaptureAction.QuickSave or CaptureAction.Save or CaptureAction.Pin)
            || preset.ToStyle() is not { } style)
            return Task.FromResult(bitmap);
        return Task.Run(() => EditorWindow.Decorate(bitmap, style, token), token);
    }

    // Direct output has no editor to return to on failure. Keep the original crop for retry.
    internal async Task Deliver(Selection selection, BitmapSource bitmap, CancellationToken token,
        ExportPreset? preset = null)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var image = preset == null ? bitmap : await StyleCapture(selection.Action, bitmap, preset, token);
            token.ThrowIfCancellationRequested();
            await Output(selection, image, token, fromHistory: preset == null);
        }
        catch (Exception error) when (selection.Action is (CaptureAction.Copy or CaptureAction.Save or CaptureAction.QuickSave)
            && error is (ExternalException or IOException or InvalidDataException or InvalidOperationException
                or ArgumentException or UnauthorizedAccessException or NotSupportedException or Win32Exception))
        {
            token.ThrowIfCancellationRequested();
            if (stopping) return;
            CaptureMetrics.Log.OperationFailed(error.HResult);
            ShowDialog(RecoveryEditor(selection, bitmap, preset));
        }
    }

    internal EditorWindow RecoveryEditor(Selection selection, BitmapSource bitmap, ExportPreset? preset)
    {
        var editor = new EditorWindow(bitmap, (action, rendered, lifetime) =>
            Output(selection with { Action = action }, rendered, lifetime),
            Preferences with { Export = preset ?? new() });
        editor.Status.Text = selection.Action == CaptureAction.Copy
            ? (Ui.Chinese ? "复制失败。截图已保留，请检查输出样式和剪贴板后重试。" :
                "Copy failed. Check export options and clipboard availability, then retry.")
            : (Ui.Chinese ? "保存失败。截图已保留，请检查输出样式或换一个位置保存。" :
                "Save failed. Check export options or choose a different location.");
        return editor;
    }

    internal async Task<bool> Output(Selection selection, BitmapSource bitmap, CancellationToken token, bool fromHistory = false)
    {
        long started;
        switch (selection.Action)
        {
            case CaptureAction.Edit:
                var editor = new EditorWindow(bitmap, (action, rendered, lifetime) =>
                    Output(selection with { Action = action }, rendered, lifetime),
                    fromHistory ? Preferences with { Export = new() } : Preferences);
                ShowDialog(editor);
                if (!stopping && Preferences.RememberStyles && StylesChanged != null)
                    await StylesChanged(editor.StyleSnapshot());
                return true;
            case CaptureAction.Upload:
                ShowDialog(new UploadWindow(bitmap));
                return false;
            case CaptureAction.Scan:
            case CaptureAction.Ocr:
                ShowDialog(new OcrWindow(bitmap, selection.Action == CaptureAction.Scan,
                    text => ShowDialog(new TranslationWindow(translation, text))));
                return false;
            case CaptureAction.Copy:
                started = Stopwatch.GetTimestamp();
                await CaptureOutput.Copy(bitmap, token);
                CaptureMetrics.Log.CopyCompleted(CaptureMetrics.Elapsed(started));
                break;
            case CaptureAction.QuickSave:
                started = Stopwatch.GetTimestamp();
                var settings = Preferences;
                var timestamp = DateTime.Now;
                await Task.Run(() => CaptureOutput.QuickSave(bitmap, settings.SaveDirectory == null ? QuickSaveFolder.Downloads() : "", settings, timestamp, token), token);
                CaptureMetrics.Log.SaveCompleted(CaptureMetrics.Elapsed(started));
                if (!stopping)
                    notice?.Invoke(Ui.QuickSaveComplete);
                break;
            case CaptureAction.Save:
                var dialog = new SaveFileDialog
                {
                    Title = Ui.SavePinoraCapture,
                    Filter = Ui.PNGImagePngPngJPEGImage,
                    FilterIndex = Preferences.Format == "webp" ? 3 : Preferences.Format == "jpeg" ? 2 : 1,
                    DefaultExt = string.Empty,
                    AddExtension = true,
                    OverwritePrompt = true,
                    FileName = $"Pinora-{DateTime.Now:yyyyMMdd-HHmmss}"
                };
                if (dialog.ShowDialog() != true || token.IsCancellationRequested)
                    return false;

                started = Stopwatch.GetTimestamp();
                string fileName = dialog.FileName;
                int quality = Preferences.JpegQuality;
                await Task.Run(() => CaptureOutput.Save(bitmap, fileName, quality, token), token);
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
