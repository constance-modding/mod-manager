namespace Manager.Core;

public interface IGameMutationLock
{
    Task<IGameMutationLease> AcquireAsync(CancellationToken cancellationToken = default);
}

public interface IGameMutationLease : IAsyncDisposable
{
}

public sealed class GameMutationLock : IGameMutationLock
{
    public static GameMutationLock Shared { get; } = new();

    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async Task<IGameMutationLease> AcquireAsync(CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Lease(_semaphore);
    }

    private sealed class Lease(SemaphoreSlim semaphore) : IGameMutationLease
    {
        private int _released;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                semaphore.Release();
            }

            return ValueTask.CompletedTask;
        }
    }
}