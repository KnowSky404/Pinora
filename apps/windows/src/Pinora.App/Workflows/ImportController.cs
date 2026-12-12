using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Pinora.App.Presentation;
using Pinora.Platform.Windows;

namespace Pinora.App.Workflows;

internal sealed class ImportController(PinWindows pins, Action<string, Exception> report, Action<string> notice)
{
    private CancellationTokenSource? pending;
    public bool IsBusy => pending != null;
    public void Cancel() => pending?.Cancel();

    public async void Start(bool clipboard)
    {
        if (pending != null)
            return;
        using var request = new CancellationTokenSource();
        pending = request;
        try
        {
            string? path = null;
            if (!clipboard)
            {
                var picker = new OpenFileDialog
                {
                    Title = "Pin an image",
                    Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif",
                    AddToRecent = false
                };
                if (picker.ShowDialog() != true)
                    return;
                path = picker.FileName;
            }
            var point = NativeDesktop.CursorPosition();
            long budget = pins.Available;
            if (budget <= 0)
                throw new InvalidOperationException("Pin limit reached.");
            var imported = await Task.Run(() =>
            {
                byte[] bytes = path == null ? ImageClipboard.Read() : ImageImport.ReadFile(path);
                return ImageImport.Decode(bytes, budget, request.Token);
            }, request.Token);
            request.Token.ThrowIfCancellationRequested();
            pins.Add(imported.Image, point, imported.Animation);
            if (imported.FirstOnly)
                notice("GIF exceeds the animation budget. Showing the first frame.");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested)
                report(clipboard ? "No readable PNG or GIF. Check clipboard access and pin limits."
                    : "Could not import image. Check format, access, file size and pin limits.", error);
        }
        finally
        {
            pending = null;
        }
    }
}
