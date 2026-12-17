using System.Collections.Concurrent;
using Escribot.Api.Data;
using Escribot.Api.Data.Models;
using Escribot.Api.Email;
using Escribot.Api.Storage;

namespace Escribot.Api.Tests;

/// <summary>
/// The repositories sign-in uses, kept in memory, so its tests need no emulator. They
/// follow the documented behaviour of the real ones; RepositoryTests checks the real ones.
/// </summary>
public sealed class InMemoryData(TimeProvider time) :
    IUserAccountRepository, IAuthSessionStore, IOneTimeTokenStore, ISettingsRepository,
    IVaultRepository, IImageRepository, IRateLimiter, IUserDataRepository, IErrorEventRepository,
    IPromptRepository, IWritingRepository, IBuilderRepository, IDrillRepository, IAiUsageRepository, IFreeAiDailyCounter, IFreeAllowanceClaims, ISubscriptionRepository,
    IAdminRepository
{
    private readonly object _gate = new();

    public Dictionary<string, UserAccount> Accounts { get; } = [];

    public Dictionary<string, AuthSession> Sessions { get; } = [];

    public Dictionary<(OneTimeTokenPurpose Purpose, string Token), (string UserId, DateTimeOffset ExpiresAt)> Tokens { get; } = [];

    public Dictionary<string, UserSettings> Settings { get; } = [];

    public Dictionary<string, List<VaultItem>> Vault { get; } = [];

    public Dictionary<string, List<ImageMetadata>> Images { get; } = [];

    public List<Prompt> CuratedPrompts { get; } = [];

    public Dictionary<string, List<Prompt>> Prompts { get; } = [];

    public Dictionary<string, List<WritingSession>> SessionsByUser { get; } = [];

    public Dictionary<string, List<Draft>> Drafts { get; } = [];

    public Dictionary<string, List<Evaluation>> Evaluations { get; } = [];

    public Dictionary<string, List<MicroDrill>> Drills { get; } = [];

    public Dictionary<string, List<AiUsageRecord>> AiUsage { get; } = [];

    public Dictionary<string, Subscription> Subscriptions { get; } = [];

    public Dictionary<string, long> FreeAiDailyCounts { get; } = [];

    public ConcurrentDictionary<string, int> RateCounts { get; } = new();

    private static string Normalize(string email) => email.Trim().ToLowerInvariant();

    // ---- Accounts ----

    public Task<CreateAccountResult> CreateAsync(UserAccount account, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var normalized = Normalize(account.Email);
            if (Accounts.Values.Any(a => a.NormalizedEmail == normalized))
            {
                return Task.FromResult(CreateAccountResult.EmailTaken);
            }

            var now = time.GetUtcNow();
            Accounts[account.Id] = account with { NormalizedEmail = normalized, CreatedAt = now, UpdatedAt = now };
            return Task.FromResult(CreateAccountResult.Created);
        }
    }

    public Task<UserAccount?> GetAsync(string userId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(Accounts.GetValueOrDefault(userId));
        }
    }

    public Task<UserAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(Accounts.Values.FirstOrDefault(a => a.NormalizedEmail == Normalize(email)));
        }
    }

    public Task<UserAccount?> UpdateAsync(string userId, Func<UserAccount, UserAccount> change, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!Accounts.TryGetValue(userId, out var current))
            {
                return Task.FromResult<UserAccount?>(null);
            }

            var updated = change(current) with { Id = current.Id, Email = current.Email, NormalizedEmail = current.NormalizedEmail, UpdatedAt = time.GetUtcNow() };
            Accounts[userId] = updated;
            return Task.FromResult<UserAccount?>(updated);
        }
    }

    // ---- Sessions ----

    public Task CreateAsync(string token, string userId, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            Sessions.Add(token, new AuthSession(userId, time.GetUtcNow(), expiresAt));
            return Task.CompletedTask;
        }
    }

    public Task<AuthSession?> FindAsync(string token, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var session = Sessions.GetValueOrDefault(token);
            return Task.FromResult(session is not null && session.ExpiresAt > time.GetUtcNow() ? session : null);
        }
    }

    public async Task<bool> ExtendAsync(string token, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
    {
        var session = await FindAsync(token, cancellationToken);
        lock (_gate)
        {
            if (session is null)
            {
                return false;
            }

            Sessions[token] = session with { ExpiresAt = expiresAt };
            return true;
        }
    }

    public Task RemoveAsync(string token, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            Sessions.Remove(token);
            return Task.CompletedTask;
        }
    }

    public Task RemoveAllForUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            foreach (var token in Sessions.Where(s => s.Value.UserId == userId).Select(s => s.Key).ToList())
            {
                Sessions.Remove(token);
            }

            return Task.CompletedTask;
        }
    }

    // ---- Emailed tokens ----

    public Task CreateAsync(OneTimeTokenPurpose purpose, string token, string userId, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            Tokens.Add((purpose, token), (userId, expiresAt));
            return Task.CompletedTask;
        }
    }

    public Task<string?> FindUserIdAsync(OneTimeTokenPurpose purpose, string token, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(Tokens.TryGetValue((purpose, token), out var entry) && entry.ExpiresAt > time.GetUtcNow() ? entry.UserId : null);
        }
    }

    public Task<string?> RedeemAsync(OneTimeTokenPurpose purpose, string token, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(Tokens.Remove((purpose, token), out var entry) && entry.ExpiresAt > time.GetUtcNow() ? entry.UserId : null);
        }
    }

    public Task RemoveAllForUserAsync(OneTimeTokenPurpose purpose, string userId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            foreach (var key in Tokens.Where(t => t.Key.Purpose == purpose && t.Value.UserId == userId).Select(t => t.Key).ToList())
            {
                Tokens.Remove(key);
            }

            return Task.CompletedTask;
        }
    }

    // ---- Settings ----

    public Task<UserSettings> GetOrCreateAsync(string userId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!Settings.TryGetValue(userId, out var settings))
            {
                Settings[userId] = settings = new UserSettings { UserId = userId, UpdatedAt = time.GetUtcNow() };
            }

            return Task.FromResult(settings);
        }
    }

    public async Task<UserSettings> UpdateAsync(string userId, Func<UserSettings, UserSettings> change, CancellationToken cancellationToken = default)
    {
        var current = await GetOrCreateAsync(userId, cancellationToken);
        lock (_gate)
        {
            return Settings[userId] = change(current);
        }
    }

    // ---- Vault ----

    public Task<IReadOnlyList<VaultItem>> ListAsync(string userId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<VaultItem>>([.. Vault.GetValueOrDefault(userId) ?? []]);
        }
    }

    Task<VaultItem?> IVaultRepository.GetAsync(string userId, string itemId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Vault.GetValueOrDefault(userId)?.FirstOrDefault(v => v.Id == itemId));
        }
    }

    public Task SaveAsync(string userId, VaultItem item, CancellationToken cancellationToken = default) =>
        SaveManyAsync(userId, [item], cancellationToken);

    public Task SaveManyAsync(string userId, IReadOnlyList<VaultItem> items, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!Vault.TryGetValue(userId, out var list))
            {
                Vault[userId] = list = [];
            }

            list.RemoveAll(existing => items.Any(v => v.Id == existing.Id));
            list.AddRange(items);
            return Task.CompletedTask;
        }
    }

    Task<bool> IVaultRepository.DeleteAsync(string userId, string itemId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    // ---- Images ----

    Task<ImageMetadata?> IImageRepository.GetAsync(string userId, string imageId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Images.GetValueOrDefault(userId)?.FirstOrDefault(i => i.Id == imageId));
        }
    }

    Task<IReadOnlyList<ImageMetadata>> IImageRepository.ListAsync(string userId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<ImageMetadata>>([.. Images.GetValueOrDefault(userId) ?? []]);
        }
    }

    public Task SaveAsync(string userId, ImageMetadata image, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!Images.TryGetValue(userId, out var list))
            {
                Images[userId] = list = [];
            }

            list.Add(image);
            return Task.CompletedTask;
        }
    }

    Task<bool> IImageRepository.DeleteAsync(string userId, string imageId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Images.GetValueOrDefault(userId)?.RemoveAll(i => i.Id == imageId) > 0);
        }
    }

    Task<long> IImageRepository.GetTotalBytesAsync(string userId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Images.GetValueOrDefault(userId)?.Sum(i => i.Bytes) ?? 0L);
        }
    }

    // ---- Rate limits ----

    /// <summary>Rate-limit keys counted per client address: all but the per-account sign-in limit.</summary>
    public IEnumerable<string> AddressRateKeys =>
        RateCounts.Keys.Where(k => !k.StartsWith("auth:sign-in-account:", StringComparison.Ordinal));

    public Task<RateLimitResult> CheckAsync(string key, int limit, TimeSpan window, CancellationToken cancellationToken = default)
    {
        var seconds = (long)window.TotalSeconds;
        var now = time.GetUtcNow().ToUnixTimeSeconds();
        var windowStart = now - (now % seconds);
        var count = RateCounts.AddOrUpdate($"{key}:{windowStart}", 1, (_, current) => current + 1);
        return Task.FromResult(new RateLimitResult(count <= limit, (int)Math.Max(1, windowStart + seconds - now)));
    }

    // ---- Everything a user owns ----

    Task<UserDataExport> IUserDataRepository.ExportAsync(string userId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    Task IUserDataRepository.ImportAsync(string userId, UserDataImport import, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            (Prompts.TryGetValue(userId, out var p) ? p : Prompts[userId] = []).AddRange(import.Prompts.Select(x => x with { UserId = userId }));
            (SessionsByUser.TryGetValue(userId, out var s) ? s : SessionsByUser[userId] = []).AddRange(import.Sessions.Select(x => x with { UserId = userId }));
            (Drafts.TryGetValue(userId, out var d) ? d : Drafts[userId] = []).AddRange(import.Drafts.Select(x => x with { UserId = userId }));
            (Evaluations.TryGetValue(userId, out var e) ? e : Evaluations[userId] = []).AddRange(import.Evaluations.Select(x => x with { UserId = userId }));
            (Vault.TryGetValue(userId, out var v) ? v : Vault[userId] = []).AddRange(import.VaultItems.Select(x => x with { UserId = userId }));
            (Builders.TryGetValue(userId, out var b) ? b : Builders[userId] = []).AddRange(import.BuilderSessions);
            (Drills.TryGetValue(userId, out var m) ? m : Drills[userId] = []).AddRange(import.MicroDrills.Select(x => x with { UserId = userId }));
            return Task.CompletedTask;
        }
    }

    // ---- Error events ----

    public List<ErrorEvent> Errors { get; } = [];

    public Task RecordAsync(ErrorEvent errorEvent, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            // As the real repository does, the id and time are assigned here.
            Errors.Add(errorEvent with
            {
                Id = errorEvent.Id.Length > 0 ? errorEvent.Id : $"err-{Guid.NewGuid():N}",
                CreatedAt = errorEvent.CreatedAt == default ? time.GetUtcNow() : errorEvent.CreatedAt,
            });
            return Task.CompletedTask;
        }
    }

    Task<IReadOnlyList<ErrorEvent>> IErrorEventRepository.ListRecentAsync(int limit, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<ErrorEvent>>([.. Errors.OrderByDescending(e => e.CreatedAt).Take(limit)]);
        }
    }

    Task<int> IErrorEventRepository.CountSinceAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Errors.Count(e => e.CreatedAt >= since));
        }
    }

    public async Task DeleteAllAsync(string userId, CancellationToken cancellationToken = default)
    {
        await RemoveAllForUserAsync(userId, cancellationToken);
        await RemoveAllForUserAsync(OneTimeTokenPurpose.EmailVerification, userId, cancellationToken);
        await RemoveAllForUserAsync(OneTimeTokenPurpose.PasswordReset, userId, cancellationToken);
        lock (_gate)
        {
            Settings.Remove(userId);
            Vault.Remove(userId);
            Images.Remove(userId);
            Prompts.Remove(userId);
            SessionsByUser.Remove(userId);
            Drafts.Remove(userId);
            Evaluations.Remove(userId);
            Builders.Remove(userId);
            Drills.Remove(userId);
            AiUsage.Remove(userId);
            Subscriptions.Remove(userId);
            Accounts.Remove(userId);
        }
    }

    // ---- Prompts ----

    Task<IReadOnlyList<Prompt>> IPromptRepository.ListVisibleAsync(string userId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var own = Prompts.GetValueOrDefault(userId) ?? [];
            IReadOnlyList<Prompt> list = [.. own.OrderByDescending(p => p.CreatedAt), .. CuratedPrompts];
            return Task.FromResult(list);
        }
    }

    Task<Prompt?> IPromptRepository.GetVisibleAsync(string userId, string promptId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var own = (Prompts.GetValueOrDefault(userId) ?? []).FirstOrDefault(p => p.Id == promptId);
            return Task.FromResult(own ?? CuratedPrompts.FirstOrDefault(p => p.Id == promptId));
        }
    }

    Task IPromptRepository.SaveAsync(string userId, Prompt prompt, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var list = Prompts.TryGetValue(userId, out var existing) ? existing : Prompts[userId] = [];
            list.RemoveAll(p => p.Id == prompt.Id);
            list.Add(prompt with { UserId = userId });
            return Task.CompletedTask;
        }
    }

    Task<bool> IPromptRepository.DeleteAsync(string userId, string promptId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Prompts.TryGetValue(userId, out var list) && list.RemoveAll(p => p.Id == promptId) > 0);
        }
    }

    Task<(Prompt Before, Prompt After)?> IPromptRepository.UpdateAsync(string userId, string promptId, Func<Prompt, Prompt?> change, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var list = Prompts.GetValueOrDefault(userId) ?? [];
            var index = list.FindIndex(p => p.Id == promptId);
            if (index < 0)
            {
                return Task.FromResult<(Prompt, Prompt)?>(null);
            }

            var before = list[index];
            var after = change(before) ?? before;
            list[index] = after with { UserId = userId };
            return Task.FromResult<(Prompt, Prompt)?>((before, list[index]));
        }
    }

    Task<Prompt?> IPromptRepository.DeleteIfAsync(string userId, string promptId, Func<Prompt, bool> condition, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!Prompts.TryGetValue(userId, out var list) || list.FirstOrDefault(p => p.Id == promptId) is not { } current || !condition(current))
            {
                return Task.FromResult<Prompt?>(null);
            }

            list.Remove(current);
            return Task.FromResult<Prompt?>(current);
        }
    }

    // ---- Writing ----

    Task<WritingSession?> IWritingRepository.GetOwnedSessionAsync(string userId, string sessionId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult((SessionsByUser.GetValueOrDefault(userId) ?? []).FirstOrDefault(s => s.Id == sessionId));
        }
    }

    Task<SessionBundle?> IWritingRepository.GetSessionBundleAsync(string userId, string sessionId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var session = (SessionsByUser.GetValueOrDefault(userId) ?? []).FirstOrDefault(s => s.Id == sessionId);
            if (session is null)
            {
                return Task.FromResult<SessionBundle?>(null);
            }

            var drafts = (Drafts.GetValueOrDefault(userId) ?? []).Where(d => d.SessionId == sessionId).OrderBy(d => d.CreatedAt).ToList();
            var evals = (Evaluations.GetValueOrDefault(userId) ?? []).Where(e => e.SessionId == sessionId).OrderBy(e => e.CreatedAt).ToList();
            return Task.FromResult<SessionBundle?>(new SessionBundle(session, drafts, evals));
        }
    }

    Task<IReadOnlyList<WritingSession>> IWritingRepository.ListSessionsAsync(string userId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyList<WritingSession> list = [.. (SessionsByUser.GetValueOrDefault(userId) ?? []).OrderByDescending(s => s.StartedAt)];
            return Task.FromResult(list);
        }
    }

    Task IWritingRepository.SaveSessionAsync(string userId, WritingSession session, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var list = SessionsByUser.TryGetValue(userId, out var existing) ? existing : SessionsByUser[userId] = [];
            list.RemoveAll(s => s.Id == session.Id);
            list.Add(session with { UserId = userId });
            return Task.CompletedTask;
        }
    }

    Task<bool> IWritingRepository.DeleteSessionAsync(string userId, string sessionId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var removed = SessionsByUser.TryGetValue(userId, out var list) && list.RemoveAll(s => s.Id == sessionId) > 0;
            Drafts.GetValueOrDefault(userId)?.RemoveAll(d => d.SessionId == sessionId);
            Evaluations.GetValueOrDefault(userId)?.RemoveAll(e => e.SessionId == sessionId);
            return Task.FromResult(removed);
        }
    }

    Task<Draft?> IWritingRepository.GetDraftAsync(string userId, string draftId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult((Drafts.GetValueOrDefault(userId) ?? []).FirstOrDefault(d => d.Id == draftId));
        }
    }

    Task<IReadOnlyList<Draft>> IWritingRepository.ListDraftsAsync(string userId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyList<Draft> list = [.. (Drafts.GetValueOrDefault(userId) ?? []).OrderByDescending(d => d.CreatedAt)];
            return Task.FromResult(list);
        }
    }

    Task IWritingRepository.SaveDraftAsync(string userId, Draft draft, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var list = Drafts.TryGetValue(userId, out var existing) ? existing : Drafts[userId] = [];
            list.RemoveAll(d => d.Id == draft.Id);
            list.Add(draft with { UserId = userId });
            return Task.CompletedTask;
        }
    }

    Task<IReadOnlyList<Evaluation>> IWritingRepository.ListEvaluationsAsync(string userId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyList<Evaluation> list = [.. (Evaluations.GetValueOrDefault(userId) ?? []).OrderByDescending(e => e.CreatedAt)];
            return Task.FromResult(list);
        }
    }

    Task IWritingRepository.SaveEvaluationAsync(string userId, Evaluation evaluation, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var list = Evaluations.TryGetValue(userId, out var existing) ? existing : Evaluations[userId] = [];
            list.RemoveAll(e => e.Id == evaluation.Id);
            list.Add(evaluation with { UserId = userId });
            return Task.CompletedTask;
        }
    }

    // ---- Drills ----

    Task<IReadOnlyList<MicroDrill>> IDrillRepository.ListAsync(string userId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyList<MicroDrill> list = [.. (Drills.GetValueOrDefault(userId) ?? []).OrderByDescending(d => d.CreatedAt)];
            return Task.FromResult(list);
        }
    }

    Task<MicroDrill?> IDrillRepository.GetAsync(string userId, string drillId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult((Drills.GetValueOrDefault(userId) ?? []).FirstOrDefault(d => d.Id == drillId));
        }
    }

    Task IDrillRepository.SaveAsync(string userId, MicroDrill drill, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var list = Drills.TryGetValue(userId, out var existing) ? existing : Drills[userId] = [];
            list.RemoveAll(d => d.Id == drill.Id);
            list.Add(drill with { UserId = userId });
            return Task.CompletedTask;
        }
    }

    Task<bool> IDrillRepository.DeleteAsync(string userId, string drillId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Drills.TryGetValue(userId, out var list) && list.RemoveAll(d => d.Id == drillId) > 0);
        }
    }

    Task<IReadOnlyList<BuilderSession>> IBuilderRepository.ListAsync(string userId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyList<BuilderSession> list = [.. (Builders.GetValueOrDefault(userId) ?? []).OrderByDescending(d => d.UpdatedAt)];
            return Task.FromResult(list);
        }
    }

    Task<BuilderSession?> IBuilderRepository.GetAsync(string userId, string builderId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult((Builders.GetValueOrDefault(userId) ?? []).FirstOrDefault(d => d.Id == builderId));
        }
    }

    Task IBuilderRepository.SaveAsync(string userId, BuilderSession builder, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var list = Builders.TryGetValue(userId, out var existing) ? existing : Builders[userId] = [];
            list.RemoveAll(d => d.Id == builder.Id);
            list.Add(builder with { UserId = userId });
            return Task.CompletedTask;
        }
    }

    Task<bool> IBuilderRepository.DeleteAsync(string userId, string builderId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Builders.TryGetValue(userId, out var list) && list.RemoveAll(d => d.Id == builderId) > 0);
        }
    }

    public Dictionary<string, List<BuilderSession>> Builders { get; } = [];

    Task<BuilderSession?> IBuilderRepository.UpdateAsync(string userId, string id, Func<BuilderSession, BuilderSession> change, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var list = Builders.GetValueOrDefault(userId);
            var index = list?.FindIndex(x => x.Id == id) ?? -1;
            return Task.FromResult(index < 0 ? null : list![index] = change(list[index]));
        }
    }

    // ---- AI Usage ----

    Task IAiUsageRepository.RecordAsync(string userId, AiUsageRecord record, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var list = AiUsage.TryGetValue(userId, out var existing) ? existing : AiUsage[userId] = [];
            list.Add(record with { UserId = userId });
            return Task.CompletedTask;
        }
    }

    Task<int> IAiUsageRepository.CountAsync(string userId, DateTimeOffset since, IReadOnlyCollection<string> features, string? keySource, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var count = (AiUsage.GetValueOrDefault(userId) ?? [])
                .Count(u => u.CreatedAt >= since && features.Contains(u.Feature) && (keySource is null || u.KeySource == keySource));
            return Task.FromResult(count);
        }
    }

    Task<IReadOnlyList<AiUsageRecord>> IAiUsageRepository.ListSinceAsync(string userId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyList<AiUsageRecord> list = [.. (AiUsage.GetValueOrDefault(userId) ?? []).Where(u => u.CreatedAt >= since).OrderByDescending(u => u.CreatedAt)];
            return Task.FromResult(list);
        }
    }

    // ---- Free AI daily counter ----

    private string TodayCounterKey() => time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    Task<long> IFreeAiDailyCounter.GetTodayAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(FreeAiDailyCounts.GetValueOrDefault(TodayCounterKey()));
        }
    }

    Task<long> IFreeAiDailyCounter.IncrementTodayAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var key = TodayCounterKey();
            var next = FreeAiDailyCounts.GetValueOrDefault(key) + 1;
            FreeAiDailyCounts[key] = next;
            return Task.FromResult(next);
        }
    }

    // ---- Free allowance claims ----

    public Dictionary<string, string> FreeAllowanceClaims { get; } = [];

    Task<bool> IFreeAllowanceClaims.ClaimAsync(string mailbox, string userId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (FreeAllowanceClaims.TryGetValue(mailbox, out var holder) && Accounts.ContainsKey(holder))
            {
                return Task.FromResult(holder == userId);
            }

            FreeAllowanceClaims[mailbox] = userId;
            return Task.FromResult(true);
        }
    }

    // ---- Admin ----

    Task<AccountStats> IAdminRepository.GetAccountStatsAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            var accounts = Accounts.Values.ToList();
            return Task.FromResult(new AccountStats(
                accounts.Count,
                accounts.Count(a => a.EmailVerified),
                accounts.Count(a => a.CreatedAt >= now.AddDays(-7)),
                accounts.Count(a => a.CreatedAt >= now.AddDays(-30))));
        }
    }

    Task<IReadOnlyList<AdminAccountRow>> IAdminRepository.ListAccountsAsync(string? emailContains, int limit, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var search = emailContains?.Trim().ToLowerInvariant();
            return Task.FromResult<IReadOnlyList<AdminAccountRow>>([.. Accounts.Values
                .Where(a => string.IsNullOrEmpty(search) || a.NormalizedEmail.Contains(search, StringComparison.Ordinal))
                .OrderByDescending(a => a.CreatedAt)
                .Take(limit)
                .Select(a => new AdminAccountRow(
                    a.Id,
                    a.Name,
                    a.Email,
                    a.EmailVerified,
                    a.CreatedAt,
                    Settings.GetValueOrDefault(a.Id)?.Plan,
                    Subscriptions.GetValueOrDefault(a.Id)?.Status))]);
        }
    }

    Task<IReadOnlyDictionary<string, int>> IAdminRepository.GetSubscriptionStatusCountsAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyDictionary<string, int>>(Subscriptions.Values
                .Where(s => s.Status is not null)
                .GroupBy(s => s.Status!)
                .ToDictionary(g => g.Key, g => g.Count()));
        }
    }

    Task<IReadOnlyList<AiUsageTotal>> IAdminRepository.GetAiUsageTotalsAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<AiUsageTotal>>([.. AiUsage.Values
                .SelectMany(u => u)
                .Where(u => u.CreatedAt >= since)
                .GroupBy(u => (u.Plan, u.KeySource))
                .Select(g => new AiUsageTotal(g.Key.Plan, g.Key.KeySource, g.Sum(u => u.CostUsd ?? 0), g.Count()))]);
        }
    }

    Task<int> IAdminRepository.CountAiCallsAsync(DateTimeOffset since, IReadOnlyCollection<string> features, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(AiUsage.Values.SelectMany(u => u).Count(u => u.CreatedAt >= since && features.Contains(u.Feature)));
        }
    }

    Task<IReadOnlyList<SavedApiKeys>> IAdminRepository.ListSavedApiKeysAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<SavedApiKeys>>([.. Settings.Values
                .Where(s => s.EncryptedApiKeys.Count > 0)
                .Select(s => new SavedApiKeys(s.UserId, new Dictionary<string, string>(s.EncryptedApiKeys)))]);
        }
    }

    Task<IReadOnlyList<UserAiUsage>> IAdminRepository.GetAiUsageByUserAsync(IReadOnlyCollection<string> userIds, DateTimeOffset since, IReadOnlyCollection<string> countedFeatures, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<UserAiUsage>>([.. AiUsage
                .Where(e => userIds.Contains(e.Key))
                .Select(e => (e.Key, Rows: e.Value.Where(u => u.CreatedAt >= since).ToList()))
                .Where(e => e.Rows.Count > 0)
                .Select(e => new UserAiUsage(
                    e.Key,
                    e.Rows.Count(u => countedFeatures.Contains(u.Feature)),
                    e.Rows.Where(u => u.KeySource == "platform").Sum(u => u.CostUsd ?? 0)))]);
        }
    }

    // ---- Subscriptions ----

    Task<Subscription?> ISubscriptionRepository.GetAsync(string userId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Subscriptions.GetValueOrDefault(userId));
        }
    }

    Task<Subscription?> ISubscriptionRepository.FindByStripeCustomerIdAsync(string stripeCustomerId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Subscriptions.Values.FirstOrDefault(s => s.StripeCustomerId == stripeCustomerId));
        }
    }

    Task<Subscription> ISubscriptionRepository.CreateAsync(string userId, string stripeCustomerId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (Subscriptions.TryGetValue(userId, out var existing))
            {
                return Task.FromResult(existing);
            }

            var created = new Subscription { UserId = userId, StripeCustomerId = stripeCustomerId, UpdatedAt = time.GetUtcNow() };
            Subscriptions[userId] = created;
            return Task.FromResult(created);
        }
    }

    Task<Subscription?> ISubscriptionRepository.UpdateAsync(string userId, Func<Subscription, Subscription> change, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!Subscriptions.TryGetValue(userId, out var current))
            {
                return Task.FromResult<Subscription?>(null);
            }

            var updated = change(current) with { UserId = userId, UpdatedAt = time.GetUtcNow() };
            Subscriptions[userId] = updated;
            return Task.FromResult<Subscription?>(updated);
        }
    }
}

