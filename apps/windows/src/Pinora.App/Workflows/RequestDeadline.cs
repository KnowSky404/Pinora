using System;
using System.Threading;
using System.Threading.Tasks;

namespace Pinora.App.Workflows;

internal static class RequestDeadline
{
    internal static readonly TimeSpan Model = TimeSpan.FromSeconds(50);
    internal static readonly TimeSpan Upload = TimeSpan.FromSeconds(45);

    // Start after consent, before encoding or reading credentials. Never detach a mutable upload
    // while it can still transition from unsubmitted to submitted.
    internal static async Task<T> Run<T>(Func<CancellationToken, Task<T>> operation,
        CancellationToken caller, TimeSpan timeout, bool waitForSubmission = false)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(caller);
        deadline.CancelAfter(timeout);
        var token = deadline.Token;
        try
        {
            var work = Task.Run(() => operation(token), token);
            var result = await (waitForSubmission ? work : work.WaitAsync(token)).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (Exception) when (caller.IsCancellationRequested)
        {
            throw new OperationCanceledException(caller);
        }
        catch (Exception) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }
}
