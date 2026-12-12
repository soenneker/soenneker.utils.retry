using System;

namespace Soenneker.Utils.Retry;

/// <summary>Describes a failed attempt for which a retry is scheduled.</summary>
/// <param name="AttemptNumber">Zero-based index of the failed attempt.</param>
/// <param name="Delay">Wait before the next attempt.</param>
/// <param name="Exception">Failure, or null when a result predicate matched.</param>
/// <param name="Context">State for this execution.</param>
public readonly record struct RetryEvent(int AttemptNumber, TimeSpan Delay, Exception? Exception, RetryContext Context);
