using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App;
using Pinora.App.Presentation;
using Xunit;

namespace Pinora.Windows.Tests;
public class ReviewViews
{
    [Fact]
    public Task RenderViews() => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
        var app = new PinoraApplication();
        app.InitializeComponent();
        void Render(FrameworkElement w, string name)
        {
            w.UpdateLayout();
            var visual = w is Window window ? (FrameworkElement)window.Content : w;
            var b = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            b.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(b));
            using var stream = File.Create(Path.Combine(Environment.GetEnvironmentVariable("REVIEW_DIR")!,name+".png"));
            encoder.Save(stream);
        }
        var sample = BitmapSource.Create(480,240,96,96,PixelFormats.Bgra32,null,new byte[480*240*4],480*4);
        var editor = new EditorWindow(sample,(_,_,_)=>Task.FromResult(false));
        editor.Show();
        Render(editor,"editor");
        editor.Close();
        var overlay = new OverlayWindow(new(0,0,780,360),sample) {Width=780,Height=360};
        overlay.Show();
        overlay.RenderSelection(new(20,10,650,220));
        overlay.ShowActions(new(20,10,650,220));
        Render(overlay,"overlay");
        overlay.Close();
        var pin = new PinWindow(sample,new PinWindows(),null,480*240);
        pin.Show();
        pin.ContextMenu!.IsOpen = true;
        Render(pin.ContextMenu,"pin");
        pin.ContextMenu.IsOpen = false;
        pin.Close();
        Action noop = () => {};
        using var tray = new TrayIcon(noop,noop,0,settings:noop,cancel:noop,hidePins:noop,showPins:noop,gather:noop,board:noop,import:_=>{},recent:noop,translate:noop,graphics:noop);
        tray.Menu.Show(30,30);
        using var bmp = new System.Drawing.Bitmap(tray.Menu.Width,tray.Menu.Height);
        tray.Menu.DrawToBitmap(bmp,new System.Drawing.Rectangle(0,0,bmp.Width,bmp.Height));
        bmp.Save(Path.Combine(Environment.GetEnvironmentVariable("REVIEW_DIR")!,"tray.png"),System.Drawing.Imaging.ImageFormat.Png);
        tray.Menu.Close();
    });
}
