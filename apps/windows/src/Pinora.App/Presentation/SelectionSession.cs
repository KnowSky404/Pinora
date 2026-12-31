using System;
using System.Linq;
using System.Windows.Media;
using System.Collections.Generic;
using System.Windows.Input;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Pinora.Core;
using Pinora.App.Workflows;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal readonly record struct Selection(PixelRect Bounds, PixelPoint Endpoint, CaptureAction Action)
{
    internal bool FromDesktop { get; init; }
}

internal sealed partial class SelectionSession : IDisposable
{
    private OverlayWindow[] windows;
    internal CommandKeyState CommandKeys { get; } = new();
    private readonly PixelRect desktop;
    private readonly TaskCompletionSource<Selection?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private OverlayWindow? pointerOwner;
    private OverlayWindow? actionHost;
    private RegionDrag drag;
    private PixelPoint previousEndpoint;
    private PixelPoint endpoint;
    private PixelRect selection;
    private bool confirmedRegion;
    private bool disposed;
    private long shownAt;

    private CapturedFrame[] frames;
    private BitmapSource[] previews;

    internal BitmapSource? WholeDisplay(PixelRect area)
    {
        int index = FrameCrop.LastVisibleIndex(frames, area);
        return frames[index].Bounds == area ? previews[index] : null;
    }

    private readonly SelectionMemory memory;
    private readonly ScrollTarget[] targets;
    private readonly Func<PixelPoint> cursorPosition;
    private readonly CapturePreferences preferences;
    private int revision;
    private bool replay;
    // Both replay and annotation can suspend input before the overlay changes.
    private bool loading
    {
        get;
        set
        {
            field = value;
            foreach (var overlay in windows) overlay.PauseGuidance(value);
        }
    }
    public bool Refresh { get; private set; }
    public CapturedFrame[] Frames => frames;
    private readonly IReadOnlyList<PixelRect> recent;
    private IReadOnlyList<RecentImage> entries;
    private int cursorIndex = -1;
    private bool probing;
    private LoupePreferences loupeSettings;
    private SampleFormat format;
    internal PixelPoint? ProbePoint { get; private set; }
    internal Action<string> CopyColor { get; init; } = System.Windows.Clipboard.SetText;
    private PixelPoint? lastPointer;
    private bool moved;
    private PixelRect preview;

    private bool CanPreviewWindow => preferences.SmartWindowSelection && !replay && !probing && !loading;

    private void Hover(PixelPoint point)
    {
        if (confirmedRegion || pointerOwner != null)
            return;
        var box = CanPreviewWindow ? WindowSnap.Preview(targets, point, desktop) : default;
        if (preview == box)
            return;
        preview = box;
        foreach (var overlay in windows)
            overlay.PreviewWindow(box);
    }


    public SelectionSession(CapturedFrame[] frames, BitmapSource[] images, RegionHistory? history = null,
        SelectionMemory? memory = null, ScrollTarget[]? targets = null, Func<PixelPoint>? cursorPosition = null,
        CapturePreferences? preferences = null, IReadOnlyList<RecentImage>? imagesToReplay = null)
    {
        entries = imagesToReplay?.ToArray() ?? [];
        this.preferences = preferences ?? new();
        loupeSettings = this.preferences.Loupe;
        this.cursorPosition = cursorPosition ?? NativeDesktop.CursorPosition;
        this.frames = frames;
        previews = images;
        this.memory = memory ?? new();
        this.targets = targets ?? [];
        recent = history?.ForLayout(frames.Select(frame => frame.Bounds)) ?? [];
        desktop = PixelRect.Enclose(frames.Select(frame => frame.Bounds));
        windows = frames.Select((frame, index) =>
            new OverlayWindow(frame.Bounds, images[index], this.memory, this.preferences, CommandKeys)).ToArray();
        foreach (OverlayWindow window in windows)
        {
            if (entries.Count > 0) window.EnableHistory();
            window.ToolRequested += Tool;
            window.LoupeChanged += ConfigureLoupe;
            window.AdjustRequested += Adjust;
            window.Resized += Resize;
            window.PointerPressed += Press;
            window.PointerMoved += Update;
            window.PointerReleased += Release;
            window.PointerLost += CancelDrag;
            window.Cancelled += Cancel;
            window.Confirmed += Confirm;
            window.DrawingRequested += tool => Confirm(CaptureAction.Edit, tool);
            window.Closed += (_, _) => Cancel();
            window.ContentRendered += (_, _) =>
            {
                if (shownAt == 0 && !disposed)
                    shownAt = System.Diagnostics.Stopwatch.GetTimestamp();
            };
        }
    }