/// <summary>Keeps the emails the app would have sent.</summary>
public sealed class RecordingEmailSender : IEmailSender
{
    public List<OutgoingEmail> Sent { get; } = [];

    /// <summary>Set to make every delivery fail.</summary>
    public bool Fail { get; set; }

    public Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
    {
        if (Fail)
        {
            throw new EmailDeliveryException("Email delivery failed (500).");
        }

        Sent.Add(email);
        return Task.CompletedTask;
    }
}

/// <summary>A file store in memory that also remembers what it was asked to delete.</summary>
public sealed class FakeFileStore(Exception? failure = null) : IFileStore
{
    public List<string> Deleted { get; } = [];

    public Task PingAsync(CancellationToken cancellationToken) =>
        failure is null ? Task.CompletedTask : Task.FromException(failure);

    public Dictionary<string, byte[]> Saved { get; } = [];

    public Task SaveAsync(string name, ReadOnlyMemory<byte> content, string contentType, CancellationToken cancellationToken)
    {
        Saved[name] = content.ToArray();
        return Task.CompletedTask;
    }

    public Task<byte[]?> ReadAsync(string name, CancellationToken cancellationToken) =>
        Task.FromResult(Saved.GetValueOrDefault(name));

    public Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        Saved.Remove(name);
        Deleted.Add(name);
        return Task.CompletedTask;
    }
}
