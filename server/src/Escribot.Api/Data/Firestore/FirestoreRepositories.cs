using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Escribot.Api.Data.Cosmos;
using Escribot.Api.Data.Models;
using Google.Cloud.Firestore;

namespace Escribot.Api.Data.Firestore;

// The Firestore repositories follow their Cosmos DB counterparts in Data/Cosmos step for
// step; comments there explain the reasoning and are not repeated. What differs is only
// how documents are reached: point reads by id, equality queries, and sorting in memory.

internal sealed class FirestoreUserAccountRepository(FirestoreUserDocuments documents, FirestoreLookupStore lookups, TimeProvider time) : IUserAccountRepository
{
    public async Task<CreateAccountResult> CreateAsync(UserAccount account, CancellationToken cancellationToken = default)
    {
        DocumentId.Require(account.Id, nameof(account));
        var email = LookupStore.NormalizeEmail(account.Email);
        if (email.Length == 0)
        {
            throw new ArgumentException("An account needs an email address.", nameof(account));
        }

        if (!await lookups.TryReserveAsync(LookupStore.Email, email, account.Id, cancellationToken)
            && !await TryTakeOverAbandonedReservationAsync(email, account.Id, cancellationToken))
        {
            return CreateAccountResult.EmailTaken;
        }

        var now = DocumentJson.Now(time);
        var stored = account with { Email = account.Email.Trim(), NormalizedEmail = email, CreatedAt = now, UpdatedAt = now };
        try
        {
            if (!await documents.CreateAsync(DocumentTypes.Account, account.Id, stored, cancellationToken))
            {
                throw new InvalidOperationException("An account with this id already exists.");
            }
        }
        catch
        {
            await lookups.DeleteReservationAsync(LookupStore.Email, email, account.Id, CancellationToken.None);
            throw;
        }

        if (!await lookups.ConfirmAsync(LookupStore.Email, email, account.Id, cancellationToken))
        {
            await documents.DeleteAsync(DocumentTypes.Account, account.Id, null, CancellationToken.None);
            return CreateAccountResult.EmailTaken;
        }

        return CreateAccountResult.Created;
    }

    private async Task<bool> TryTakeOverAbandonedReservationAsync(string email, string userId, CancellationToken cancellationToken)
    {
        var existing = await lookups.FindAsync(LookupStore.Email, email, cancellationToken);
        if (existing is null || !existing.Pending)
        {
            return false;
        }

        var owner = await GetAsync(existing.UserId, cancellationToken);
        if (owner?.NormalizedEmail == email)
        {
            await lookups.ConfirmAsync(LookupStore.Email, email, existing.UserId, cancellationToken);
            return false;
        }

        if (DocumentJson.Now(time) - existing.CreatedAt < CosmosUserAccountRepository.ReservationGracePeriod)
        {
            return false;
        }

        return await lookups.TryTakeOverAsync(LookupStore.Email, email, existing.UserId, userId, cancellationToken);
    }

    public Task<UserAccount?> GetAsync(string userId, CancellationToken cancellationToken = default) =>
        documents.GetAsync(DocumentTypes.Account, userId, null, cancellationToken);

    public async Task<UserAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        var entry = await lookups.FindAsync(LookupStore.Email, LookupStore.NormalizeEmail(email), cancellationToken);
        return entry is null ? null : await GetAsync(entry.UserId, cancellationToken);
    }

    public Task<UserAccount?> UpdateAsync(string userId, Func<UserAccount, UserAccount> change, CancellationToken cancellationToken = default) =>
        documents.UpdateAsync(DocumentTypes.Account, userId, null, current =>
        {
            var updated = change(current);
            if (ReferenceEquals(updated, current))
            {
                return current;
            }

            if (LookupStore.NormalizeEmail(updated.Email) != current.NormalizedEmail)
            {
                throw new InvalidOperationException("The email address cannot be changed through UpdateAsync.");
            }

            return updated with { Id = current.Id, NormalizedEmail = current.NormalizedEmail, CreatedAt = current.CreatedAt, UpdatedAt = DocumentJson.Now(time) };
        }, cancellationToken);
}

