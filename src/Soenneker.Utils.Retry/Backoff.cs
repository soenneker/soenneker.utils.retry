using System;

namespace Soenneker.Utils.Retry;

/// <summary>Calculates the wait before each retry. Retry numbers start at one.</summary>
public sealed class Backoff
{
    private static readonly TimeSpan MaxDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
    private readonly Func<int, TimeSpan> _delay;

    private Backoff(Func<int, TimeSpan> delay) => _delay = delay;

    /// <summary>Retry immediately.</summary>
    public static Backoff None { get; } = new(static _ => TimeSpan.Zero);

    /// <summary>Double a 250 ms delay up to 30 seconds, with equal jitter.</summary>
    public static Backoff Default { get; } = Exponential(TimeSpan.FromMilliseconds(250), maxDelay: TimeSpan.FromSeconds(30), jitter: Jitter.Equal);

    /// <summary>Wait the same interval each time.</summary>
    public static Backoff Constant(TimeSpan delay)
    {
        Validate(delay);
        return new Backoff(_ => delay);
    }

    /// <summary>Multiply the initial delay by the factor after each retry. Apply the cap before jitter.</summary>
    public static Backoff Exponential(TimeSpan baseDelay, double factor = 2, TimeSpan? maxDelay = null, Jitter jitter = Jitter.None)
    {
        Validate(baseDelay);
        TimeSpan cap = maxDelay ?? MaxDelay;
        Validate(cap);
        if (!double.IsFinite(factor) || factor < 1)
            throw new ArgumentOutOfRangeException(nameof(factor));
        if (!Enum.IsDefined(jitter))
            throw new ArgumentOutOfRangeException(nameof(jitter));

        if (baseDelay == TimeSpan.Zero)
            return None;

        return new Backoff(attempt =>
        {
            double scaled = factor == 2
                ? Math.ScaleB(baseDelay.Ticks, attempt - 1)
                : baseDelay.Ticks * Math.Pow(factor, attempt - 1);
            double ticks = Math.Min(cap.Ticks, scaled);
            double scale = jitter switch
            {
                Jitter.Full => Random.Shared.NextDouble(),
                Jitter.Equal => (1 + Random.Shared.NextDouble()) / 2,
                _ => 1
            };
            return TimeSpan.FromTicks((long)(ticks * scale));
        });
    }

    /// <summary>Compute a delay from the one-based retry number.</summary>
    public static Backoff Custom(Func<int, TimeSpan> delay) => new(delay ?? throw new ArgumentNullException(nameof(delay)));

    /// <summary>Get the delay before the specified retry.</summary>
    public TimeSpan GetDelay(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        if (ReferenceEquals(this, None))
            return TimeSpan.Zero;

        TimeSpan delay = _delay(attempt);
        Validate(delay);
        return delay;
    }

    private static void Validate(TimeSpan delay)
    {
        if (delay < TimeSpan.Zero || delay > MaxDelay)
            throw new ArgumentOutOfRangeException(nameof(delay));
    }
}
