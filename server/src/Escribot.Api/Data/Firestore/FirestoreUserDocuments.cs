using System.Text.Json;
using System.Text.Json.Nodes;
using Escribot.Api.Data.Cosmos;
using Google.Cloud.Firestore;

namespace Escribot.Api.Data.Firestore;

/// <summary>
/// Typed access to the users collection, like <see cref="UserDocuments"/>. Every operation
/// names the user, and reaches only documents whose id starts with that user's id and
/// whose <c>userId</c> field is that user.
/// </summary>
internal sealed class FirestoreUserDocuments(FirestoreStore store)
{
    private DocumentReference Reference(string userId, string documentId) =>
        store.Users.Document(FirestoreStore.PartitionedId(userId, documentId));

    /// <summary>All of the user's documents, of every type.</summary>
    public Query UserQuery(string userId) => store.Users.WhereEqualTo("userId", userId);

    public async Task<T?> GetAsync<T>(DocumentType<T> type, string userId, string? id, CancellationToken cancellationToken)
        where T : class
    {
        if (!IsValid(type, userId, id))
        {
            return null;
        }

        var document = await FirestoreStore.ReadAsync(Reference(userId, type.DocumentId(id)), cancellationToken);
        return document is null ? null : UserDocuments.FromDocument(type, document);
    }

    public Task SaveAsync<T>(DocumentType<T> type, string userId, T value, CancellationToken cancellationToken)
    {
        var document = UserDocuments.ToDocument(type, DocumentId.Require(userId, nameof(userId)), value);
        return FirestoreStore.UpsertAsync(Reference(userId, document["id"]!.GetValue<string>()), document, cancellationToken);
    }

    /// <summary>Returns false if the document already exists.</summary>
    public Task<bool> CreateAsync<T>(DocumentType<T> type, string userId, T value, CancellationToken cancellationToken)
    {
        var document = UserDocuments.ToDocument(type, DocumentId.Require(userId, nameof(userId)), value);
        return FirestoreStore.CreateAsync(Reference(userId, document["id"]!.GetValue<string>()), document, cancellationToken);
    }

    public Task SaveManyAsync<T>(DocumentType<T> type, string userId, IReadOnlyList<T> values, CancellationToken cancellationToken)
    {
        DocumentId.Require(userId, nameof(userId));
        if (values.Count > FirestoreStore.MaxBatchSize)
        {
            throw new ArgumentException($"At most {FirestoreStore.MaxBatchSize} documents can be saved together.", nameof(values));
        }

        return SaveDocumentsAsync(userId, values.Select(v => UserDocuments.ToDocument(type, userId, v)).ToList(), cancellationToken);
    }

    public async Task<bool> DeleteAsync<T>(DocumentType<T> type, string userId, string? id, CancellationToken cancellationToken)
    {
        if (!IsValid(type, userId, id))
        {
            return false;
        }

        return await FirestoreStore.DeleteAsync(Reference(userId, type.DocumentId(id)), cancellationToken);
    }

    public async Task<T?> DeleteIfAsync<T>(DocumentType<T> type, string userId, string? id, Func<T, bool> condition, CancellationToken cancellationToken)
        where T : class
    {
        if (!IsValid(type, userId, id))
        {
            return null;
        }

        T? deleted = null;
        var done = await FirestoreStore.DeleteIfAsync(Reference(userId, type.DocumentId(id)), document =>
        {
            deleted = UserDocuments.FromDocument(type, document);
            return condition(deleted);
        }, cancellationToken);

        return done ? deleted : null;
    }

    /// <summary>Returning the same instance from <paramref name="change"/> skips the write.</summary>
    public async Task<T?> UpdateAsync<T>(DocumentType<T> type, string userId, string? id, Func<T, T> change, CancellationToken cancellationToken)
        where T : class
    {
        if (!IsValid(type, userId, id))
        {
            return null;
        }

        T? result = null;
        var found = await FirestoreStore.UpdateAsync(Reference(userId, type.DocumentId(id)), document =>
        {
            var current = UserDocuments.FromDocument(type, document);
            result = change(current);
            return ReferenceEquals(result, current) || result.Equals(current) ? null : UserDocuments.ToDocument(type, userId, result);
        }, cancellationToken);

        return found is null ? null : result;
    }

    /// <summary>The user's documents of one type, in no particular order.</summary>
    public async Task<IReadOnlyList<T>> ListAsync<T>(DocumentType<T> type, string userId, CancellationToken cancellationToken)
    {
        if (!DocumentId.IsValid(userId))
        {
            return [];
        }

        var documents = await FirestoreStore.QueryAsync(UserQuery(userId).WhereEqualTo("type", type.Name), cancellationToken);
        return documents.Select(d => UserDocuments.FromDocument(type, d)).ToList();
    }

    /// <summary>Every document the user owns, as stored.</summary>
    public async Task<List<JsonObject>> ListAllAsync(string userId, CancellationToken cancellationToken) =>
        DocumentId.IsValid(userId) ? await FirestoreStore.QueryAsync(UserQuery(userId), cancellationToken) : [];

    /// <summary>
    /// Saves documents of any types for one user, in transactions of at most
    /// <see cref="FirestoreStore.MaxBatchSize"/> writes and, with a margin under
    /// Firestore's 10 MB request limit, 8 MB.
    /// </summary>
    public async Task SaveDocumentsAsync(string userId, IReadOnlyList<JsonObject> documents, CancellationToken cancellationToken)
    {
        const int MaxBatchBytes = 8_000_000;
        DocumentId.Require(userId, nameof(userId));

        var batch = new List<JsonObject>();
        var batchBytes = 0;
        foreach (var document in documents)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(document).Length;
            if (batch.Count > 0 && (batch.Count == FirestoreStore.MaxBatchSize || batchBytes + bytes > MaxBatchBytes))
            {
                await FlushAsync();
            }

            batch.Add(document);
            batchBytes += bytes;
        }

        if (batch.Count > 0)
        {
            await FlushAsync();
        }

        async Task FlushAsync()
        {
            await store.BatchAsync(batch, (writes, document) =>
                writes.Set(Reference(userId, document["id"]!.GetValue<string>()), FirestoreStore.Encode(document)), cancellationToken);
            batch.Clear();
            batchBytes = 0;
        }
    }

    /// <summary>Deletes the user's documents with those stored ids, in batches.</summary>
    public Task DeleteManyAsync(string userId, IReadOnlyList<string> documentIds, CancellationToken cancellationToken) =>
        store.BatchAsync(documentIds, (writes, id) => writes.Delete(Reference(userId, id)), cancellationToken);

    private static bool IsValid<T>(DocumentType<T> type, string userId, string? id) =>
        DocumentId.IsValid(userId) && (type.IsSingleton || DocumentId.IsValid(id));
}
