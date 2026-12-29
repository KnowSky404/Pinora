using System.Windows.Threading;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class StaThreadTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompletionIncludesDispatcherShutdownEvenWhenAnActionThrows(bool fail)
    {
        Dispatcher? owned = null;
        var failure = new InvalidOperationException();
        var task = StaThread.Run(() =>
        {
            owned = Dispatcher.CurrentDispatcher;
            if (fail) throw failure;
        });
        if (fail) Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => task));
        else await task;
        Assert.NotNull(owned);
        Assert.True(owned.HasShutdownFinished);
    }
}
