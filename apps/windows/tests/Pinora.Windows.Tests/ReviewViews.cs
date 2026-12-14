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
        Application.ResourceAssembly = typeof(PinoraApplication).Assembly;
        var app = new PinoraApplication();
        app.InitializeComponent();
        void Render(Window w, string name)
        {
            w.UpdateLayout();
            var visual = (FrameworkElement)w.Content;
            var b = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            b.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(b));
            using var stream = File.Create(Path.Combine(Environment.GetEnvironmentVariable("REVIEW_DIR")!,name+".png"));
            encoder.Save(stream);
        }
        var settings = new PreferencesWindow(new(), _=>{});
        settings.Show();
        Render(settings,"capture");
        settings.Navigation.SelectedIndex=1;
        Render(settings,"output");
        settings.Close();
        var sample = BitmapSource.Create(480,240,96,96,PixelFormats.Bgra32,null,new byte[480*240*4],480*4);
        var editor = new EditorWindow(sample,(_,_,_)=>Task.FromResult(false));
        editor.Show();
        Render(editor,"editor");
        editor.Close();
    });
}
