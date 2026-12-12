using System;
using System.Threading;
using System.Threading.Tasks;

namespace Soenneker.Utils.Retry;

/// <summary>Reusable retry settings. Each call has an independent retry budget.</summary>
public sealed class RetryPolicy
{
    /// <summary>Creates a policy allowing up to <paramref name="maxRetries"/> additional attempts after the initial call.</summary>
    public RetryPolicy(int maxRetries = 3, Backoff? backoff = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxRetries);
        MaxRetries = maxRetries;
        Backoff = backoff ?? Backoff.Default;
    }

    /// <summary>Maximum number of additional attempts.</summary>
    public int MaxRetries { get; }

    /// <summary>Delay strategy between attempts.</summary>
    public Backoff Backoff { get; }

    /// <summary>Filters failures. By default all exceptions except cancellation are eligible.</summary>
    public Func<Exception, bool>? ShouldRetry { get; init; }

    /// <summary>Called before each scheduled retry. Errors from this callback propagate immediately.</summary>
    public Func<RetryEvent, ValueTask>? OnRetry { get; init; }

    /// <summary>Runs an operation and passes the cancellation token to every attempt.</summary>
    public async ValueTask RunAsync(Func<CancellationToken, ValueTask> operation, CancellationToken cancellationToken = default, string? operationKey = null)
    {
        ArgumentNullException.ThrowIfNull(operation);
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await operation(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Exception ex)
            {
                if (!CanRetry(ex, attempt, cancellationToken))
                    throw;

                await WaitAsync(attempt, ex, cancellationToken, operationKey).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Runs until the result is accepted or the retry budget runs out. The last result or exception is preserved.</summary>
    public async ValueTask<T> RunAsync<T>(Func<CancellationToken, ValueTask<T>> operation, CancellationToken cancellationToken = default,
        Func<T, bool>? retryIf = null, string? operationKey = null)
    {
        ArgumentNullException.ThrowIfNull(operation);
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            T result;
            try
            {
                result = await operation(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (!CanRetry(ex, attempt, cancellationToken))
                    throw;

                await WaitAsync(attempt, ex, cancellationToken, operationKey).ConfigureAwait(false);
                continue;
            }

            if (retryIf is null || attempt == MaxRetries || !retryIf(result))
                return result;

            await WaitAsync(attempt, null, cancellationToken, operationKey).ConfigureAwait(false);
        }
    }

    private async ValueTask WaitAsync(int attempt, Exception? failure, CancellationToken token, string? key)
    {
        token.ThrowIfCancellationRequested();
        TimeSpan delay = Backoff.GetDelay(attempt + 1);
        if (OnRetry is not null)
            await OnRetry(new RetryEvent(attempt, delay, failure, new RetryContext(token, key))).ConfigureAwait(false);

        if (delay > TimeSpan.Zero)
            await Task.Delay(delay, token).ConfigureAwait(false);
    }

    /// <summary>Runs a synchronous action, waiting on the calling thread between attempts.</summary>
    public void Run(Action operation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                operation();
                return;
            }
            catch (Exception ex)
            {
                if (!CanRetry(ex, attempt, cancellationToken))
                    throw;

                Wait(attempt, ex, cancellationToken);
            }
        }
    }

    /// <summary>Runs a synchronous operation. Returns the last result if the retry budget runs out.</summary>
    public T Run<T>(Func<T> operation, CancellationToken cancellationToken = default, Func<T, bool>? retryIf = null)
    {
        ArgumentNullException.ThrowIfNull(operation);
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            T result;
            try
            {
                result = operation();
            }
            catch (Exception ex)
            {
                if (!CanRetry(ex, attempt, cancellationToken))
                    throw;

                Wait(attempt, ex, cancellationToken);
                continue;
            }

            if (retryIf is null || attempt == MaxRetries || !retryIf(result))
                return result;

            Wait(attempt, null, cancellationToken);
        }
    }

    private void Wait(int attempt, Exception? failure, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        TimeSpan delay = Backoff.GetDelay(attempt + 1);
        if (OnRetry is not null)
        {
            var notification = new RetryEvent(attempt, delay, failure, new RetryContext(token));
            if (SynchronizationContext.Current is null && TaskScheduler.Current == TaskScheduler.Default)
                OnRetry(notification).AsTask().GetAwaiter().GetResult();
            else
                InvokeOffContext(notification, token);
        }

        if (delay > TimeSpan.Zero)
            Task.Delay(delay, token).GetAwaiter().GetResult();
    }

    // Keep the callback off a blocked caller's synchronization context or custom scheduler.
    private void InvokeOffContext(RetryEvent notification, CancellationToken token) =>
        Task.Run(() => OnRetry!(notification).AsTask(), token).GetAwaiter().GetResult();

    private bool CanRetry(Exception exception, int attempt, CancellationToken token) =>
        attempt < MaxRetries && !token.IsCancellationRequested && exception is not OperationCanceledException && (ShouldRetry?.Invoke(exception) ?? true);
}
