using System.Text.Json.Nodes;
using Escribot.Api.Data.Cosmos;
using Escribot.Api.Data.Models;
using Google.Cloud.Firestore;

namespace Escribot.Api.Data.Firestore;

/// <summary>
/// The Firestore counterpart of <see cref="LookupStore"/>, with the same document shape
/// and the same reservation rules. Its constants and email normalisation are shared.
/// </summary>
internal sealed class FirestoreLookupStore(FirestoreStore store, TimeProvider time)
{
    private const string PendingProperty = "pending";

    private DocumentReference Reference(string kind, string key) => store.Lookups.Document(Id(kind, key));

    private static string Id(string kind, string key) => $"{kind}:{DocumentId.Hash(key)}";

    public Task<bool> TryCreateAsync(string kind, string key, string userId, DateTimeOffset? expiresAt, CancellationToken cancellationToken) =>
        FirestoreStore.CreateAsync(Reference(kind, key), Document(Id(kind, key), kind, userId, DocumentJson.Now(time), expiresAt), cancellationToken, expiresAt);

    public Task<bool> TryReserveAsync(string kind, string key, string userId, CancellationToken cancellationToken) =>
        FirestoreStore.CreateAsync(Reference(kind, key), Document(Id(kind, key), kind, userId, DocumentJson.Now(time), null, pending: true), cancellationToken);

    public async Task<bool> ConfirmAsync(string kind, string key, string userId, CancellationToken cancellationToken)
    {
        var result = await FirestoreStore.UpdateAsync(Reference(kind, key), current =>
        {
            if (Owner(current) != userId || !IsPending(current))
            {
                return null;
            }

            current.Remove(PendingProperty);
            return current;
        }, cancellationToken, ExpiresAt);

        return result is not null && Owner(result) == userId;
    }

    public async Task<bool> TryTakeOverAsync(string kind, string key, string fromUserId, string userId, CancellationToken cancellationToken)
    {
        var taken = false;
        var result = await FirestoreStore.UpdateAsync(Reference(kind, key), current =>
        {
            taken = Owner(current) == fromUserId && IsPending(current);
            return taken ? Document(Id(kind, key), kind, userId, DocumentJson.Now(time), null, pending: true) : null;
        }, cancellationToken, ExpiresAt);

        return result is not null && taken;
    }

    public Task<bool> DeleteReservationAsync(string kind, string key, string userId, CancellationToken cancellationToken) =>
        FirestoreStore.DeleteIfAsync(Reference(kind, key), current => Owner(current) == userId && IsPending(current), cancellationToken);

    public async Task<LookupEntry?> FindAsync(string kind, string key, CancellationToken cancellationToken)
    {
        var document = await FirestoreStore.ReadAsync(Reference(kind, key), cancellationToken);
        if (document is null)
        {
            return null;
        }

        var entry = new LookupEntry(
            Owner(document),
            FirestoreStore.ReadTimestamp(document, "createdAt")!.Value,
            FirestoreStore.ReadTimestamp(document, "expiresAt"),
            IsPending(document));

        // Firestore's TTL policy deletes expired documents within about a day, so check as well.
        return entry.ExpiresAt is { } expiresAt && expiresAt <= DocumentJson.Now(time) ? null : entry;
    }

    public async Task<bool> ReplaceAsync(string kind, string key, string userId, DateTimeOffset createdAt, DateTimeOffset? expiresAt, CancellationToken cancellationToken)
    {
        var updated = await FirestoreStore.UpdateAsync(Reference(kind, key), _ => Document(Id(kind, key), kind, userId, createdAt, expiresAt), cancellationToken, ExpiresAt);
        return updated is not null;
    }

    public Task<bool> DeleteAsync(string kind, string key, CancellationToken cancellationToken) =>
        FirestoreStore.DeleteAsync(Reference(kind, key), cancellationToken);

    /// <summary>See <see cref="LookupStore.DeleteAllForUserAsync"/>: the email lookup goes last.</summary>
    public async Task DeleteAllForUserAsync(string userId, string? kind, CancellationToken cancellationToken)
    {
        Query query = store.Lookups.WhereEqualTo("userId", userId);
        if (kind is not null)
        {
            query = query.WhereEqualTo("kind", kind);
        }

        var references = await FirestoreStore.QueryReferencesAsync(query, cancellationToken);
        foreach (var reference in references.OrderBy(r => r.Id.StartsWith($"{LookupStore.Email}:", StringComparison.Ordinal)))
        {
            await FirestoreStore.DeleteAsync(reference, cancellationToken);
        }
    }

    private static string Owner(JsonObject document) => document["userId"]!.GetValue<string>();