    public Task<Selection?> Interact(long requestedAt)
    {
        PixelPoint cursor = cursorPosition();
        if (!preferences.StartWithLoupe) Hover(cursor);
        int rendered = 0;
        foreach (OverlayWindow window in windows)
        {
            window.ContentRendered += (_, _) =>
            {
                if (++rendered == windows.Length && !disposed)
                    CaptureMetrics.Log.OverlayReady(CaptureMetrics.Elapsed(requestedAt));
            };
            window.ShowOnDisplay();
        }

        memory.CheckLayout(windows.Select(w => (w.Display, VisualTreeHelper.GetDpi(w).DpiScaleX)).ToArray());
        (windows.LastOrDefault(window => window.Display.Contains(cursor)) ?? windows[0]).Activate();
        if (preferences.StartWithLoupe)
            Tool(Key.M);
        return completion.Task;
    }

    public void Cancel()
    {
        completion.TrySetResult(null);
        pendingCrop?.Cancel();
        if (viewer?.IsVisible == true) viewer.Close();
    }

    private HistoryReplay? viewer;
    internal BitmapSource? HistoryImage { get; private set; }
    internal void Browse()
    {
        if (entries.Count == 0)
        {
            Note(Ui.Chinese ? "请先在最近图片中启用并保留截图" : "Enable Recent images and keep a capture first");
            return;
        }
        revision++;
        var owner = windows.FirstOrDefault(w => w.IsActive) ?? windows[0];
        var dialog = new HistoryReplay(entries, CommandKeys, preferences) { Owner = owner };
        viewer = dialog;
        try
        {
            dialog.ShowDialog();
            if (completion.Task.IsCompleted || dialog.Choice is not { } action) return;
            HistoryImage = dialog.SourceImage;
            completion.TrySetResult(new Selection(dialog.Area, cursorPosition(), action));
        }
        catch (System.ComponentModel.Win32Exception error) { completion.TrySetException(error); }
        finally { viewer = null; }
    }

    internal bool Resize(PixelRect box) => Resize(box, adjusting: false);

    private bool Resize(PixelRect box, bool adjusting)
    {
        if (loading || pointerOwner != null || completion.Task.IsCompleted ||
            !SelectionTools.Fits(box, desktop, frames.Select(frame => frame.Bounds), adjusting ? selection.Area : 0))
            return false;

        var preferred = adjusting ? ActionWindow() : null;
        revision++;
        preview = default;
        selection = box;
        // A point in the selection can belong to multiple displays.
        actionHost = preferred != null && !preferred.Display.Intersect(box).IsEmpty ? preferred : null;
        var visible = ActionWindow().Display.Intersect(box);
        endpoint = new(visible.Right - 1, visible.Bottom - 1);
        foreach (var overlay in windows)
        {
            overlay.HideActions();
            overlay.RenderSelection(selection);
        }
        ShowActions();
        return true;
    }

    private void Note(string text)
    {
        foreach (var overlay in windows)
        {
            // A warning must not replace the source of the current replay.
            if (replay) overlay.WarnSelection(Ui.ReplayWarning(text));
            else overlay.Note(text);
        }
    }

    private void ShowReplayOrigin()
    {
        // F8 forgets the snapshot without changing the pixels already in this session.
        string text = memory.Replay == null ? Ui.StoredDesktopRemovedFForLive : Ui.StoredDesktopFForLiveCapture;
        foreach (var overlay in windows) overlay.Note(text);
    }

