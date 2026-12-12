using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Soenneker.Utils.Retry.Tests;

public sealed class RetryPolicyTests
{
    [Test]
    public async Task Exhaustion_preserves_last_exception_and_attempt_numbers()
    {
        var attempts = 0;
        var retries = new List<int>();
        var delays = new List<int>();
        var final = new InvalidOperationException();
        var policy = new RetryPolicy(5, Backoff.Custom(number =>
        {
            delays.Add(number);
            return TimeSpan.Zero;
        }))
        {
            OnRetry = retry =>
            {
                retries.Add(retry.AttemptNumber);
                return default;
            }
        };

        InvalidOperationException? thrown = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await policy.RunAsync(_ => ValueTask.FromException(++attempts == 6 ? final : new InvalidOperationException())));

        await Assert.That(thrown).IsSameReferenceAs(final);
        await Assert.That(attempts).IsEqualTo(6);
        await Assert.That(retries).IsEquivalentTo([0, 1, 2, 3, 4]);
        await Assert.That(delays).IsEquivalentTo([1, 2, 3, 4, 5]);
    }

    [Test]
    public async Task Typed_policy_handles_both_exceptions_and_null_results()
    {
        var policy = new RetryPolicy(2, Backoff.None) { ShouldRetry = static ex => ex is TimeoutException };
        var calls = 0;
        string? result = await policy.RunAsync<string?>(async _ =>
        {
            await Task.Yield();
            return ++calls switch
            {
                1 => throw new TimeoutException(),
                2 => null,
                _ => "done"
            };
        }, retryIf: static value => value is null);

        await Assert.That(result).IsEqualTo("done");
        await Assert.That(policy.Run(() => (string?)null, retryIf: static value => value is null)).IsNull();
    }

    [Test]
    public async Task Only_matching_exceptions_are_retried()
    {
        var policy = new RetryPolicy(5, Backoff.None)
        {
            ShouldRetry = static ex => ex is TimeoutException or InvalidOperationException { Message: "busy" }
        };
        var calls = 0;
        Assert.Throws<InvalidOperationException>(() => policy.Run(() =>
        {
            if (++calls == 1)
                throw new TimeoutException();

            throw new InvalidOperationException(calls == 2 ? "busy" : "permanent");
        }));
        await Assert.That(calls).IsEqualTo(3);
    }

    [Test]
    public async Task Precancelled_call_and_operation_cancellation_do_not_retry()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var calls = 0;
        var policy = new RetryPolicy(3, Backoff.None);
        ValueTask Operation(CancellationToken token)
        {
            calls++;
            throw new OperationCanceledException(token);
        }

        await Assert.ThrowsAsync<OperationCanceledException>(async () => await policy.RunAsync(Operation, source.Token));
        await Assert.That(calls).IsZero();
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await policy.RunAsync(Operation));
        await Assert.That(calls).IsEqualTo(1);
    }

    [Test]
    public async Task Cancellation_interrupts_backoff()
    {
        using var source = new CancellationTokenSource();
        var notified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var policy = new RetryPolicy(3, Backoff.Constant(TimeSpan.FromMinutes(1)))
        {
            OnRetry = _ =>
            {
                notified.SetResult();
                return default;
            }
        };

        Task running = policy.RunAsync(token =>
        {
            calls++;
            return ValueTask.FromException(new TimeoutException());
        }, source.Token).AsTask();
        await notified.Task.WaitAsync(TimeSpan.FromSeconds(3));
        source.Cancel();
        await Assert.ThrowsAsync<TaskCanceledException>(() => running.WaitAsync(TimeSpan.FromSeconds(3)));
        await Assert.That(calls).IsEqualTo(1);
    }

    [Test]
    public async Task Concurrent_calls_keep_their_own_context_and_retry_budget()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var notifications = new List<RetryEvent>();
        var policy = new RetryPolicy(1, Backoff.None)
        {
            ShouldRetry = static ex => ex is TimeoutException,
            OnRetry = async retry =>
            {
                notifications.Add(retry);
                await gate.Task;
            }
        };

        async Task Run(string name)
        {
            var calls = 0;
            await policy.RunAsync(_ => ++calls == 1 ? ValueTask.FromException(new TimeoutException()) : default, operationKey: name);
            await Assert.That(calls).IsEqualTo(2);
        }

        Task first = Run("a");
        Task second = Run("b");
        gate.SetResult();
        await Task.WhenAll(first, second);
        await Assert.That(notifications[0].Context.OperationKey).IsEqualTo("a");
        await Assert.That(notifications[1].Context.OperationKey).IsEqualTo("b");
    }

    [Test]
    public async Task Callback_errors_are_not_retried()
    {
        var calls = 0;
        var policy = new RetryPolicy(3, Backoff.None)
        {
            OnRetry = _ => throw new FormatException()
        };

        await Assert.ThrowsAsync<FormatException>(async () => await policy.RunAsync<int>(_ =>
        {
            calls++;
            throw new TimeoutException();
        }));
        await Assert.That(calls).IsEqualTo(1);
    }

    [Test]
    public async Task Exponential_backoff_caps_and_validates_delays()
    {
        Backoff backoff = Backoff.Exponential(TimeSpan.FromSeconds(2), maxDelay: TimeSpan.FromSeconds(5));
        await Assert.That(backoff.GetDelay(1)).IsEqualTo(TimeSpan.FromSeconds(2));
        await Assert.That(backoff.GetDelay(2)).IsEqualTo(TimeSpan.FromSeconds(4));
        await Assert.That(backoff.GetDelay(int.MaxValue)).IsEqualTo(TimeSpan.FromSeconds(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Backoff.Custom(_ => Timeout.InfiniteTimeSpan).GetDelay(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RetryPolicy(-1));
    }

    [Test]
    public async Task Zero_retries_runs_once_and_does_not_request_a_delay()
    {
        var calls = 0;
        var policy = new RetryPolicy(0, Backoff.Custom(_ => throw new FormatException()));
        await Assert.ThrowsAsync<TimeoutException>(async () => await policy.RunAsync<int>(_ =>
        {
            calls++;
            throw new TimeoutException();
        }));
        await Assert.That(calls).IsEqualTo(1);
    }

    [Test]
    public async Task Successful_retry_returns_the_value_and_forwards_the_token()
    {
        using var source = new CancellationTokenSource();
        var calls = 0;
        var policy = new RetryPolicy(1, Backoff.None) { ShouldRetry = static e => e is TimeoutException };
        int value = await policy.RunAsync(token =>
        {
            if (token != source.Token)
                throw new InvalidOperationException();

            return ++calls == 1 ? ValueTask.FromException<int>(new TimeoutException()) : ValueTask.FromResult(42);
        }, source.Token);
        await Assert.That(value).IsEqualTo(42);
        await Assert.That(calls).IsEqualTo(2);
    }

    [Test]
    public async Task Synchronous_retries_wait_for_notification_before_next_attempt()
    {
        var notified = false;
        var policy = new RetryPolicy(1, Backoff.None)
        {
            OnRetry = async _ =>
            {
                await Task.Yield();
                notified = true;
            }
        };
        var calls = 0;
        int result = policy.Run(() => ++calls == 1 ? 0 : notified ? 42 : -1, retryIf: value => value == 0);
        await Assert.That(result).IsEqualTo(42);
        await Assert.That(calls).IsEqualTo(2);
    }
}