internal sealed class FirestoreSettingsRepository(FirestoreUserDocuments documents, TimeProvider time) : ISettingsRepository
{
    public async Task<UserSettings> GetOrCreateAsync(string userId, CancellationToken cancellationToken = default)
    {
        var existing = await documents.GetAsync(DocumentTypes.Settings, userId, null, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var defaults = new UserSettings { UserId = userId, UpdatedAt = DocumentJson.Now(time) };
        if (await documents.CreateAsync(DocumentTypes.Settings, userId, defaults, cancellationToken))
        {
            return defaults;
        }

        return (await documents.GetAsync(DocumentTypes.Settings, userId, null, cancellationToken))!;
    }

    public async Task<UserSettings> UpdateAsync(string userId, Func<UserSettings, UserSettings> change, CancellationToken cancellationToken = default)
    {
        await GetOrCreateAsync(userId, cancellationToken);
        var updated = await documents.UpdateAsync(DocumentTypes.Settings, userId, null, current =>
        {
            var changed = change(current);
            return ReferenceEquals(changed, current) ? current : changed with { UserId = userId, UpdatedAt = DocumentJson.Now(time) };
        }, cancellationToken);

        return updated ?? throw new InvalidOperationException("The settings were deleted while they were being updated.");
    }
}

internal sealed class FirestoreSubscriptionRepository(FirestoreUserDocuments documents, FirestoreLookupStore lookups, TimeProvider time) : ISubscriptionRepository
{
    public Task<Subscription?> GetAsync(string userId, CancellationToken cancellationToken = default) =>
        documents.GetAsync(DocumentTypes.Subscription, userId, null, cancellationToken);

    public async Task<Subscription?> FindByStripeCustomerIdAsync(string stripeCustomerId, CancellationToken cancellationToken = default)
    {
        var entry = await lookups.FindAsync(LookupStore.StripeCustomer, stripeCustomerId, cancellationToken);
        return entry is null ? null : await GetAsync(entry.UserId, cancellationToken);
    }

    public async Task<Subscription> CreateAsync(string userId, string stripeCustomerId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stripeCustomerId);

        var subscription = new Subscription { UserId = userId, StripeCustomerId = stripeCustomerId, UpdatedAt = DocumentJson.Now(time) };
        var created = await documents.CreateAsync(DocumentTypes.Subscription, userId, subscription, cancellationToken);
        if (!created)
        {
            subscription = await GetAsync(userId, cancellationToken)
                ?? throw new InvalidOperationException("The subscription was deleted while it was being created.");

            var entry = await lookups.FindAsync(LookupStore.StripeCustomer, subscription.StripeCustomerId, cancellationToken);
            if (entry?.UserId == userId)
            {
                return subscription;
            }
        }

        if (!await lookups.TryCreateAsync(LookupStore.StripeCustomer, subscription.StripeCustomerId, userId, null, cancellationToken))
        {
            var owner = await lookups.FindAsync(LookupStore.StripeCustomer, subscription.StripeCustomerId, cancellationToken);
            if (owner?.UserId != userId)
            {
                if (created)
                {
                    await documents.DeleteAsync(DocumentTypes.Subscription, userId, null, CancellationToken.None);
                }

                throw new InvalidOperationException("This Stripe customer already belongs to another user.");
            }
        }

        return subscription;
    }

    public Task<Subscription?> UpdateAsync(string userId, Func<Subscription, Subscription> change, CancellationToken cancellationToken = default) =>
        documents.UpdateAsync(DocumentTypes.Subscription, userId, null, current =>
        {
            var changed = change(current);
            return ReferenceEquals(changed, current)
                ? current
                : changed with { UserId = userId, StripeCustomerId = current.StripeCustomerId, UpdatedAt = DocumentJson.Now(time) };
        }, cancellationToken);
}

internal sealed class FirestorePromptRepository(FirestoreStore store, FirestoreUserDocuments documents, TimeProvider time) : IPromptRepository, ICuratedPromptStore
{
    private const string CuratedPartition = "curated-prompts";

    private const string CuratedSource = "curated";

    private DocumentReference Curated(string promptId) => store.Shared.Document(FirestoreStore.PartitionedId(CuratedPartition, promptId));

    private Query CuratedQuery => store.Shared.WhereEqualTo("pk", CuratedPartition);

    public async Task<IReadOnlyList<Prompt>> ListVisibleAsync(string userId, CancellationToken cancellationToken = default)
    {
        var curated = ListCuratedAsync(cancellationToken);
        var own = documents.ListAsync(DocumentTypes.Prompt, userId, cancellationToken);
        await Task.WhenAll(curated, own);
        return [.. await curated, .. (await own).OrderByDescending(p => p.CreatedAt)];
    }

    public async Task<Prompt?> GetVisibleAsync(string userId, string promptId, CancellationToken cancellationToken = default)
    {
        if (!DocumentId.IsValid(promptId))
        {
            return null;
        }

        var curated = await FirestoreStore.ReadAsync(Curated(promptId), cancellationToken);
        return curated is not null
            ? FromCurated(curated)
            : await documents.GetAsync(DocumentTypes.Prompt, userId, promptId, cancellationToken);
    }