    private async void Snap(bool element)
    {
        if (replay || loading || pointerOwner != null || completion.Task.IsCompleted)
            return;
        int id = ++revision;
        try
        {
            var point = cursorPosition();
            var target = WindowSnap.At(targets, point);
            if (target.Window == 0)
                return;
            var box = element ? await WindowSnap.Resolve(target, point) : target.Bounds;
            if (revision == id && !disposed && !loading && !windows.Any(w => w.EditingSize))
                Resize(box.Intersect(desktop));
        }
        catch (Exception) { /* Manual drag remains available when a provider disappears. */ }
    }

    private async void Replay()
    {
        if (loading || pointerOwner != null)
            return;
        if (memory.Replay is not { } stored)
        {
            Note(Ui.NoStoredDesktopForThisLayout);
            return;
        }
        revision++;
        loading = true;
        try
        {
            var images = await Task.Run(() => stored.Select(FrameBitmap.Create).ToArray());
            if (disposed || completion.Task.IsCompleted)
                return;
            frames = stored;
            previews = images;
            replay = true;
            ProbePoint = null;
            Hover(default);
            for (int i = 0; i < windows.Length; i++)
            {
                windows[i].HideProbe();
                windows[i].Replace(images[i]);
            }
            if (probing)
                Tool(Key.None);
            ShowReplayOrigin();
        }
        catch (Exception)
        {
            if (!disposed)
                Note(Ui.ReplayUnavailable);
        }
        finally { loading = false; }
    }

    internal void Adjust(Key key, ModifierKeys modifiers)
    {
        if (pointerOwner != null || loading || completion.Task.IsCompleted || windows.Any(w => w.EditingSize))
            return;
        if (key is Key.A or Key.D)
        {
            if (key == Key.A || !confirmedRegion)
            {
                PixelPoint point;
                try { point = cursorPosition(); }
                catch (System.ComponentModel.Win32Exception) { return; }
                var display = (windows.FirstOrDefault(w => w.Display.Contains(point)) ?? windows[0]).Display;
                if (!Resize(key == Key.A && selection == display ? desktop : display))
                {
                    Note(Ui.CheckDesktopBoundsDisplayOverlapAnd);
                    return;
                }
            }
            if (key == Key.D)
                ActionWindow().ToggleSize();
            return;
        }

        var (dx, dy) = key switch
        {
            Key.Left => (-1, 0), Key.Right => (1, 0),
            Key.Up => (0, -1), Key.Down => (0, 1),
            _ => (0, 0)
        };
        if (!confirmedRegion)
        {
            if (probing && ProbePoint is { } point && !modifiers.HasFlag(ModifierKeys.Control))
            {
                int step = modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
                for (int i = 0; i < step; i++)
                {
                    PixelPoint next = new(point.X + dx, point.Y + dy);
                    if (!windows.Any(w => w.Display.Contains(next)))
                        break;
                    point = next;
                }
                Probe(point, false);
            }
            return;
        }
        var box = SelectionTools.Adjust(selection, desktop, dx, dy,
            modifiers.HasFlag(ModifierKeys.Control), modifiers.HasFlag(ModifierKeys.Shift));
        if (box != selection)
            Resize(box, adjusting: true);
    }

