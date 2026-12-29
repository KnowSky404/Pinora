using System.Diagnostics;
using System.Windows.Threading;
using Xunit;

namespace Pinora.Windows.Tests;

internal static class StaThread
{
    internal static void Until(Func<bool> condition)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(5), "Timed out waiting for the UI condition after 5 seconds.");
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }
    }

    public static Task Run(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Thread thread = new(() =>
        {
            try
            {
                try { action(); }
                finally
                {
                    // Release WPF resources on their owning thread before the next test starts.
                    Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
                }
                completion.SetResult();
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