    public Task SaveAsync(string userId, Prompt prompt, CancellationToken cancellationToken = default)
    {
        if (prompt.Source == CuratedSource)
        {
            throw new ArgumentException("Curated prompts are written only by the startup seeding.", nameof(prompt));
        }

        var stored = prompt.CreatedAt == default ? prompt with { CreatedAt = DocumentJson.Now(time) } : prompt;
        return documents.SaveAsync(DocumentTypes.Prompt, userId, stored, cancellationToken);
    }

    public Task<bool> DeleteAsync(string userId, string promptId, CancellationToken cancellationToken = default) =>
        documents.DeleteAsync(DocumentTypes.Prompt, userId, promptId, cancellationToken);

    public async Task<(Prompt Before, Prompt After)?> UpdateAsync(string userId, string promptId, Func<Prompt, Prompt?> change, CancellationToken cancellationToken = default)
    {
        Prompt? before = null;
        var after = await documents.UpdateAsync(DocumentTypes.Prompt, userId, promptId, current =>
        {
            before = current;
            return change(current) ?? current;
        }, cancellationToken);
        return after is null || before is null ? null : (before, after);
    }

    public Task<Prompt?> DeleteIfAsync(string userId, string promptId, Func<Prompt, bool> condition, CancellationToken cancellationToken = default) =>
        documents.DeleteIfAsync(DocumentTypes.Prompt, userId, promptId, condition, cancellationToken);

    public async Task<IReadOnlyDictionary<string, string>> GetSeedHashesAsync(CancellationToken cancellationToken = default)
    {
        var rows = await FirestoreStore.QueryAsync(CuratedQuery, cancellationToken);
        return rows.ToDictionary(r => r["id"]!.GetValue<string>(), r => r["seedHash"]?.GetValue<string>() ?? string.Empty);
    }

    public Task UpsertAsync(Prompt prompt, string seedHash, CancellationToken cancellationToken = default)
    {
        DocumentId.Require(prompt.Id, nameof(prompt));
        var document = DocumentJson.ToNode(prompt with { UserId = null, Source = CuratedSource, CreatedAt = DocumentJson.Now(time) });
        document["pk"] = CuratedPartition;
        document["seedHash"] = seedHash;
        return FirestoreStore.UpsertAsync(Curated(prompt.Id), document, cancellationToken);
    }

    Task ICuratedPromptStore.DeleteAsync(string promptId, CancellationToken cancellationToken) =>
        FirestoreStore.DeleteAsync(Curated(promptId), cancellationToken);

    private async Task<List<Prompt>> ListCuratedAsync(CancellationToken cancellationToken)
    {
        var rows = await FirestoreStore.QueryAsync(CuratedQuery, cancellationToken);
        return rows.Select(FromCurated).OrderBy(p => p.Id, StringComparer.Ordinal).ToList();
    }

    private static Prompt FromCurated(JsonObject document) => document.Deserialize<Prompt>(DocumentJson.Options)!;
}

internal sealed class FirestoreWritingRepository(FirestoreUserDocuments documents) : IWritingRepository
{
    public Task<WritingSession?> GetOwnedSessionAsync(string userId, string sessionId, CancellationToken cancellationToken = default) =>
        documents.GetAsync(DocumentTypes.Session, userId, sessionId, cancellationToken);

    public async Task<SessionBundle?> GetSessionBundleAsync(string userId, string sessionId, CancellationToken cancellationToken = default)
    {
        var session = await GetOwnedSessionAsync(userId, sessionId, cancellationToken);
        if (session is null)
        {
            return null;
        }

        var children = await QueryChildrenAsync(userId, sessionId, cancellationToken);
        return new SessionBundle(
            session,
            children.Where(r => IsType(r, DocumentTypes.Draft.Name)).Select(r => UserDocuments.FromDocument(DocumentTypes.Draft, r)).OrderBy(d => d.CreatedAt).ToList(),
            children.Where(r => IsType(r, DocumentTypes.Evaluation.Name)).Select(r => UserDocuments.FromDocument(DocumentTypes.Evaluation, r)).OrderBy(e => e.CreatedAt).ToList());
    }

    public async Task<IReadOnlyList<WritingSession>> ListSessionsAsync(string userId, CancellationToken cancellationToken = default) =>
        [.. (await documents.ListAsync(DocumentTypes.Session, userId, cancellationToken)).OrderByDescending(s => s.StartedAt)];