    private void Tool(Key key)
    {
        if (completion.Task.IsCompleted || inlineEditor != null)
            return;
        if (pointerOwner == null && !loading)
        {
            switch (key)
            {
                case Key.PageUp: Browse(); return;
                case Key.Back:
                    revision++;
                    confirmedRegion = false;
                    actionHost = null;
                    selection = preview = default;
                    foreach (var overlay in windows)
                    {
                        overlay.HideActions();
                        overlay.RenderSelection(default);
                    }
                    Tool(Key.None);
                    return;
                case Key.W: case Key.U: Snap(key == Key.U); return;
                case Key.F5: Refresh = true; Cancel(); return;
                case Key.F6:
                    if (!replay && Keyboard.Modifiers == ModifierKeys.Control)
                        Note(memory.Remember(frames) ? Ui.FullDesktopRetainedInMemoryF :
                            Ui.DesktopExceedsMPNoNewSnapshot);
                    return;
                case Key.F7: Replay(); return;
                case Key.F8:
                    memory.Forget();
                    if (replay) ShowReplayOrigin();
                    else Note(Ui.StoredDesktopRemoved);
                    return;
            }
        }
        if (key is Key.OemComma or Key.OemPeriod)
        {
            if (loading || pointerOwner != null || recent.Count == 0)
                return;
            cursorIndex = cursorIndex < 0 ? 0 : (cursorIndex + (key == Key.OemComma ? 1 : -1) + recent.Count) % recent.Count;
            Resize(recent[cursorIndex]);
            return;
        }
        if (key == Key.M)
        {
            if (preferences.Loupe.Disabled) return;
            SetProbing(!probing);
        }
        if (key is Key.None or Key.M)
        {
            if (!probing && key == Key.None && (confirmedRegion || pointerOwner != null))
                return;
            try
            {
                var cursor = cursorPosition();
                Hover(cursor);
                if (probing && (cursor != lastPointer || ProbePoint == null))
                    Probe(cursor, false);
                lastPointer = cursor;
            }
            catch (System.ComponentModel.Win32Exception exception) { completion.TrySetException(exception); }
            return;
        }
        if (!probing)
            return;
        if (key is Key.F9 or Key.F10 or Key.F11 or Key.Add or Key.Subtract)
        {
            ConfigureLoupe(PixelLoupe.WithStyleKey(loupeSettings, key));
            return;
        }
        if (key == Key.F3)
            format = (SampleFormat)(((int)format + 1) % Enum.GetValues<SampleFormat>().Length);

        if (ProbePoint is { } point)
            Probe(point, key == Key.F2);
    }

    private void SetProbing(bool active)
    {
        probing = active;
        ProbePoint = null;
        foreach (var overlay in windows)
        {
            overlay.SetLoupeState(active, loupeSettings);
            if (!active) overlay.HideProbe();
        }
    }

    private void ConfigureLoupe(LoupePreferences value)
    {
        loupeSettings = value;
        foreach (var window in windows) window.SetLoupeState(probing, value);
        if (probing && ProbePoint is { } point) Probe(point, false);
    }

    private void Probe(PixelPoint point, bool copy)
    {
        ProbePoint = point;
        // Match FrameCrop: the last display covering the pixel wins.
        bool sampled = false;
        for (int i = windows.Length - 1; i >= 0; i--)
        {
            if (sampled || !frames[i].Bounds.Contains(point))
                windows[i].HideProbe();
            else
            {
                windows[i].Probe(frames[i], point, format, copy ? CopyColor : null);
                sampled = true;
            }
        }
    }

    internal void Press(OverlayWindow window, bool doubleClick)
    {
        if (pointerOwner != null || completion.Task.IsCompleted)
            return;

        try
        {
            if (loading)
                return;
            if (!replay && Keyboard.Modifiers is ModifierKeys.Control or ModifierKeys.Shift)
            {
                Snap(Keyboard.Modifiers == ModifierKeys.Shift);
                return;
            }
            revision++;
            PixelPoint origin = Constrain(cursorPosition());
            if (preferences.DoubleClickCopy && doubleClick && confirmedRegion && selection.Contains(origin) &&
                Keyboard.Modifiers == ModifierKeys.None && !windows.Any(w => w.EditingSize))
            {
                Confirm(CaptureAction.Copy);
                return;
            }
            if (!window.CaptureMouse())
                return;

            cursorIndex = -1;
            moved = false;
            preview = default;
            drag = new RegionDrag(selection, origin, desktop, window.GripPixels);
            previousEndpoint = endpoint;
            confirmedRegion = false;
            foreach (OverlayWindow overlay in windows)
                overlay.HideActions();

            pointerOwner = window;
            Update();
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            completion.TrySetException(exception);
        }
    }

