using System.Runtime.InteropServices;
using Pinora.Core;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using WinRT;

namespace Pinora.Platform.Windows;

/// <summary>Opt-in single-frame WGC session. No borderless capture capability or device cache.</summary>
public static class GraphicsCapture
{
    public static async Task<CapturedFrame[]> Freeze(MonitorInfo[] monitors, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (monitors.Sum(m => m.Bounds.Area) is <= 0 or > CapturedFrame.MaxPixels)
            throw new InvalidOperationException("The display layout exceeds Pinora's capture limit.");
        try
        {
            if (!GraphicsCaptureSession.IsSupported())
                throw new NotSupportedException();
            using var device = CreateDevice();
            var result = new CapturedFrame[monitors.Length];
            for (int i = 0; i < monitors.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                result[i] = await Read(device, monitors[i], token).ConfigureAwait(false);
            }
            if (!monitors.SequenceEqual(NativeDesktop.EnumerateMonitors()))
                throw new InvalidOperationException();
            return result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Windows Graphics Capture unavailable. Check permissions and display changes, or choose Capture region.", ex);
        }
    }

    private static async Task<CapturedFrame> Read(IDirect3DDevice device, MonitorInfo monitor, CancellationToken token)
    {
        var item = Item(monitor.Handle);
        var bounds = monitor.Bounds;
        var size = item.Size;
        if (size.Width != bounds.Width || size.Height != bounds.Height)
            throw new InvalidOperationException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device,
            DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, size);
        using var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Arrived(Direct3D11CaptureFramePool sender, object args) => ready.TrySetResult();
        pool.FrameArrived += Arrived;
        try
        {
            session.StartCapture();
            await ready.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            using var frame = pool.TryGetNextFrame() ?? throw new InvalidOperationException();
            if (frame.ContentSize.Width != size.Width || frame.ContentSize.Height != size.Height)
                throw new InvalidOperationException();
            using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore)
                .AsTask(timeout.Token).ConfigureAwait(false);
            if (bitmap.BitmapPixelFormat != BitmapPixelFormat.Bgra8 || bitmap.PixelWidth != size.Width || bitmap.PixelHeight != size.Height)
                throw new InvalidOperationException();
            byte[] pixels = new byte[CapturedFrame.ByteCount(bounds)];
            var buffer = new global::Windows.Storage.Streams.Buffer((uint)pixels.Length);
            bitmap.CopyToBuffer(buffer);
            using var reader = DataReader.FromBuffer(buffer);
            reader.ReadBytes(pixels);
            timeout.Token.ThrowIfCancellationRequested();
            return new CapturedFrame(bounds, pixels);
        }
        finally { pool.FrameArrived -= Arrived; }
    }

    private static IDirect3DDevice CreateDevice()
    {
        nint device = 0, context = 0, dxgi = 0, inspectable = 0;
        try
        {
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 1, 0, 0x20, 0, 0, 7, out device, out _, out context));
            var iid = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, in iid, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable));
            return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
        }
        finally
        {
            if (inspectable != 0) Marshal.Release(inspectable);
            if (dxgi != 0) Marshal.Release(dxgi);
            if (context != 0) Marshal.Release(context);
            if (device != 0) Marshal.Release(device);
        }
    }

    [ComImport, Guid("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICaptureInterop
    {
        [PreserveSig] int CreateForWindow(nint window, in Guid iid, out nint item);
        [PreserveSig] int CreateForMonitor(nint monitor, in Guid iid, out nint item);
    }

    private static GraphicsCaptureItem Item(nint monitor)
    {
        var factory = GraphicsCaptureItem.As<ICaptureInterop>();
        Guid iid = new("79c3f95b-31f7-4ec2-a464-632ef5d30760");
        Marshal.ThrowExceptionForHR(factory.CreateForMonitor(monitor, in iid, out var ptr));
        try { return MarshalInspectable<GraphicsCaptureItem>.FromAbi(ptr); }
        finally { Marshal.Release(ptr); }
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(nint adapter, uint type, nint software, uint flags, nint levels,
        uint count, uint sdk, out nint device, out int level, out nint context);
    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint device, out nint result);
}