    public Task SaveSessionAsync(string userId, WritingSession session, CancellationToken cancellationToken = default) =>
        documents.SaveAsync(DocumentTypes.Session, userId, session, cancellationToken);

    public async Task<bool> DeleteSessionAsync(string userId, string sessionId, CancellationToken cancellationToken = default)
    {
        if (await GetOwnedSessionAsync(userId, sessionId, cancellationToken) is null)
        {
            return false;
        }

        var ids = (await QueryChildrenAsync(userId, sessionId, cancellationToken)).Select(r => r["id"]!.GetValue<string>()).ToList();

        // The session document goes last, as in the Cosmos DB version.
        ids.Add(DocumentTypes.Session.DocumentId(sessionId));
        await documents.DeleteManyAsync(userId, ids, cancellationToken);
        return true;
    }

    public Task<Draft?> GetDraftAsync(string userId, string draftId, CancellationToken cancellationToken = default) =>
        documents.GetAsync(DocumentTypes.Draft, userId, draftId, cancellationToken);

    public async Task<IReadOnlyList<Draft>> ListDraftsAsync(string userId, CancellationToken cancellationToken = default) =>
        [.. (await documents.ListAsync(DocumentTypes.Draft, userId, cancellationToken)).OrderByDescending(d => d.CreatedAt)];

    public Task SaveDraftAsync(string userId, Draft draft, CancellationToken cancellationToken = default)
    {
        DocumentId.Require(draft.SessionId, nameof(draft));
        return documents.SaveAsync(DocumentTypes.Draft, userId, draft, cancellationToken);
    }

    public async Task<IReadOnlyList<Evaluation>> ListEvaluationsAsync(string userId, CancellationToken cancellationToken = default) =>
        [.. (await documents.ListAsync(DocumentTypes.Evaluation, userId, cancellationToken)).OrderByDescending(e => e.CreatedAt)];

    public Task SaveEvaluationAsync(string userId, Evaluation evaluation, CancellationToken cancellationToken = default)
    {
        DocumentId.Require(evaluation.SessionId, nameof(evaluation));
        return documents.SaveAsync(DocumentTypes.Evaluation, userId, evaluation, cancellationToken);
    }

    /// <summary>The drafts and evaluations that carry the session's id.</summary>
    private async Task<List<JsonObject>> QueryChildrenAsync(string userId, string sessionId, CancellationToken cancellationToken)
    {
        if (!DocumentId.IsValid(sessionId))
        {
            return [];
        }

        // Drafts and evaluations are few per user, so they are read and matched in memory.
        var all = await documents.ListAllAsync(userId, cancellationToken);
        return all.Where(r => (IsType(r, DocumentTypes.Draft.Name) || IsType(r, DocumentTypes.Evaluation.Name))
            && r["sessionId"]?.GetValue<string>() == sessionId).ToList();
    }

    private static bool IsType(JsonObject document, string type) => document["type"]?.GetValue<string>() == type;
}

internal sealed class FirestoreVaultRepository(FirestoreUserDocuments documents) : IVaultRepository
{
    public async Task<IReadOnlyList<VaultItem>> ListAsync(string userId, CancellationToken cancellationToken = default) =>
        [.. (await documents.ListAsync(DocumentTypes.VaultItem, userId, cancellationToken)).OrderByDescending(v => v.CreatedAt)];

    public Task<VaultItem?> GetAsync(string userId, string itemId, CancellationToken cancellationToken = default) =>
        documents.GetAsync(DocumentTypes.VaultItem, userId, itemId, cancellationToken);

    public Task SaveAsync(string userId, VaultItem item, CancellationToken cancellationToken = default) =>
        documents.SaveAsync(DocumentTypes.VaultItem, userId, item, cancellationToken);

    public Task SaveManyAsync(string userId, IReadOnlyList<VaultItem> items, CancellationToken cancellationToken = default) =>
        documents.SaveManyAsync(DocumentTypes.VaultItem, userId, items, cancellationToken);

    public Task<bool> DeleteAsync(string userId, string itemId, CancellationToken cancellationToken = default) =>
        documents.DeleteAsync(DocumentTypes.VaultItem, userId, itemId, cancellationToken);
}

internal sealed class FirestoreDrillRepository(FirestoreUserDocuments documents) : IDrillRepository
{
    public async Task<IReadOnlyList<MicroDrill>> ListAsync(string userId, CancellationToken cancellationToken = default) =>
        [.. (await documents.ListAsync(DocumentTypes.Drill, userId, cancellationToken)).OrderByDescending(d => d.CreatedAt)];

