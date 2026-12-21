using System;

namespace Soenneker.Utils.Retry;

internal sealed class BackoffSchedule(TimeSpan baseDelay, double factor = 0, TimeSpan cap = default, Jitter jitter = Jitter.None)
{
    internal TimeSpan GetDelay(int attempt)
    {
        // Exponential factors are always at least one.
        if (factor == 0)
            return baseDelay;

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
    }
}
