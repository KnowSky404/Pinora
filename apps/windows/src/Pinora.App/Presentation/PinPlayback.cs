using System;
using System.Windows.Controls;
using System.Windows.Threading;
using Pinora.App.Workflows;

namespace Pinora.App.Presentation;

internal sealed class PinPlayback(Animation animation, Image image)
{
    private readonly DispatcherTimer timer = new();
    private int index;
    private int passes;
    private double speed = 1;
    private bool paused;
    private bool finished;
    private bool visible;

    public void Attach(PinWindow window)
    {
        timer.Tick += (_, _) => Advance();
        window.IsVisibleChanged += (_, _) =>
        {
            visible = window.IsVisible;
            Schedule();
        };
        window.Closed += (_, _) =>
        {
            visible = false;
            timer.Stop();
        };
    }

    public void Toggle()
    {
        if (finished)
        {
            finished = false;
            passes = index = 0;
            image.Source = animation.Frames[0];
            paused = false;
        }
        else
            paused = !paused;
        Schedule();
    }

    public void Speed(double factor)
    {
        speed = factor;
        Schedule();
    }

    private void Advance()
    {
        if (paused || !visible || finished)
            return;
        if (index == animation.Frames.Length - 1)
        {
            if (animation.Plan.Repeat is { } repeats && passes >= repeats)
            {
                finished = true;
                timer.Stop();
                return;
            }
            passes++;
            index = 0;
        }
        else
            index++;
        image.Source = animation.Frames[index];
        Schedule();
    }

    private void Schedule()
    {
        timer.Stop();
        if (!visible || paused || finished)
            return;
        int delay = animation.Plan.Frames[index].Delay;
        timer.Interval = TimeSpan.FromMilliseconds(Math.Max(16, (delay < 20 ? 100 : delay) / speed));
        timer.Start();
    }
}
