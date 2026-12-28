using System;
using System.Threading;
using System.Threading.Tasks;

namespace Browser.Core.Utilities;

public sealed class Debouncer : IDisposable
{
    private readonly TimeSpan _delay;
    private CancellationTokenSource? _cts;
    private readonly object _lock = new();

    public Debouncer(TimeSpan delay)
    {
        _delay = delay;
    }

    public void Schedule(Func<Task> action)
    {
        CancellationToken token;
        lock (_lock)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            token = _cts.Token;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(_delay, token);
                if (!token.IsCancellationRequested)
                {
                    await action();
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        }
    }
}