    public Task<MicroDrill?> GetAsync(string userId, string drillId, CancellationToken cancellationToken = default) =>
        documents.GetAsync(DocumentTypes.Drill, userId, drillId, cancellationToken);

    public Task SaveAsync(string userId, MicroDrill drill, CancellationToken cancellationToken = default) =>
        documents.SaveAsync(DocumentTypes.Drill, userId, drill, cancellationToken);

    public Task<bool> DeleteAsync(string userId, string drillId, CancellationToken cancellationToken = default) =>
        documents.DeleteAsync(DocumentTypes.Drill, userId, drillId, cancellationToken);
}

internal sealed class FirestoreAiUsageRepository(FirestoreUserDocuments documents, TimeProvider time) : IAiUsageRepository
{
    public Task RecordAsync(string userId, AiUsageRecord record, CancellationToken cancellationToken = default)
    {
        var stored = record.CreatedAt == default ? record with { CreatedAt = DocumentJson.Now(time) } : record;
        return documents.SaveAsync(DocumentTypes.AiUsage, userId, stored, cancellationToken);
    }

    public async Task<int> CountAsync(string userId, DateTimeOffset since, IReadOnlyCollection<string> features, string? keySource = null, CancellationToken cancellationToken = default) =>
        (await ListSinceAsync(userId, since, cancellationToken))
            .Count(r => features.Contains(r.Feature) && (keySource is null || r.KeySource == keySource));

    public async Task<IReadOnlyList<AiUsageRecord>> ListSinceAsync(string userId, DateTimeOffset since, CancellationToken cancellationToken = default) =>
        [.. (await documents.ListAsync(DocumentTypes.AiUsage, userId, cancellationToken))
            .Where(r => r.CreatedAt >= since)
            .OrderByDescending(r => r.CreatedAt)];
}

internal sealed class FirestoreImageRepository(FirestoreUserDocuments documents, TimeProvider time) : IImageRepository
{
    public Task<ImageMetadata?> GetAsync(string userId, string imageId, CancellationToken cancellationToken = default) =>
        documents.GetAsync(DocumentTypes.Image, userId, imageId, cancellationToken);

    public async Task<IReadOnlyList<ImageMetadata>> ListAsync(string userId, CancellationToken cancellationToken = default) =>
        [.. (await documents.ListAsync(DocumentTypes.Image, userId, cancellationToken)).OrderByDescending(i => i.CreatedAt)];

    public Task SaveAsync(string userId, ImageMetadata image, CancellationToken cancellationToken = default)
    {
        var stored = image.CreatedAt == default ? image with { CreatedAt = DocumentJson.Now(time) } : image;
        return documents.SaveAsync(DocumentTypes.Image, userId, stored, cancellationToken);
    }

    public Task<bool> DeleteAsync(string userId, string imageId, CancellationToken cancellationToken = default) =>
        documents.DeleteAsync(DocumentTypes.Image, userId, imageId, cancellationToken);

    public async Task<long> GetTotalBytesAsync(string userId, CancellationToken cancellationToken = default) =>
        (await documents.ListAsync(DocumentTypes.Image, userId, cancellationToken)).Sum(i => i.Bytes);
}

internal sealed class FirestoreBuilderRepository(FirestoreUserDocuments documents) : IBuilderRepository
{
    public async Task<IReadOnlyList<BuilderSession>> ListAsync(string userId, CancellationToken ct) =>
        [.. (await documents.ListAsync(DocumentTypes.Builder, userId, ct)).OrderByDescending(b => b.UpdatedAt)];
    public Task<BuilderSession?> GetAsync(string userId, string id, CancellationToken ct) =>
        documents.GetAsync(DocumentTypes.Builder, userId, id, ct);
    public Task SaveAsync(string userId, BuilderSession session, CancellationToken ct) =>
        documents.SaveAsync(DocumentTypes.Builder, userId, session with { UserId = userId }, ct);
    public Task<BuilderSession?> UpdateAsync(string userId, string id, Func<BuilderSession, BuilderSession> change, CancellationToken ct) =>
        documents.UpdateAsync(DocumentTypes.Builder, userId, id, change, ct);
    public Task<bool> DeleteAsync(string userId, string id, CancellationToken ct) =>
        documents.DeleteAsync(DocumentTypes.Builder, userId, id, ct);
}

