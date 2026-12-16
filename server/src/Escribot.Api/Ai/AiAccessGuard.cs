using System.Globalization;
using System.Text.Json.Nodes;
using Escribot.Api.Api;
using Escribot.Api.Auth;
using Escribot.Api.Common;
using Escribot.Api.Data;
using Escribot.Api.Data.Models;

namespace Escribot.Api.Ai;

/// <summary>
/// The answer of <see cref="AiAccessGuard"/>. Dispose it with <c>await using</c> once the
/// request's AI work is over: that charges any quota unit the work did not record (see
/// <see cref="AiRequestMeter"/>) and then releases the in-flight reservation.
/// </summary>
public sealed record AiGuardOutcome(IResult? Blocked, ResolvedAiConfig? Config, IDisposable? Reservation = null) : IDisposable, IAsyncDisposable
{
    /// <summary>Run once when the request ends, before the reservation is released.</summary>
    internal Func<Task>? OnCompleted { get; init; }

    private int _completed;

    public void Dispose() => Reservation?.Dispose();

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (OnCompleted is { } completed && Interlocked.Exchange(ref _completed, 1) == 0)
            {
                await completed();
            }
        }
        finally
        {
            Reservation?.Dispose();
        }
    }
}

/// <summary>
/// Tracks in-flight platform AI quota units per user/month and per day (Free daily cap), so
/// concurrent requests cannot race past monthly quotas or the Free-plan daily cap.
/// </summary>
/// <remarks>
/// A request reserves its units first, then reads stored usage, then checks. The lock only
/// guards the in-memory counts and is never held across I/O. Each reservation remembers how
/// many units were already in flight when it was taken, and checks against stored usage plus
/// those. Of any two admitted requests, the later one therefore counts the earlier one, either
/// while it is in flight or once it has recorded its usage, so admissions never exceed the
/// limit. A request that finishes between another's reserve and read is counted twice, which
/// can only deny, never over-admit. The counts live in this process: this holds while the API
/// runs as a single replica (<c>maxReplicas: 1</c> in <c>infra/api/api-containerapp.bicep</c>).
/// </remarks>
public sealed class AiQuotaTracker
{
    private readonly Lock _lock = new();
    private readonly Dictionary<MonthlyKey, int> _inFlightMonthly = [];
    private readonly Dictionary<string, int> _inFlightFreeDaily = [];

    internal Reservation Reserve(MonthlyKey? monthlyKey, string? freeDailyKey, int units)
    {
        lock (_lock)
        {
            var monthlyAhead = monthlyKey is { } mk ? Add(_inFlightMonthly, mk, units) : 0;
            var dailyAhead = freeDailyKey is not null ? Add(_inFlightFreeDaily, freeDailyKey, units) : 0;
            return new Reservation(this, monthlyKey, freeDailyKey, units, monthlyAhead, dailyAhead);
        }
    }

    private void Release(MonthlyKey? monthlyKey, string? freeDailyKey, int units)
    {
        lock (_lock)
        {
            if (monthlyKey is { } mk)
            {
                Subtract(_inFlightMonthly, mk, units);
            }

            if (freeDailyKey is not null)
            {
                Subtract(_inFlightFreeDaily, freeDailyKey, units);
            }
        }
    }

    /// <summary>Adds <paramref name="units"/> and answers what was in flight before.</summary>
    private static int Add<TKey>(Dictionary<TKey, int> counts, TKey key, int units)
        where TKey : notnull
    {
        var ahead = counts.GetValueOrDefault(key);
        counts[key] = ahead + units;
        return ahead;
    }

    private static void Subtract<TKey>(Dictionary<TKey, int> counts, TKey key, int units)
        where TKey : notnull
    {
        if (!counts.TryGetValue(key, out var current))
        {
            return;
        }

        var next = current - units;
        if (next <= 0)
        {
            counts.Remove(key);
        }
        else
        {
            counts[key] = next;
        }
    }

    internal readonly record struct MonthlyKey(string UserId, AiRequestKind Kind, string MonthKey);

