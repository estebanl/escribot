namespace Escribot.Api.Ai;

/// <summary>
/// What one HTTP request has done with the platform's AI keys: how many calls it sent to a
/// provider, how many quota units those calls stored as usage, and how many they added to
/// the Free daily counter. Registered per request, so <see cref="AiCompletionService"/>
/// counts and <see cref="AiAccessGuard"/> reads the same instance.
/// </summary>
/// <remarks>
/// A provider bills a call whether or not Escribot can use the answer: it may time out, be
/// cut off when the browser leaves, fail to parse, or fail outright. Those calls record no
/// quota unit of their own, so when the request ends <see cref="AiAccessGuard"/> charges any
/// unit the request was admitted for but did not record. A unit counts as recorded only once
/// its write succeeded, and the usage record and the daily counter are tracked apart, so a
/// failed write of either is made up for, and neither is counted twice. A request that never
/// reached a provider is not charged.
/// </remarks>
public sealed class AiRequestMeter
{
    private int _platformCalls;
    private int _recordedUnits;
    private int _dailyCountedUnits;

    /// <summary>Calls sent to a provider on a platform key.</summary>
    public int PlatformCalls => Volatile.Read(ref _platformCalls);

    /// <summary>Billable usage records stored for calls on a platform key.</summary>
    public int RecordedUnits => Volatile.Read(ref _recordedUnits);

    /// <summary>Increments of the Free daily counter made for calls on a platform key.</summary>
    public int DailyCountedUnits => Volatile.Read(ref _dailyCountedUnits);

    public void PlatformCallSent() => Interlocked.Increment(ref _platformCalls);

    /// <summary>Call after a billable usage record was stored.</summary>
    public void UnitRecorded() => Interlocked.Increment(ref _recordedUnits);

    /// <summary>Call after the Free daily counter was incremented.</summary>
    public void DailyUnitCounted() => Interlocked.Increment(ref _dailyCountedUnits);
}
