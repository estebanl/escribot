using System.Text.Json.Nodes;
using Escribot.Api.Data.Cosmos;
using Escribot.DataModel;
using Google.Cloud.Firestore;
using Grpc.Core;

namespace Escribot.Api.Data.Firestore;

/// <summary>
/// The Firestore counterpart of <see cref="CosmosStore"/>: the collections, and the few
/// document operations the Firestore repositories are built from.
/// <para>
/// Each stored document keeps the exact JSON the Cosmos DB layer would store, in the
/// <c>_json</c> field, so records round-trip through the same <see cref="DocumentJson"/>
/// rules. A few top-level values are copied beside it as Firestore fields, only so that
/// queries can filter on them. Every query here is an equality filter (or one range
/// filter on its own), which Firestore's automatic single-field indexes serve without any
/// composite index; ordering and the remaining filters run in memory.
/// </para>
/// <para>
/// Cosmos DB partitions become a <c>partition:id</c> document id plus an equality filter
/// on the partition field, so one user's documents are still reached only through their
/// user id.
/// </para>
/// </summary>
internal sealed class FirestoreStore(FirestoreDb db)
{
    private const string JsonField = "_json";

    /// <summary>The Firestore field that a collection's TTL policy deletes documents by.</summary>
    public const string ExpireAtField = "expireAt";

    /// <summary>Matches <see cref="CosmosStore.MaxBatchSize"/>, well under Firestore's 500.</summary>
    public const int MaxBatchSize = CosmosStore.MaxBatchSize;

    private const int MaxConcurrencyRetries = 20;

    private const string CountField = "count";

    /// <summary>The top-level values copied out of the JSON so that queries can filter on them.</summary>
    private static readonly string[] QueryFields = ["type", "userId", "pk", "kind", "day", "createdAt"];

    /// <summary>Every field <see cref="Encode"/> can write.</summary>
    private static readonly string[] ManagedFields = [JsonField, ExpireAtField, .. QueryFields];

    public FirestoreDb Database => db;

    public CollectionReference Users => db.Collection(DataModelSchema.Users.Name);

    public CollectionReference Shared => db.Collection(DataModelSchema.Shared.Name);

    public CollectionReference Lookups => db.Collection(DataModelSchema.Lookups.Name);

    public CollectionReference Counters => db.Collection(DataModelSchema.Counters.Name);

    public CollectionReference Errors => db.Collection(DataModelSchema.Errors.Name);

    /// <summary>
    /// The Firestore document id of a document that Cosmos DB would keep in a partition.
    /// Partition keys are ids that cannot hold ':', so the first ':' always separates them.
    /// </summary>
    public static string PartitionedId(string partitionKey, string id) => $"{partitionKey}:{id}";

    public static async Task<JsonObject?> ReadAsync(DocumentReference document, CancellationToken cancellationToken)
    {
        var snapshot = await document.GetSnapshotAsync(cancellationToken);
        return snapshot.Exists ? Decode(snapshot) : null;
    }

    /// <summary>Returns false if a document with that id already exists.</summary>
    public static async Task<bool> CreateAsync(DocumentReference document, JsonObject value, CancellationToken cancellationToken, DateTimeOffset? expireAt = null)
    {
        return await CreateFieldsAsync(document, Encode(value, expireAt), cancellationToken);
    }