    internal sealed class Reservation(
        AiQuotaTracker tracker,
        MonthlyKey? monthlyKey,
        string? freeDailyKey,
        int units,
        int monthlyAhead,
        int dailyAhead) : IDisposable
    {
        private int _released;

        /// <summary>Units of this user's monthly quota already in flight when this was reserved.</summary>
        public int MonthlyAhead { get; } = monthlyAhead;

        /// <summary>Units of the Free daily cap already in flight when this was reserved.</summary>
        public int DailyAhead { get; } = dailyAhead;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                tracker.Release(monthlyKey, freeDailyKey, units);
            }
        }
    }
}

/// <summary>
/// Enforces per-user AI rate limits, Free-plan verification &amp; daily cap, and monthly quotas.
/// </summary>
public sealed class AiAccessGuard(
    IRateLimiter rateLimiter,
    AiConfigResolver configResolver,
    IAiUsageRepository usageRepo,
    IFreeAiDailyCounter freeDailyCounter,
    AuthSettings authSettings,
    IConfiguration configuration,
    IHostEnvironment environment,
    TimeProvider time,
    AiQuotaTracker quotaTracker,
    PlanCatalog planCatalog,
    AiRequestMeter? meter = null,
    IFreeAllowanceClaims? freeClaims = null)
{
    public const int AiRequestsPerMinute = 20;

    /// <summary>The usage feature of a unit charged for AI work that recorded none (see <see cref="AiRequestMeter"/>).</summary>
    public const string EvaluationChargeFeature = "evaluation_charge";

    /// <inheritdoc cref="EvaluationChargeFeature"/>
    public const string AssistChargeFeature = "assist_charge";

    private readonly AiRequestMeter _meter = meter ?? new AiRequestMeter();

    public async Task<AiGuardOutcome> GuardWithConfigAsync(
        UserAccount account,
        AiRequestKind kind,
        int units = 1,
        CancellationToken cancellationToken = default)
    {
        var rate = await rateLimiter.CheckAsync($"ai:{account.Id}", AiRequestsPerMinute, TimeSpan.FromMinutes(1), cancellationToken);
        if (!rate.Allowed)
        {
            return new AiGuardOutcome(
                TooManyRequests(
                    "You are sending AI requests too quickly. Please wait a moment and try again.",
                    "rate_limited",
                    rate.RetryAfterSeconds),
                null);
        }

        var cfg = await configResolver.ResolveAsync(account, cancellationToken);
        // Own key: the user pays. No key at all: features fall back to local heuristics.
        if (cfg.KeySource != "platform")
        {
            return new AiGuardOutcome(null, cfg);
        }

        var billingEnabled = Plans.IsBillingEnabled(configuration);

        if (cfg.Plan == Plans.Free && !UsageService.IsTrustedForFreeUse(account, authSettings, environment))
        {
            return new AiGuardOutcome(
                Results.Json(
                    new JsonObject
                    {
                        ["error"] = "Verify your email address to start using your free AI grading and coaching.",
                        ["code"] = "verification_required",
                    },
                    statusCode: StatusCodes.Status403Forbidden),
                null);
        }

        // One Free allowance per mailbox: more accounts on aliases of the same address
        // (dots and +tags) do not get more free AI.
        if (cfg.Plan == Plans.Free && freeClaims is not null
            && !await freeClaims.ClaimAsync(MailboxKey.For(account.Email), account.Id, cancellationToken))
        {
            return new AiGuardOutcome(
                Results.Json(
                    new JsonObject
                    {
                        ["error"] = billingEnabled
                            ? "Another account with this email address already uses the free plan. Sign in to that account, or upgrade to Pro."
                            : "Another account with this email address already uses the free plan. Sign in to that account to keep going.",
                        ["code"] = "free_allowance_taken",
                        ["upgradeUrl"] = billingEnabled ? "/pricing" : null,
                    },
                    statusCode: StatusCodes.Status403Forbidden),
                null);
        }

        var dailyCap = cfg.Plan == Plans.Free ? GetFreeDailyCap() : null;
        var limits = planCatalog[cfg.Plan];
        int? Allowance(PlanLimits plan) => kind switch
        {
            AiRequestKind.Builder => plan.BuilderEssaysPerMonth,
            AiRequestKind.Evaluation => plan.EvaluationsPerMonth,
            _ => plan.AssistsPerMonth,
        };
        var limit = Allowance(limits);
        if (dailyCap is null && limit is null)
        {
            return new AiGuardOutcome(null, cfg);
        }

        var now = time.GetUtcNow();
        var dayKey = now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var monthlyKey = limit is null
            ? (AiQuotaTracker.MonthlyKey?)null
            : new AiQuotaTracker.MonthlyKey(account.Id, kind, $"{now.Year:D4}-{now.Month:D2}");

        // Reserve before reading stored usage; see AiQuotaTracker for why this cannot over-admit.
        // A follow-up check still uses daily capacity but must not reserve another essay.
        var dailyUnits = kind == AiRequestKind.Builder ? 1 : units;
        var reservation = quotaTracker.Reserve(units == 0 ? null : monthlyKey, dailyCap is null ? null : dayKey, dailyUnits);
        var admitted = false;
        try
        {
            if (dailyCap is { } cap)
            {
                var usedToday = await freeDailyCounter.GetTodayAsync(cancellationToken);
                if (usedToday + reservation.DailyAhead + dailyUnits > cap)
                {
                    return new AiGuardOutcome(
                        TooManyRequests(
                            billingEnabled
                                ? "Free grading is busy today. Try again tomorrow, or upgrade to Pro to keep going now."
                                : "Free grading is busy today. Please try again tomorrow.",
                            "free_capacity_reached",
                            upgradeUrl: billingEnabled ? "/pricing" : null,
                            plan: cfg.Plan),
                        null);
                }
            }

            if (units > 0 && limit is { } monthlyLimit)
            {
                var features = kind switch
                {
                    AiRequestKind.Builder => UsageService.BuilderFeatures,
                    AiRequestKind.Evaluation => UsageService.EvaluationFeatures,
                    _ => UsageService.AssistFeatures,
                };

                var used = await usageRepo.CountAsync(account.Id, monthStart, features, "platform", cancellationToken);
                var effectiveUsed = used + reservation.MonthlyAhead;
                if (effectiveUsed + units > monthlyLimit)
                {
                    var resetsAt = monthStart.AddMonths(1);
                    var canUpgrade = cfg.Plan == Plans.Free && billingEnabled;
                    var proLimit = Allowance(planCatalog[Plans.Pro]);
                    var remaining = Math.Max(0, monthlyLimit - effectiveUsed);

                    return new AiGuardOutcome(
                        TooManyRequests(
                            QuotaMessage(kind, cfg.Plan, limits.Label, monthlyLimit, remaining, units, monthStart, resetsAt, proLimit, canUpgrade),
                            "quota_exceeded",
                            upgradeUrl: canUpgrade ? "/pricing" : null,
                            plan: cfg.Plan,
                            resetsAt: resetsAt),
                        null);
                }
            }

            admitted = true;
            return new AiGuardOutcome(null, cfg, reservation)
            {
                OnCompleted = () => ChargeUnbilledAsync(account.Id, cfg.Plan, kind, units),
            };
        }
        finally
        {
            if (!admitted)
            {
                reservation.Dispose();
            }
        }
    }

    /// <summary>
    /// Records the units of an admitted request that reached a provider but recorded none:
    /// calls that timed out, were cut off, failed to parse or failed outright are billed by
    /// the provider all the same, so they count against the allowance like any other.
    /// </summary>
    /// <remarks>
    /// The usage records and the Free daily counter are made up separately, each for the units
    /// whose own write did not succeed. A failure here is swallowed: the answer has been
    /// produced, and the request must not fail because its bookkeeping did.
    /// </remarks>
    private async Task ChargeUnbilledAsync(string userId, string plan, AiRequestKind kind, int units)
    {
        if (_meter.PlatformCalls == 0)
        {
            return;
        }

        var missingRecords = Math.Max(0, units - _meter.RecordedUnits);
        var missingDaily = plan == Plans.Free ? Math.Max(0, (kind == AiRequestKind.Builder ? 1 : units) - _meter.DailyCountedUnits) : 0;
        try
        {
            for (var i = 0; i < missingRecords; i++)
            {
                await RecordChargeAsync(userId, plan, kind);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Nothing more can be done for this request; the daily counter is still tried.
        }

        try
        {
            for (var i = 0; i < missingDaily; i++)
            {
                await freeDailyCounter.IncrementTodayAsync(CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // As above.
        }
    }

    private Task RecordChargeAsync(string userId, string plan, AiRequestKind kind) =>
        usageRepo.RecordAsync(
            userId,
            new AiUsageRecord
            {
                Id = $"use-{Guid.NewGuid()}",
                UserId = userId,
                Feature = kind switch
                {
                    AiRequestKind.Builder => "builder_charge",
                    AiRequestKind.Evaluation => EvaluationChargeFeature,
                    _ => AssistChargeFeature,
                },
                Provider = string.Empty,
                KeySource = "platform",
                Plan = plan,
                ModelUsed = string.Empty,
                CreatedAt = time.GetUtcNow(),
            },
            CancellationToken.None);

    public async Task<IResult?> GuardAsync(
        UserAccount account,
        AiRequestKind kind,
        int units = 1,
        CancellationToken cancellationToken = default)
    {
        await using var outcome = await GuardWithConfigAsync(account, kind, units, cancellationToken);
        return outcome.Blocked;
    }

    private int? GetFreeDailyCap()
    {
        var raw = configuration["FREE_PLAN_DAILY_AI_CAP"]?.Trim();
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : null;
    }

    /// <summary>
    /// The words a student sees when a monthly allowance runs out. They point to Pro when the
    /// student can upgrade, and otherwise only say when the allowance comes back. Own API keys
    /// are an advanced option in Settings and are deliberately not offered here.
    /// </summary>
    internal static string QuotaMessage(
        AiRequestKind kind,
        string plan,
        string planLabel,
        int monthlyLimit,
        int remaining,
        int units,
        DateTimeOffset monthStart,
        DateTimeOffset resetsAt,
        int? proLimit,
        bool canUpgrade)
    {
        var english = CultureInfo.GetCultureInfo("en-US");
        var month = monthStart.UtcDateTime.ToString("MMMM", english);
        var reset = resetsAt.UtcDateTime.ToString("MMMM d", english);
        string Noun(int n) => kind switch
        {
            AiRequestKind.Builder => n == 1 ? "guided essay" : "guided essays",
            AiRequestKind.Evaluation => n == 1 ? "graded essay" : "graded essays",
            _ => n == 1 ? "coaching request" : "coaching requests",
        };
        string Count(int n) => n.ToString("N0", english);

        string detail;
        if (remaining > 0 && units > 1)
        {
            detail = $"This submission needs {Count(units)} {Noun(units)} and you have {Count(remaining)} left this month.";
        }
        else if (plan == Plans.Free)
        {
            detail = $"You've used your {Count(monthlyLimit)} free {Noun(monthlyLimit)} for {month}.";
        }
        else
        {
            detail = $"You've used all {Count(monthlyLimit)} {Noun(monthlyLimit)} included in {planLabel} this month.";
        }

        var upgrade = canUpgrade
            ? proLimit is { } pro
                ? $" Pro gives you {Count(pro)} a month."
                : $" Pro gives you unlimited {Noun(2)}."
            : "";
        var comeBack = plan == Plans.Free
            ? $" Your free {Noun(2)} come back on {reset}."
            : $" They reset on {reset}.";
        return detail + upgrade + comeBack;
    }

    private static IResult TooManyRequests(
        string error,
        string code,
        int? retryAfterSeconds = null,
        string? upgradeUrl = null,
        string? plan = null,
        DateTimeOffset? resetsAt = null)
    {
        var payload = new JsonObject
        {
            ["error"] = error,
            ["code"] = code,
        };
        if (upgradeUrl is not null)
        {
            payload["upgradeUrl"] = upgradeUrl;
        }

        if (plan is not null)
        {
            payload["plan"] = plan;
        }

        if (resetsAt is { } reset)
        {
            payload["resetsAt"] = Wire.Time(reset);
        }

        if (retryAfterSeconds is { } seconds)
        {
            return new RetryAfterJsonResult(payload, seconds);
        }

        return Results.Json(payload, statusCode: StatusCodes.Status429TooManyRequests);
    }

    private sealed class RetryAfterJsonResult(JsonObject payload, int retryAfterSeconds) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            httpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            return httpContext.Response.WriteAsJsonAsync(payload, httpContext.RequestAborted);
        }
    }
}