internal sealed class FirestoreRateLimiter(FirestoreStore store, TimeProvider time) : IRateLimiter
{
    public async Task<RateLimitResult> CheckAsync(string key, int limit, TimeSpan window, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var windowSeconds = (long)window.TotalSeconds;
        ArgumentOutOfRangeException.ThrowIfLessThan(windowSeconds, 1, nameof(window));

        var now = time.GetUtcNow().ToUnixTimeSeconds();
        var windowStart = now - (now % windowSeconds);
        var id = $"rate:{DocumentId.Hash(key)}:{windowStart.ToString(CultureInfo.InvariantCulture)}";
        var count = await FirestoreStore.IncrementAsync(store.Counters.Document(id), (int)Math.Min(int.MaxValue, windowSeconds + 60), cancellationToken);

        return new RateLimitResult(count <= limit, (int)Math.Max(1, windowStart + windowSeconds - now));
    }
}

internal sealed class FirestoreFreeAiDailyCounter(FirestoreStore store, TimeProvider time) : IFreeAiDailyCounter
{
    private const int TwoDays = 2 * 24 * 60 * 60;

    public Task<long> GetTodayAsync(CancellationToken cancellationToken = default) =>
        FirestoreStore.GetCountAsync(store.Counters.Document(TodayId()), cancellationToken);

    public Task<long> IncrementTodayAsync(CancellationToken cancellationToken = default) =>
        FirestoreStore.IncrementAsync(store.Counters.Document(TodayId()), TwoDays, cancellationToken);

    private string TodayId() => $"free-ai:{time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
}

/// <summary>Error events carry an <c>expireAt</c> 30 days out, which the errors collection's TTL policy acts on.</summary>
internal sealed class FirestoreErrorEventRepository(FirestoreStore store, TimeProvider time) : IErrorEventRepository
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    public Task RecordAsync(ErrorEvent errorEvent, CancellationToken cancellationToken = default)
    {
        var now = DocumentJson.Now(time);
        var stored = ErrorSanitizer.Clean(errorEvent) with { Id = Guid.NewGuid().ToString("N"), CreatedAt = now };
        var document = DocumentJson.ToNode(stored);
        document["day"] = now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return FirestoreStore.UpsertAsync(store.Errors.Document(stored.Id), document, cancellationToken, now + Retention);
    }

    public async Task<IReadOnlyList<ErrorEvent>> ListRecentAsync(int limit, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var rows = await FirestoreStore.QueryAsync(store.Errors.OrderByDescending("createdAt").Limit(limit), cancellationToken);
        return rows.Select(r => r.Deserialize<ErrorEvent>(DocumentJson.Options)!).ToList();
    }

    public async Task<int> CountSinceAsync(DateTimeOffset since, CancellationToken cancellationToken = default)
    {
        var snapshot = await store.Errors.WhereGreaterThanOrEqualTo("createdAt", DocumentJson.Timestamp(since)).Count().GetSnapshotAsync(cancellationToken);
        return (int)(snapshot.Count ?? 0);
    }

    public async Task DetachUserAsync(string userId, CancellationToken cancellationToken)
    {
        var references = await FirestoreStore.QueryReferencesAsync(store.Errors.WhereEqualTo("userId", userId), cancellationToken);
        foreach (var reference in references)
        {
            await FirestoreStore.UpdateAsync(reference, document =>
            {
                document.Remove("userId");
                return document;
            }, cancellationToken, document => FirestoreStore.ReadTimestamp(document, "createdAt") + Retention);
        }
    }
}

internal sealed class FirestoreUserDataRepository(FirestoreUserDocuments documents, FirestoreLookupStore lookups, FirestoreErrorEventRepository errors) : IUserDataRepository
{
    public async Task<UserDataExport> ExportAsync(string userId, CancellationToken cancellationToken = default)
    {
        var rows = await documents.ListAllAsync(userId, cancellationToken);
        var byType = rows.ToLookup(r => r["type"]?.GetValue<string>());

        List<T> All<T>(DocumentType<T> type) => byType[type.Name].Select(r => UserDocuments.FromDocument(type, r)).ToList();

        var account = All(DocumentTypes.Account).SingleOrDefault();
        var settings = All(DocumentTypes.Settings).SingleOrDefault();

        return new UserDataExport
        {
            Account = account is null ? null : account with { PasswordHash = null, SecurityStamp = null },
            Settings = settings is null ? null : settings with { EncryptedApiKeys = new Dictionary<string, string>() },
            SavedApiKeyProviders = settings?.EncryptedApiKeys.Keys.Order().ToList() ?? [],
            Subscription = All(DocumentTypes.Subscription).SingleOrDefault(),
            Prompts = All(DocumentTypes.Prompt).OrderBy(p => p.CreatedAt).ToList(),
            Sessions = All(DocumentTypes.Session).OrderBy(s => s.StartedAt).ToList(),
            Drafts = All(DocumentTypes.Draft).OrderBy(d => d.CreatedAt).ToList(),
            Evaluations = All(DocumentTypes.Evaluation).OrderBy(e => e.CreatedAt).ToList(),
            VaultItems = All(DocumentTypes.VaultItem).OrderBy(v => v.CreatedAt).ToList(),
            BuilderSessions = All(DocumentTypes.Builder),
            MicroDrills = All(DocumentTypes.Drill).OrderBy(d => d.CreatedAt).ToList(),
            AiUsage = All(DocumentTypes.AiUsage).OrderBy(u => u.CreatedAt).ToList(),
            Images = All(DocumentTypes.Image).OrderBy(i => i.CreatedAt).ToList(),
        };
    }

