using System.Threading;

namespace Soenneker.Utils.Retry;

/// <summary>State shared by attempts within one execution.</summary>
public readonly record struct RetryContext(CancellationToken CancellationToken, string? OperationKey = null);