    /// <summary>
    /// Creates the document from raw fields. Returns false if it already exists. Firestore may
    /// abort a write that contends with others on the same document (the emulator does so for
    /// concurrent creates); an aborted create wrote nothing, so it is simply tried again.
    /// </summary>
    private static async Task<bool> CreateFieldsAsync(DocumentReference document, IDictionary<string, object?> fields, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await document.CreateAsync(fields, cancellationToken);
                return true;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.AlreadyExists)
            {
                return false;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Aborted && attempt < MaxConcurrencyRetries)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(20, 100) * attempt), cancellationToken);
            }
        }
    }

    public static Task UpsertAsync(DocumentReference document, JsonObject value, CancellationToken cancellationToken, DateTimeOffset? expireAt = null) =>
        document.SetAsync(Encode(value, expireAt), cancellationToken: cancellationToken);

    /// <summary>Returns false if there was no such document. Only one concurrent caller gets true.</summary>
    public static async Task<bool> DeleteAsync(DocumentReference document, CancellationToken cancellationToken)
    {
        try
        {
            await document.DeleteAsync(Precondition.MustExist, cancellationToken);
            return true;
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return false;
        }
    }

    // Conditional writes use optimistic concurrency, like the Cosmos DB layer's ETags: read,
    // then write only if the document's update time is still the one read, else start again.
    // Firestore transactions would lock the document instead (server-side clients lock
    // pessimistically), and contending transactions then wait on each other and time out.

    /// <summary>See <see cref="CosmosStore.DeleteIfAsync"/>.</summary>
    public static async Task<bool> DeleteIfAsync(DocumentReference document, Func<JsonObject, bool> condition, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaxConcurrencyRetries; attempt++)
        {
            var snapshot = await document.GetSnapshotAsync(cancellationToken);
            if (!snapshot.Exists || !condition(Decode(snapshot)))
            {
                return false;
            }

            try
            {
                await document.DeleteAsync(Precondition.LastUpdated(snapshot.UpdateTime!.Value), cancellationToken);
                return true;
            }
            catch (RpcException ex) when (IsConflict(ex))
            {
                await BackOffAsync(attempt, cancellationToken);
            }
        }

        throw new InvalidOperationException("The document kept changing while it was being deleted.");
    }

    /// <summary>
    /// See <see cref="CosmosStore.UpdateAsync"/>. <paramref name="expireAt"/> gives the
    /// updated document's TTL time, if it has one.
    /// </summary>
    public static async Task<JsonObject?> UpdateAsync(DocumentReference document, Func<JsonObject, JsonObject?> change, CancellationToken cancellationToken, Func<JsonObject, DateTimeOffset?>? expireAt = null)
    {
        for (var attempt = 0; attempt < MaxConcurrencyRetries; attempt++)
        {
            var snapshot = await document.GetSnapshotAsync(cancellationToken);
            if (!snapshot.Exists)
            {
                return null;
            }

            var current = Decode(snapshot);
            var updated = change(current);
            if (updated is null)
            {
                return current;
            }

            // An update with every managed field, removing the ones the new version lacks,
            // replaces the document as a whole.
            var fields = Encode(updated, expireAt?.Invoke(updated));
            var replacement = ManagedFields.ToDictionary(f => new FieldPath(f), f => fields.TryGetValue(f, out var value) ? value! : FieldValue.Delete);
            try
            {
                await document.UpdateAsync(replacement, Precondition.LastUpdated(snapshot.UpdateTime!.Value), cancellationToken);
                return updated;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
            {
                return null;
            }
            catch (RpcException ex) when (IsConflict(ex))
            {
                await BackOffAsync(attempt, cancellationToken);
            }
        }

        throw new InvalidOperationException("The document kept changing while it was being updated.");
    }

    /// <summary>Another writer got there first (or, in the emulator, held the document).</summary>
    private static bool IsConflict(RpcException ex) =>
        ex.StatusCode is StatusCode.FailedPrecondition or StatusCode.Aborted;

    private static Task BackOffAsync(int attempt, CancellationToken cancellationToken) =>
        Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(10, 50) * (attempt + 1)), cancellationToken);

    /// <summary>
    /// See <see cref="CosmosStore.IncrementAsync"/>: adds one to the counter and returns the
    /// caller's own number, so concurrent callers each get a different one.
    /// <para>
    /// A read-modify-write transaction on one hot document makes concurrent callers queue for
    /// its lock (server-side Firestore clients lock pessimistically) and time out. Instead each
    /// caller claims the next free slot document, <c>id#n</c>: creating a document is atomic,
    /// so every n is claimed once, and since a caller only moves past a slot that is taken the
    /// numbers stay 1, 2, 3, ... The counter document itself is then raised with Firestore's
    /// atomic increment, which needs no lock, and is what <see cref="GetCountAsync"/> reads.
    /// Every slot below the counter's value is already taken, so callers start from there.
    /// </para>
    /// </summary>
    public static async Task<long> IncrementAsync(DocumentReference document, int timeToLiveSeconds, CancellationToken cancellationToken)
    {
        var expireAt = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow.AddSeconds(timeToLiveSeconds));
        var number = await GetCountAsync(document, cancellationToken) + 1;
        while (true)
        {
            var slot = document.Parent.Document($"{document.Id}#{number}");
            if (await CreateFieldsAsync(slot, new Dictionary<string, object?> { [ExpireAtField] = expireAt }, cancellationToken))
            {
                break;
            }

            number++;
        }

        await document.SetAsync(
            new Dictionary<string, object> { [CountField] = FieldValue.Increment(1), [ExpireAtField] = expireAt },
            SetOptions.MergeAll,
            cancellationToken);
        return number;
    }

    /// <summary>The value of a counter that <see cref="IncrementAsync"/> raises; zero if it does not exist.</summary>
    public static async Task<long> GetCountAsync(DocumentReference document, CancellationToken cancellationToken)
    {
        var snapshot = await document.GetSnapshotAsync(cancellationToken);
        return snapshot.Exists && snapshot.TryGetValue<long>(CountField, out var count) ? count : 0;
    }

    public static async Task<List<JsonObject>> QueryAsync(Query query, CancellationToken cancellationToken)
    {
        var snapshot = await query.GetSnapshotAsync(cancellationToken);
        return snapshot.Documents.Select(Decode).ToList();
    }

    public static async Task<List<DocumentReference>> QueryReferencesAsync(Query query, CancellationToken cancellationToken)
    {
        // Selecting no fields reads only the document names.
        var snapshot = await query.Select(FieldPath.DocumentId).GetSnapshotAsync(cancellationToken);
        return snapshot.Documents.Select(d => d.Reference).ToList();
    }

    /// <summary>
    /// Applies the writes as one transaction per batch of <see cref="MaxBatchSize"/>, in the
    /// order given, like <see cref="CosmosStore.BatchAsync{T}"/>.
    /// </summary>
    public async Task BatchAsync<T>(IReadOnlyList<T> items, Action<WriteBatch, T> add, CancellationToken cancellationToken)
    {
        foreach (var chunk in items.Chunk(MaxBatchSize))
        {
            var batch = db.StartBatch();
            foreach (var item in chunk)
            {
                add(batch, item);
            }

            await batch.CommitAsync(cancellationToken);
        }
    }

    public static Dictionary<string, object?> Encode(JsonObject value, DateTimeOffset? expireAt = null)
    {
        var fields = new Dictionary<string, object?> { [JsonField] = value.ToJsonString() };
        foreach (var name in QueryFields)
        {
            if (value[name] is JsonValue scalar)
            {
                fields[name] = scalar.GetValueKind() switch
                {
                    System.Text.Json.JsonValueKind.String => scalar.GetValue<string>(),
                    System.Text.Json.JsonValueKind.True => true,
                    System.Text.Json.JsonValueKind.False => false,
                    System.Text.Json.JsonValueKind.Number => scalar.GetValue<double>(),
                    _ => null,
                };
            }
        }

        if (expireAt is { } expires)
        {
            fields[ExpireAtField] = Timestamp.FromDateTimeOffset(expires);
        }

        return fields;
    }

    /// <summary>A stored timestamp (see <see cref="DocumentJson.Timestamp"/>), or null if absent.</summary>
    public static DateTimeOffset? ReadTimestamp(JsonObject document, string property) =>
        document[property] is JsonValue value
            ? DateTimeOffset.Parse(value.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal)
            : null;

    public static JsonObject Decode(DocumentSnapshot snapshot) =>
        JsonNode.Parse(snapshot.GetValue<string>(JsonField))!.AsObject();
}
