using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pinora.App.Presentation;

internal sealed class ScrollReview : Window
{
    private readonly Action? restrictCapture;
    private readonly Action ensureVisible;
    private readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(50) };
    internal Button ContinueReview { get; } = new()
    {
        Visibility = Visibility.Collapsed,
        Content = Ui.Chinese ? "10 秒后将放弃长图，点击继续编辑" : "Capture discarded in 10 seconds. Continue editing"
    };

    internal bool FinishOnly()
    {
        if (restrictCapture == null) return false;
        restrictCapture();
        ensureVisible();
        return true;
    }

    internal void ResetIdle()
    {
        idle.Stop();
        ContinueReview.Visibility = Visibility.Collapsed;
        idle.Interval = TimeSpan.FromSeconds(50);
        if (IsVisible) idle.Start();
    }

    internal void IdleElapsed()
    {
        if (ContinueReview.Visibility == Visibility.Visible)
        {
            Close();
            return;
        }
        ContinueReview.Visibility = Visibility.Visible;
        idle.Interval = TimeSpan.FromSeconds(10);
    }

    public int FixedTop { get; private set; }
    public int FixedBottom { get; private set; }
    public bool Tolerant { get; private set; }
    internal ComboBox Speed { get; } = new() { MinWidth = 90, Margin = new Thickness(3) };
    internal int WheelDelay => Speed.SelectedIndex switch { 0 => 640, 2 => 200, _ => 320 };
    public int AutoDirection { get; private set; }
    public bool Undo { get; private set; }
    public bool Resume { get; private set; }
    public Int32Rect? Crop { get; private set; }

    public ScrollReview(BitmapSource preview, int frames, string message, bool allowed, bool setup = false, int direction = 0, int undoCount = 0, int speed = 1)
    {
        SetResourceReference(StyleProperty, "Dialog");
        ensureVisible = DialogLayout.Track(this);
        Title = Ui.PinoraScrollCapture;
        Width = 540;
        Height = 620;
        MinWidth = 380;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        string summary = $"{preview.PixelWidth} × {preview.PixelHeight} px · {frames} " + (Ui.Chinese ? "帧" : "frame(s)");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
            Text = summary + "\n" + message };
        var help = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
            Text = allowed ? Ui.CaptureHidesThisWindowForUp + Ui.UseTheCaptureShortcutToPause :
                frames > 1 ? (Ui.Chinese ? "可裁剪或编辑已有长图。" : "Trim or edit the current capture.") :
                (Ui.Chinese ? "未能拼接第二帧，请重新截图。" : "No second frame was joined. Start a new capture.") };
        var picture = new Image { Source = preview, Stretch = Stretch.Uniform };
        var controls = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var trim = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 4) };
        var top = new TextBox { Width = 60, Text = "0", MaxLength = 5 };
        var bottom = new TextBox { Width = 60, Text = "0", MaxLength = 5 };
        trim.Children.Add(new Label { Content = Ui.TrimTopPx, Target = top });
        trim.Children.Add(top);
        trim.Children.Add(new Label { Content = Ui.BottomPx, Target = bottom });
        trim.Children.Add(bottom);
        var options = new WrapPanel { Visibility = setup ? Visibility.Visible : Visibility.Collapsed };
        var header = new TextBox { Width = 45, MaxLength = 5, Text = "0" };
        var footer = new TextBox { Width = 45, MaxLength = 5, Text = "0" };
        var tolerate = new CheckBox { Content = Ui.AllowSmallChanges, VerticalAlignment = VerticalAlignment.Center };
        options.Children.Add(new Label { Content = Ui.FixedTop, Target = header });
        options.Children.Add(header);
        options.Children.Add(new Label { Content = Ui.FixedBottom, Target = footer });
        options.Children.Add(footer);
        options.Children.Add(tolerate);
        trim.Visibility = frames > 1 ? Visibility.Visible : Visibility.Collapsed;
        var mode = new ComboBox { MinWidth = 110, Margin = new Thickness(3), SelectedIndex = 0,
            IsEnabled = allowed };
        mode.Items.Add(Ui.Chinese ? "手动滚动" : "Manual scroll");
        if (direction >= 0) mode.Items.Add(Ui.Chinese ? "自动向下" : "Auto down");
        if (direction <= 0) mode.Items.Add(Ui.Chinese ? "自动向上" : "Auto up");
        mode.SelectedIndex = 0;
        controls.Children.Add(mode);
        Speed.ItemsSource = Ui.Chinese ? new[] { "慢速", "标准", "快速" } : new[] { "Slow", "Normal", "Fast" };
        Speed.SelectedIndex = speed;
        Speed.IsEnabled = false;
        var pace = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Visibility = allowed ? Visibility.Visible : Visibility.Collapsed };
        pace.Children.Add(new Label { Content = Ui.Chinese ? "自动滚动速度" : "Auto-scroll speed", Target = Speed });
        pace.Children.Add(Speed);
        var undo = new Button();
        void UpdateUndo()
        {
            undo.Content = Ui.Chinese ? $"撤销拼接（剩余 {undoCount}）" : $"Undo join ({undoCount} left)";
            undo.IsEnabled = undoCount > 0;
            undo.Visibility = undoCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdateUndo();
        undo.Click += (_, _) =>
        {
            if (undoCount <= 0) return;
            Undo = true;
            DialogResult = true;
        };
        var record = new Button { Content = Ui.CaptureS, IsEnabled = allowed };
        var edit = new Button { Content = Ui.ReviewInEditor, IsEnabled = frames > 1 };
        var cancel = new Button { Content = Ui.Cancel, IsCancel = true };
        foreach (var button in new[] { record, undo, edit, cancel })
        {
            button.Padding = new Thickness(10, 5, 10, 5);
            button.Margin = new Thickness(3);
            controls.Children.Add(button);
        }

        if (frames > 1)
            restrictCapture = () =>
            {
                if (record.Visibility == Visibility.Collapsed) return;
                allowed = false;
                undoCount = Math.Min(undoCount, frames - 2);
                UpdateUndo();
                record.IsEnabled = mode.IsEnabled = Speed.IsEnabled = false;
                record.Visibility = mode.Visibility = pace.Visibility = options.Visibility = Visibility.Collapsed;
                status.Text = summary;
                help.Text = Ui.Chinese
                    ? "显示布局已更改，无法继续滚动。可裁剪或编辑长图。空闲 60 秒后关闭预览。"
                    : "The display changed. Scrolling cannot resume. You can trim or edit. Review closes after 60 idle seconds.";
            };

        record.Click += (_, _) =>
        {
            if (!allowed) return;
            if (setup)
            {
                if (TryTrim(preview, header.Text, footer.Text) is not { Height: >= 32 } middle)
                {
                    status.Text = Ui.LeaveAtLeastScrollingRowsBetween;
                    return;
                }
                FixedTop = middle.Y;
                FixedBottom = preview.PixelHeight - middle.Y - middle.Height;
                Tolerant = tolerate.IsChecked == true;
            }
            AutoDirection = mode.SelectedIndex <= 0 ? 0 :
                direction < 0 || mode.SelectedIndex == 2 ? -1 : 1;
            Resume = true;
            DialogResult = true;
        };
        edit.Click += (_, _) =>
        {
            if (frames < 2) return;
            if (TryTrim(preview, top.Text, bottom.Text) is not { } area)
            {
                status.Text = Ui.TrimMustLeaveAtLeastOne;
                return;
            }
            Crop = area;
            DialogResult = true;
        };
        DockPanel.SetDock(ContinueReview, Dock.Top);
        DockPanel.SetDock(status, Dock.Top);
        DockPanel.SetDock(help, Dock.Top);
        DockPanel.SetDock(controls, Dock.Bottom);
        DockPanel.SetDock(pace, Dock.Bottom);
        DockPanel.SetDock(trim, Dock.Bottom);
        DockPanel.SetDock(options, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(14), Children = { status, ContinueReview, help, controls, pace, trim, options, picture } };

        idle.Tick += (_, _) => IdleElapsed();
        Loaded += (_, _) => ResetIdle();
        Closed += (_, _) => idle.Stop();
        PreviewKeyDown += (_, _) => ResetIdle();
        PreviewMouseDown += (_, _) => ResetIdle();
        PreviewMouseWheel += (_, _) => ResetIdle();
        ContinueReview.Click += (_, _) => ResetIdle();
        foreach (var input in new[] { top, bottom, header, footer })
            input.TextChanged += (_, _) => ResetIdle();
        mode.SelectionChanged += (_, _) =>
        {
            Speed.IsEnabled = allowed && mode.SelectedIndex > 0;
            if (allowed) ResetIdle();
        };
        Speed.SelectionChanged += (_, _) => { if (allowed) ResetIdle(); };
    }

    internal static Int32Rect? TryTrim(BitmapSource preview, string top, string bottom)
    {
        if (!int.TryParse(top, out int a) || !int.TryParse(bottom, out int b) || a < 0 || b < 0 ||
            (long)a + b >= preview.PixelHeight)
            return null;
        return new Int32Rect(0, a, preview.PixelWidth, preview.PixelHeight - a - b);
    }
}
