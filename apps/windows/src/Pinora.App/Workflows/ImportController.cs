using System;
using System.IO;
using System.Windows;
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

    public async void Start(bool clipboard, string? dropped = null)
    {
        if (pending != null)
            return;
        using var request = new CancellationTokenSource();
        pending = request;
        try
        {
            string? path = dropped;
            if (!clipboard && path == null)
            {
                var picker = new OpenFileDialog
                {
                    Title = "Pin an image",
                    Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico;*.tga;*.tif;*.tiff",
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
            ClipboardPin? content = clipboard ? await Task.Run(ImageClipboard.Read, request.Token) : null;
            request.Token.ThrowIfCancellationRequested();
            string? text = content?.Text;
            if (content?.File is { } file)
            {
                var answer = MessageBox.Show("Open this clipboard file as a local image? Choose No to pin the path as text.\n\n" + file,
                    "Pinora · Clipboard file", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
                if (answer == MessageBoxResult.Cancel)
                    return;
                if (answer == MessageBoxResult.Yes)
                    path = file;
                else
                    text = file;
            }
            request.Token.ThrowIfCancellationRequested();
            var imported = text != null ? TextPin.Create(text, budget) : await Task.Run(() =>
            {
                byte[] bytes = path == null ? content!.Data! : ImageImport.ReadFile(path);
                return ImageImport.Decode(bytes, budget, request.Token,
                    string.Equals(Path.GetExtension(path), ".tga", StringComparison.OrdinalIgnoreCase));
            }, request.Token);
            request.Token.ThrowIfCancellationRequested();
            pins.Add(imported.Image, point, imported.Animation, imported.Text, imported.Color);
            if (imported.FirstOnly)
                notice("GIF exceeds the animation budget. Showing the first frame.");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested)
                report(clipboard ? "Cannot pin clipboard content. Check clipboard access and pin limits."
                    : "Could not import image. Check format, access, file size and pin limits.", error);
        }
        finally
        {
            pending = null;
        }
    }
}