    public Task ImportAsync(string userId, UserDataImport import, CancellationToken cancellationToken = default)
    {
        List<JsonObject> all =
        [
            .. import.Prompts.Select(p => UserDocuments.ToDocument(DocumentTypes.Prompt, userId, p.Source == "curated" ? p with { Source = "custom", UserId = userId } : p with { UserId = userId })),
            .. import.Sessions.Select(s => UserDocuments.ToDocument(DocumentTypes.Session, userId, s)),
            .. import.Drafts.Select(d => UserDocuments.ToDocument(DocumentTypes.Draft, userId, d)),
            .. import.Evaluations.Select(e => UserDocuments.ToDocument(DocumentTypes.Evaluation, userId, e)),
            .. import.VaultItems.Select(v => UserDocuments.ToDocument(DocumentTypes.VaultItem, userId, v)),
            .. import.BuilderSessions.Select(b => UserDocuments.ToDocument(DocumentTypes.Builder, userId, b)),
            .. import.MicroDrills.Select(d => UserDocuments.ToDocument(DocumentTypes.Drill, userId, d)),
        ];

        return documents.SaveDocumentsAsync(userId, all, cancellationToken);
    }

    public async Task DeleteAllAsync(string userId, CancellationToken cancellationToken = default)
    {
        DocumentId.Require(userId, nameof(userId));

        // The same order as the Cosmos DB version: documents, error links, lookups, account.
        var accountId = DocumentTypes.Account.DocumentId(null);
        var ids = (await documents.ListAllAsync(userId, cancellationToken)).Select(r => r["id"]!.GetValue<string>()).ToList();

        await documents.DeleteManyAsync(userId, ids.Where(id => id != accountId).ToList(), cancellationToken);
        await errors.DetachUserAsync(userId, cancellationToken);
        await lookups.DeleteAllForUserAsync(userId, null, cancellationToken);

        if (ids.Contains(accountId))
        {
            await documents.DeleteManyAsync(userId, [accountId], cancellationToken);
        }
    }
}

/// <summary>
/// The admin page's queries. Like the Cosmos DB version they read every user's documents of
/// a type, which is acceptable for a page opened rarely; filtering and grouping run in memory.
/// </summary>
internal sealed class FirestoreAdminRepository(FirestoreStore store, TimeProvider time) : IAdminRepository
{
    public async Task<AccountStats> GetAccountStatsAsync(CancellationToken cancellationToken = default)
    {
        var now = DocumentJson.Now(time);
        var accounts = await ListAsync(DocumentTypes.Account, cancellationToken);
        return new AccountStats(
            accounts.Count,
            accounts.Count(a => a.EmailVerified),
            accounts.Count(a => a.CreatedAt >= now.AddDays(-7)),
            accounts.Count(a => a.CreatedAt >= now.AddDays(-30)));
    }

    public async Task<IReadOnlyList<AdminAccountRow>> ListAccountsAsync(string? emailContains, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var search = emailContains?.Trim().ToLowerInvariant();
        var accounts = (await ListAsync(DocumentTypes.Account, cancellationToken))
            .Where(a => string.IsNullOrEmpty(search) || (a.NormalizedEmail ?? string.Empty).Contains(search, StringComparison.Ordinal))
            .OrderByDescending(a => a.CreatedAt)
            .Take(limit)
            .ToList();

        if (accounts.Count == 0)
        {
            return [];
        }

        var references = accounts.SelectMany(a => new[]
        {
            store.Users.Document(FirestoreStore.PartitionedId(a.Id, DocumentTypes.Settings.DocumentId(null))),
            store.Users.Document(FirestoreStore.PartitionedId(a.Id, DocumentTypes.Subscription.DocumentId(null))),
        });
        var extras = (await store.Database.GetAllSnapshotsAsync(references, cancellationToken))
            .Where(s => s.Exists)
            .Select(FirestoreStore.Decode)
            .ToList();

        string? Extra(string userId, string type, string property) => extras
            .FirstOrDefault(e => e["userId"]!.GetValue<string>() == userId && e["type"]!.GetValue<string>() == type)?[property]?.GetValue<string>();

        return accounts
            .Select(a => new AdminAccountRow(
                a.Id,
                a.Name,
                a.Email,
                a.EmailVerified,
                a.CreatedAt,
                Extra(a.Id, DocumentTypes.Settings.Name, "plan"),
                Extra(a.Id, DocumentTypes.Subscription.Name, "status")))
            .ToList();
    }