    private static bool IsPending(JsonObject document) => document[PendingProperty]?.GetValue<bool>() == true;

    private static DateTimeOffset? ExpiresAt(JsonObject document) => FirestoreStore.ReadTimestamp(document, "expiresAt");

    private static JsonObject Document(string id, string kind, string userId, DateTimeOffset createdAt, DateTimeOffset? expiresAt, bool pending = false)
    {
        var document = new JsonObject
        {
            ["id"] = id,
            ["kind"] = kind,
            ["userId"] = userId,
            ["createdAt"] = DocumentJson.Timestamp(createdAt),
        };

        if (pending)
        {
            document[PendingProperty] = true;
        }

        if (expiresAt is { } expires)
        {
            document["expiresAt"] = DocumentJson.Timestamp(expires);
        }

        return document;
    }
}

internal sealed class FirestoreFreeAllowanceClaims(FirestoreLookupStore lookups) : IFreeAllowanceClaims
{
    public async Task<bool> ClaimAsync(string mailbox, string userId, CancellationToken cancellationToken = default)
    {
        DocumentId.Require(userId, nameof(userId));
        if (await lookups.TryCreateAsync(LookupStore.FreeMailbox, mailbox, userId, null, cancellationToken))
        {
            return true;
        }

        return (await lookups.FindAsync(LookupStore.FreeMailbox, mailbox, cancellationToken))?.UserId == userId;
    }
}

internal sealed class FirestoreAuthSessionStore(FirestoreLookupStore lookups) : IAuthSessionStore
{
    public async Task CreateAsync(string token, string userId, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
    {
        DocumentId.Require(userId, nameof(userId));
        if (!await lookups.TryCreateAsync(LookupStore.SessionToken, token, userId, expiresAt, cancellationToken))
        {
            throw new InvalidOperationException("A session with this token already exists.");
        }
    }

    public async Task<AuthSession?> FindAsync(string token, CancellationToken cancellationToken = default)
    {
        var entry = await lookups.FindAsync(LookupStore.SessionToken, token, cancellationToken);
        return entry is null ? null : new AuthSession(entry.UserId, entry.CreatedAt, entry.ExpiresAt!.Value);
    }

    public async Task<bool> ExtendAsync(string token, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
    {
        var entry = await lookups.FindAsync(LookupStore.SessionToken, token, cancellationToken);
        return entry is not null
            && await lookups.ReplaceAsync(LookupStore.SessionToken, token, entry.UserId, entry.CreatedAt, expiresAt, cancellationToken);
    }

    public Task RemoveAsync(string token, CancellationToken cancellationToken = default) =>
        lookups.DeleteAsync(LookupStore.SessionToken, token, cancellationToken);

    public Task RemoveAllForUserAsync(string userId, CancellationToken cancellationToken = default) =>
        lookups.DeleteAllForUserAsync(userId, LookupStore.SessionToken, cancellationToken);
}

internal sealed class FirestoreOneTimeTokenStore(FirestoreLookupStore lookups) : IOneTimeTokenStore
{
    public async Task CreateAsync(OneTimeTokenPurpose purpose, string token, string userId, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
    {
        DocumentId.Require(userId, nameof(userId));
        if (!await lookups.TryCreateAsync(Kind(purpose), token, userId, expiresAt, cancellationToken))
        {
            throw new InvalidOperationException("This token already exists.");
        }
    }

    public async Task<string?> FindUserIdAsync(OneTimeTokenPurpose purpose, string token, CancellationToken cancellationToken = default) =>
        (await lookups.FindAsync(Kind(purpose), token, cancellationToken))?.UserId;

    public async Task<string?> RedeemAsync(OneTimeTokenPurpose purpose, string token, CancellationToken cancellationToken = default)
    {
        var entry = await lookups.FindAsync(Kind(purpose), token, cancellationToken);
        if (entry is null)
        {
            return null;
        }

        // Deleting is what uses the token up: only one caller's delete finds the document.
        return await lookups.DeleteAsync(Kind(purpose), token, cancellationToken) ? entry.UserId : null;
    }

    public Task RemoveAllForUserAsync(OneTimeTokenPurpose purpose, string userId, CancellationToken cancellationToken = default) =>
        lookups.DeleteAllForUserAsync(userId, Kind(purpose), cancellationToken);

    private static string Kind(OneTimeTokenPurpose purpose) => purpose switch
    {
        OneTimeTokenPurpose.EmailVerification => LookupStore.EmailVerificationToken,
        OneTimeTokenPurpose.PasswordReset => LookupStore.PasswordResetToken,
        _ => throw new ArgumentOutOfRangeException(nameof(purpose)),
    };
}
