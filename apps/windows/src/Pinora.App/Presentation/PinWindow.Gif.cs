using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Pinora.App.Workflows;
using Pinora.Platform.Windows;

namespace Pinora.App.Presentation;

internal sealed partial class PinWindow
{
    private static string FrameNumber(PinPlayback player) =>
        (Ui.Chinese ? "帧 " : "Frame ") + $"{player.Frame + 1}/{player.Source.Frames.Length}";

    private void StepFrame(PinPlayback player, int direction)
    {
        player.Step(direction);
        Hint(FrameNumber(player));
    }

    private void TogglePlayback(PinPlayback player)
    {
        player.Toggle();
        Hint(player.Paused ? FrameNumber(player) : $"{player.Rate:0.##}×");
    }

    private void AddGifMenu(ContextMenu menu)
    {
        var gif = new MenuItem { Header = "GIF" };
        menu.Items.Add(gif);
        MenuItem Command(string id, string label, Action<PinPlayback> run, MenuItem? parent = null)
        {
            var item = new MenuItem { Header = label };
            AutomationProperties.SetAutomationId(item, id);
            item.Click += (_, _) =>
            {
                if (!busy && !lifetime.IsCancellationRequested && playback is { } player)
                    run(player);
            };
            (parent ?? gif).Items.Add(item);
            return item;
        }

        string label = Ui.Chinese ? "新建静态贴图" : "New still pin";
        var create = Command("GifNewPin", label, _ => PinCurrentFrame());
        Command("GifCopyOriginal", Ui.CopyOriginalGIFIncludesMetadata,
            player => Run(token => CaptureOutput.CopyGif(original, player.Source.Original, token)));
        gif.Items.Add(new Separator());
        var toggle = Command("GifToggle", Ui.PlayPauseSpace, TogglePlayback);
        Command("GifPrevious", Ui.Chinese ? "上一帧 (1)" : "Previous frame (1)", p => StepFrame(p, -1));
        Command("GifNext", Ui.Chinese ? "下一帧 (2)" : "Next frame (2)", p => StepFrame(p, 1));
        foreach (var (id, title, rate) in new[] { ("GifHalf", Ui.HalfSpeed, .5), ("GifNormal", Ui.NormalSpeed, 1d), ("GifDouble", Ui.DoubleSpeed, 2d) })
            Command(id, title, p => { p.Speed(rate); UpdateTitle(); });

        gif.Items.Add(new Separator());
        var replace = new MenuItem { Header = Ui.Chinese ? "将本窗口转为静态" : "Convert this pin to a still" };
        AutomationProperties.SetAutomationId(replace, "GifReplace");
        gif.Items.Add(replace);
        Command("GifConfirm", Ui.Chinese ? "固定当前帧，无法恢复播放" : "Freeze this frame and permanently stop playback", player =>
        {
            player.Detach();
            playback = null;
            original = DisplayedPixels;
            Pixels = (long)original.PixelWidth * original.PixelHeight;
            menu.Opened -= Open;
            menu.Closed -= CloseMenu;
            menu.Items.Remove(gif);
            UpdateTitle();
        }, replace);

        void Open(object sender, RoutedEventArgs args)
        {
            if (playback is not { } player) return;
            player.Hold(true);
            string frame = FrameNumber(player);
            gif.InputGestureText = frame;
            AutomationProperties.SetName(gif, $"GIF · {frame}");
            create.Header = $"{label} · {frame}";
            toggle.Header = player.Finished ? (Ui.Chinese ? "重新播放     空格" : "Replay     Space") : Ui.PlayPauseSpace;
        }
        void CloseMenu(object sender, RoutedEventArgs args) => playback?.Hold(false);
        menu.Opened += Open;
        menu.Closed += CloseMenu;
    }

    private void PinCurrentFrame()
    {
        var frame = DisplayedPixels;
        if ((long)frame.PixelWidth * frame.PixelHeight > manager.Available)
        {
            Hint(Ui.PinLimitReachedCloseAnExisting, 3200);
            return;
        }
        try { manager.Add(frame, NativeDesktop.CursorPosition()); }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or ArgumentException)
        {
            Hint(Ui.PinoraOperationFailedRetry);
        }
    }
}