    public async Task<IReadOnlyDictionary<string, int>> GetSubscriptionStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        var rows = await QueryTypeAsync(DocumentTypes.Subscription.Name, cancellationToken);
        return rows
            .Select(r => r["status"]?.GetValue<string>())
            .OfType<string>()
            .GroupBy(s => s)
            .ToDictionary(g => g.Key, g => g.Count());
    }

    public async Task<IReadOnlyList<AiUsageTotal>> GetAiUsageTotalsAsync(DateTimeOffset since, CancellationToken cancellationToken = default)
    {
        var rows = await AiUsageSinceAsync(since, cancellationToken);
        return rows
            .GroupBy(r => (Plan: r["plan"]?.GetValue<string>(), KeySource: r["keySource"]!.GetValue<string>()))
            .Select(g => new AiUsageTotal(g.Key.Plan, g.Key.KeySource, g.Sum(r => r["costUsd"]?.GetValue<double>() ?? 0), g.Count()))
            .ToList();
    }

    public async Task<int> CountAiCallsAsync(DateTimeOffset since, IReadOnlyCollection<string> features, CancellationToken cancellationToken = default) =>
        (await AiUsageSinceAsync(since, cancellationToken)).Count(r => features.Contains(r["feature"]!.GetValue<string>()));

    public async Task<IReadOnlyList<UserAiUsage>> GetAiUsageByUserAsync(IReadOnlyCollection<string> userIds, DateTimeOffset since, IReadOnlyCollection<string> countedFeatures, CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
        {
            return [];
        }

        var rows = await AiUsageSinceAsync(since, cancellationToken);
        return rows
            .Where(r => userIds.Contains(r["userId"]!.GetValue<string>()))
            .GroupBy(r => r["userId"]!.GetValue<string>())
            .Select(g => new UserAiUsage(
                g.Key,
                g.Count(r => countedFeatures.Contains(r["feature"]!.GetValue<string>())),
                g.Where(r => r["keySource"]?.GetValue<string>() == "platform").Sum(r => r["costUsd"]?.GetValue<double>() ?? 0)))
            .ToList();
    }

    public async Task<IReadOnlyList<SavedApiKeys>> ListSavedApiKeysAsync(CancellationToken cancellationToken = default)
    {
        var rows = await QueryTypeAsync(DocumentTypes.Settings.Name, cancellationToken);
        return [.. rows
            .Where(r => r["encryptedApiKeys"] is JsonObject { Count: > 0 })
            .Select(r => new SavedApiKeys(
                r["userId"]!.GetValue<string>(),
                r["encryptedApiKeys"]!.AsObject()
                    .Select(p => (p.Key, Value: p.Value is JsonValue v && v.TryGetValue<string>(out var text) ? text : null))
                    .Where(p => p.Value is not null)
                    .ToDictionary(p => p.Key, p => p.Value!)))];
    }

    private async Task<List<JsonObject>> AiUsageSinceAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        // A range on createdAt alone needs only its automatic index; the type is checked here.
        var rows = await FirestoreStore.QueryAsync(store.Users.WhereGreaterThanOrEqualTo("createdAt", DocumentJson.Timestamp(since)), cancellationToken);
        return rows.Where(r => r["type"]?.GetValue<string>() == DocumentTypes.AiUsage.Name).ToList();
    }

    private Task<List<JsonObject>> QueryTypeAsync(string type, CancellationToken cancellationToken) =>
        FirestoreStore.QueryAsync(store.Users.WhereEqualTo("type", type), cancellationToken);

    private async Task<List<T>> ListAsync<T>(DocumentType<T> type, CancellationToken cancellationToken) =>
        (await QueryTypeAsync(type.Name, cancellationToken)).Select(r => UserDocuments.FromDocument(type, r)).ToList();
}
