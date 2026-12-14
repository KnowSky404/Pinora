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
        var sample = new Whiteboard(680,320,false).Create();
        var editor = new EditorWindow(sample,(_,_,_)=>Task.FromResult(false));
        editor.Show();
        var layer = editor.Layer;
        var box = layer.Create(MarkTool.Rectangle,[new(145,95),new(510,206)],Brushes.DodgerBlue,3,"");
        layer.Add(box.Tool,box);
        var mark = layer.Create(MarkTool.Text,[new(205,133)],Brushes.Crimson,5,"双击编辑文字");
        layer.Add(mark.Tool,mark);
        var arrow = layer.Create(MarkTool.Arrow,[new(65,250),new(182,165)], Brushes.SeaGreen,5,"");
        layer.Add(arrow.Tool,arrow);
        ((System.Windows.Controls.RadioButton)editor.Tools.Children[(int)MarkTool.Select]).IsChecked=true;
        editor.SelectAt(new Point(145,130));
        Render(editor,"shape");
        editor.SelectAt(new Point(246,148));
        editor.EditText.Text="标注文字已修改";
        Render(editor,"text");
        editor.ApplyEdit.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Render(editor,"end");
        editor.Close();
    });
}
