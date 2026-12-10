namespace Escribot.Api.Ai;

/// <summary>
/// What one HTTP request has done with the platform's AI keys: how many calls it sent to a
/// provider, and how many quota units those calls recorded. Registered per request, so
/// <see cref="AiCompletionService"/> counts and <see cref="AiAccessGuard"/> reads the same instance.
/// </summary>
/// <remarks>
/// A provider bills a call whether or not Escribot can use the answer: it may time out, be
/// cut off when the browser leaves, fail to parse, or fail outright. Those calls record no
/// quota unit of their own, so when the request ends <see cref="AiAccessGuard"/> charges any
/// unit the request was admitted for but did not record. A request that never reached a
/// provider is not charged.
/// </remarks>
public sealed class AiRequestMeter
{
    private int _platformCalls;
    private int _billedUnits;

    /// <summary>Calls sent to a provider on a platform key.</summary>
    public int PlatformCalls => Volatile.Read(ref _platformCalls);

    /// <summary>Quota units recorded by successful calls on a platform key.</summary>
    public int BilledUnits => Volatile.Read(ref _billedUnits);

    public void PlatformCallSent() => Interlocked.Increment(ref _platformCalls);

    public void UnitBilled() => Interlocked.Increment(ref _billedUnits);
}
