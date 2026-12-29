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
    private bool paused;
    private bool finished;
    private bool visible;
    private bool held;
    private Action? detach;

    private bool CanPlay => visible && !held && !paused && !finished;
    internal Animation Source => animation;
    internal double Rate => Rates[rateIndex];
    internal int Frame => index;
    internal bool Paused => paused;
    internal bool Finished => finished;
    internal bool Scheduled => timer.IsEnabled;

    public void Detach() => detach?.Invoke();

    internal void Hold(bool held)
    {
        if (this.held == held) return;
        this.held = held;
        Schedule();
    }

    public void Attach(PinWindow window)
    {
        timer.Tick += (_, _) => Advance();
        void UpdateVisibility()
        {
            visible = window.IsVisible && window.WindowState != System.Windows.WindowState.Minimized;
            Schedule();
        }
        void VisibilityChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e) => UpdateVisibility();
        void StateChanged(object? sender, EventArgs e) => UpdateVisibility();
        window.IsVisibleChanged += VisibilityChanged;
        window.StateChanged += StateChanged;
        void Stop(object? sender, EventArgs args)
        {
            window.Closed -= Stop;
            window.IsVisibleChanged -= VisibilityChanged;
            window.StateChanged -= StateChanged;
            visible = false;
            timer.Stop();
        }
        window.Closed += Stop;
        detach = () => Stop(null, EventArgs.Empty);
        UpdateVisibility();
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
        if (!CanPlay)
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
        if (!CanPlay)
            return;
        int delay = animation.Plan.Frames[index].Delay;
        timer.Interval = TimeSpan.FromMilliseconds(Math.Max(16, (delay < 20 ? 100 : delay) / Rate));
        timer.Start();
    }
}
