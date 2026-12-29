using System.Windows.Threading;

namespace Pinora.Windows.Tests;

internal static class StaThread
{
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
