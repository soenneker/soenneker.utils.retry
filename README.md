[![](https://img.shields.io/nuget/v/soenneker.utils.retry.svg?style=for-the-badge)](https://www.nuget.org/packages/soenneker.utils.retry/)
[![](https://img.shields.io/github/actions/workflow/status/soenneker/soenneker.utils.retry/build-and-test.yml?style=for-the-badge)](https://github.com/soenneker/soenneker.utils.retry/actions/workflows/build-and-test.yml)
[![](https://img.shields.io/nuget/dt/soenneker.utils.retry.svg?style=for-the-badge)](https://www.nuget.org/packages/soenneker.utils.retry/)
[![](https://img.shields.io/github/actions/workflow/status/soenneker/soenneker.utils.retry/codeql.yml?style=for-the-badge)](https://github.com/soenneker/soenneker.utils.retry/actions/workflows/codeql.yml)

# ![](https://user-images.githubusercontent.com/4441470/224455560-91ed3ee7-f510-4041-a8d2-3fc093025112.png) Soenneker.Utils.Retry
### Reusable retry policies for synchronous and asynchronous operations with configurable backoff, jitter and cancellation.

## Installation

```
dotnet add package Soenneker.Utils.Retry
```

## Retry transient failures

```csharp
using Soenneker.Utils.Retry;

var policy = new RetryPolicy(maxRetries: 3, backoff: Backoff.Exponential(TimeSpan.FromMilliseconds(250), jitter: Jitter.Equal))
{
    ShouldRetry = static ex => ex is TimeoutException or HttpRequestException { StatusCode: HttpStatusCode.ServiceUnavailable },
    OnRetry = static retry =>
    {
        Console.WriteLine($"{retry.Context.OperationKey} retry {retry.AttemptNumber + 1} in {retry.Delay}");
        return default;
    }
};

string body = await policy.RunAsync(async ct => await client.GetStringAsync(uri, ct), cancellationToken, operationKey: "Fetch");
```

Three retries allow four calls including the initial attempt. By default, any exception except cancellation is eligible. Set `ShouldRetry` to limit retries to transient failures. The last exception propagates if all attempts fail. Cancellation interrupts the wait.

Reuse the same policy across calls. Each call has its own retry budget. Only retry operations that are safe to repeat.

## Retry a missing result

```csharp
string? value = await policy.RunAsync(ct => FindAsync(id, ct), cancellationToken, retryIf: static value => value is null);
```

Use `Run` for synchronous operations. Both methods return the final result even if it still matches the predicate. Custom delays receive a one-based retry number. The callback receives a zero-based attempt index and runs before the delay.

## Benchmarks

Run the comparison against Kevlar from the repository root.

```sh
dotnet run -c Release --project benchmarks/Soenneker.Utils.Retry.Benchmarks -- --filter "*" --job short --iterationTime 300
```

The benchmarks reuse policies with three retries and no delay. They measure policy overhead, including allocations, separately from network latency.
