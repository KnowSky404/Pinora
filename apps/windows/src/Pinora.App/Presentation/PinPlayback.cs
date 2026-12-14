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
    private static readonly double[] Rates = [.25, .5, .75, 1, 1.25, 1.5, 2, 3, 4];
    private int rateIndex = 3;
    internal double Rate => Rates[rateIndex];
    internal int Frame => index;
    internal bool Paused => paused;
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
        int next = Array.IndexOf(Rates, factor);
        if (next < 0) throw new ArgumentOutOfRangeException(nameof(factor));
        rateIndex = next;
        Schedule();
    }

    internal void ChangeRate(int direction)
    {
        rateIndex = Math.Clamp(rateIndex + Math.Sign(direction), 0, Rates.Length - 1);
        Schedule();
    }

    internal void Step(int direction)
    {
        paused = true;
        finished = false;
        passes = 0;
        index = (index + Math.Sign(direction) + animation.Frames.Length) % animation.Frames.Length;
        image.Source = animation.Frames[index];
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
        timer.Interval = TimeSpan.FromMilliseconds(Math.Max(16, (delay < 20 ? 100 : delay) / Rate));
        timer.Start();
    }
}
