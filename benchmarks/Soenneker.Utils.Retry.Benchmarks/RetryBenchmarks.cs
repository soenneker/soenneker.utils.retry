using System;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Soenneker.Utils.Retry.Benchmarks;

[MemoryDiagnoser]
[CategoriesColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class RetryBenchmarks
{
    private readonly Kevlar.Shield _kevlar = Kevlar.Shield.When<TimeoutException>().Retry(3, Kevlar.Backoff.None);
    private readonly Kevlar.Shield<int> _typed = Kevlar.Shield.For<int>().When<TimeoutException>().OrResult(static i => i == 0).Retry(3, Kevlar.Backoff.None);
    private readonly RetryPolicy _policy = new(3, Backoff.None) { ShouldRetry = static ex => ex is TimeoutException };
    private readonly Func<CancellationToken, ValueTask<int>> _failOnce;
    private readonly Func<CancellationToken, ValueTask<int>> _emptyOnce;
    private int _calls;

    public RetryBenchmarks()
    {
        _failOnce = _ => (++_calls & 1) == 1 ? ValueTask.FromException<int>(new TimeoutException()) : ValueTask.FromResult(42);
        _emptyOnce = _ => ValueTask.FromResult(_calls++ & 1);
    }

    private static async ValueTask<int> YieldOnce(CancellationToken token)
    {
        await Task.Yield();
        return 42;
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Yield")]
    public ValueTask<int> KevlarYield() => _kevlar.ExecuteAsync(YieldOnce);

    [Benchmark, BenchmarkCategory("Yield")]
    public ValueTask<int> RetryYield() => _policy.RunAsync(YieldOnce);

    [Benchmark(Baseline = true), BenchmarkCategory("Sync")]
    public int KevlarSync() => _kevlar.Execute(static _ => 42);

    [Benchmark, BenchmarkCategory("Sync")]
    public int RetrySync() => _policy.Run(static () => 42);

    [Benchmark(Baseline = true), BenchmarkCategory("Async")]
    public ValueTask<int> KevlarAsync() => _kevlar.ExecuteAsync(static _ => ValueTask.FromResult(42));

    [Benchmark, BenchmarkCategory("Async")]
    public ValueTask<int> RetryAsync() => _policy.RunAsync(static _ => ValueTask.FromResult(42));

    [Benchmark(Baseline = true), BenchmarkCategory("Void")]
    public ValueTask KevlarVoid() => _kevlar.ExecuteAsync(static _ => ValueTask.CompletedTask);

    [Benchmark, BenchmarkCategory("Void")]
    public ValueTask RetryVoid() => _policy.RunAsync(static _ => ValueTask.CompletedTask);

    [Benchmark(Baseline = true), BenchmarkCategory("Exception")]
    public ValueTask<int> KevlarException() => _kevlar.ExecuteAsync(_failOnce);

    [Benchmark, BenchmarkCategory("Exception")]
    public ValueTask<int> RetryException() => _policy.RunAsync(_failOnce);

    [Benchmark(Baseline = true), BenchmarkCategory("Result")]
    public ValueTask<int> KevlarResult() => _typed.ExecuteAsync(_emptyOnce);

    [Benchmark, BenchmarkCategory("Result")]
    public ValueTask<int> RetryResult() => _policy.RunAsync(_emptyOnce, retryIf: static i => i == 0);
}
