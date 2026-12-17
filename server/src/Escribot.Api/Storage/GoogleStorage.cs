using System.Net;
using Google;
using Google.Cloud.Firestore;
using Google.Cloud.Storage.V1;

namespace Escribot.Api.Storage;

/// <summary>
/// Where the app keeps its data: Azure (Cosmos DB and Blob Storage, the default) or Google
/// Cloud (Firestore and Cloud Storage). Bound from the <c>Storage</c> section, so as
/// environment variables <c>Storage__Provider</c>, <c>Storage__GoogleProjectId</c> and
/// <c>Storage__FilesBucket</c>.
/// </summary>
internal sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public const string Azure = "azure";

    public const string Google = "google";

    public string Provider { get; set; } = Azure;

    /// <summary>The Google Cloud project that holds the Firestore database.</summary>
    public string? GoogleProjectId { get; set; }

    /// <summary>
    /// The Firestore database id. The project's <c>(default)</c> database unless set.
    /// </summary>
    public string? FirestoreDatabaseId { get; set; }

    /// <summary>The Cloud Storage bucket that holds uploaded files.</summary>
    public string? FilesBucket { get; set; }

    public bool IsGoogle => string.Equals(Provider, Google, StringComparison.OrdinalIgnoreCase);
}

internal sealed class FirestoreDocumentDatabase(FirestoreDb db) : IDocumentDatabase
{
    public async Task PingAsync(CancellationToken cancellationToken)
    {
        // Listing collections is one cheap call that needs the database to be reachable.
        await foreach (var _ in db.ListRootCollectionsAsync().WithCancellation(cancellationToken))
        {
            break;
        }
    }
}

/// <summary>Files in one Cloud Storage bucket, the counterpart of <see cref="BlobFileStore"/>.</summary>
internal sealed class CloudStorageFileStore(StorageClient client, string bucket) : IFileStore
{
    public async Task SaveAsync(string name, ReadOnlyMemory<byte> content, string contentType, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(content.ToArray(), writable: false);
        await client.UploadObjectAsync(bucket, name, contentType, stream, cancellationToken: cancellationToken);
    }

    public async Task<byte[]?> ReadAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new MemoryStream();
            await client.DownloadObjectAsync(bucket, name, stream, cancellationToken: cancellationToken);
            return stream.ToArray();
        }
        catch (GoogleApiException ex) when (ex.HttpStatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            await client.DeleteObjectAsync(bucket, name, cancellationToken: cancellationToken);
        }
        catch (GoogleApiException ex) when (ex.HttpStatusCode == HttpStatusCode.NotFound)
        {
        }
    }

    public async Task PingAsync(CancellationToken cancellationToken)
    {
        // Listing at most one object needs only object read access on the bucket.
        await foreach (var _ in client.ListObjectsAsync(bucket, options: new ListObjectsOptions { PageSize = 1 }).WithCancellation(cancellationToken))
        {
            break;
        }
    }
}