    private void Update()
    {
        if (pointerOwner == null || completion.Task.IsCompleted)
            return;

        try
        {
            endpoint = Constrain(cursorPosition());
            moved |= endpoint != drag.Origin;
            selection = !moved && !drag.Original.IsEmpty && drag.Handle != RegionHandle.New
                ? drag.Original : drag.At(endpoint);
            foreach (OverlayWindow window in windows)
                window.RenderSelection(selection);
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            completion.TrySetException(exception);
        }
    }

    private PixelPoint Constrain(PixelPoint point) => new(
        Math.Clamp(point.X, desktop.X, desktop.Right - 1),
        Math.Clamp(point.Y, desktop.Y, desktop.Bottom - 1));

    private void Release()
    {
        if (pointerOwner == null)
            return;

        Update();
        OverlayWindow start = pointerOwner;
        pointerOwner = null;
        // Mouse release can synchronously dispatch a hover before the toolbar is shown.
        confirmedRegion = true;
        start.ReleaseMouseCapture();
        if (completion.Task.IsCompleted)
            return;

        if (!moved && drag.Original.IsEmpty && CanPreviewWindow &&
            WindowSnap.Preview(targets, drag.Origin, desktop) is { IsEmpty: false } box)
        {
            selection = box;
            foreach (var overlay in windows)
                overlay.RenderSelection(box);
        }

        if (!windows.Any(window => !window.Display.Intersect(selection).IsEmpty))
        {
            RestoreSelection();
            return;
        }

        actionHost = selection.Contains(endpoint) ? windows.FirstOrDefault(w => w.Display.Contains(endpoint)) : null;
        ShowActions();
        if (shownAt != 0)
            CaptureMetrics.Log.SelectionReady(CaptureMetrics.Elapsed(shownAt));
    }

    private void CancelDrag()
    {
        if (pointerOwner == null)
            return;

        pointerOwner = null;
        RestoreSelection();
    }

    private void RestoreSelection()
    {
        selection = drag.Original;
        confirmedRegion = !selection.IsEmpty;
        endpoint = previousEndpoint;
        foreach (OverlayWindow window in windows)
            window.RenderSelection(selection);
        if (!selection.IsEmpty)
            ShowActions();
    }

    private void ShowActions()
    {
        confirmedRegion = true;
        ActionWindow().ShowActions(selection);
        if (replay) ShowReplayOrigin();
    }

    private OverlayWindow ActionWindow() =>
        actionHost ?? windows.First(window => !window.Display.Intersect(selection).IsEmpty);

    private void Confirm(CaptureAction action) => Confirm(action, null);

    private void Confirm(CaptureAction action, MarkTool? requestedTool)
    {
        if (loading)
            return;
        if (replay && action == CaptureAction.Scroll)
        {
            Note(Ui.ScrollNeedsLiveCapture);
            return;
        }
        if (!confirmedRegion || completion.Task.IsCompleted) return;
        if (action == CaptureAction.Scroll && !ScrollStitcher.CanStart(selection))
        {
            ActionWindow().WarnSelection(Ui.ScrollSelectionSize);
            return;
        }
        if (selection.Area > CapturedFrame.MaxPixels)
        {
            ActionWindow().WarnSelection(replay ? Ui.ReplayWarning(Ui.SelectionTooLarge) : Ui.SelectionTooLarge);
            return;
        }
        var choice = new Selection(selection, endpoint, action) { FromDesktop = true };
        if (action == CaptureAction.Edit && CreateEditor is { } create)
            _ = BeginAnnotation(choice, (selected, source) =>
            {
                var editor = create(selected, source);
                if (requestedTool is { } tool) editor.ToolButton(tool).IsChecked = true;
                return editor;
            });
        else
            completion.TrySetResult(choice);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pointerOwner = null;
        Cancel();
        inlineEditor?.Close();
        // A pending UI Automation lookup may outlive cancellation. Detach session-owned
        // references without clearing arrays also owned by the caller or Ctrl+F6 memory.
        var overlays = windows;
        actionHost = null;
        windows = [];
        frames = [];
        previews = [];
        entries = [];
        HistoryImage = null;
        foreach (var window in overlays)
            if (new System.Windows.Interop.WindowInteropHelper(window).Handle != 0)
                window.Close();
    }
}
