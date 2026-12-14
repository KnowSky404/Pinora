namespace Pinora.Core;

public enum ScrollDecision { Advance, Wait, Pause }

/// <summary>One wheel request at a time. A static page may be at its end or still loading.</summary>
public sealed class ScrollPacer
{
    private int pending;

    public ScrollDecision Observe(ScrollStep step)
    {
        if (step is not (ScrollStep.Added or ScrollStep.Unchanged))
            return ScrollDecision.Pause;
        if (pending != 0 && step == ScrollStep.Unchanged)
            return ++pending >= 4 ? ScrollDecision.Pause : ScrollDecision.Wait;
        pending = 1;
        return ScrollDecision.Advance;
    }
}
