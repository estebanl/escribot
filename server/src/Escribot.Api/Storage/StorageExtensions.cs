using Escribot.Api.Data;
using Escribot.Api.Data.Firestore;
using Google.Cloud.Firestore;
using Google.Cloud.Storage.V1;

namespace Escribot.Api.Storage;

internal static class StorageExtensions
{
    /// <summary>Connection name of the Cosmos DB account, as declared in the AppHost.</summary>
    public const string CosmosConnectionName = "cosmos";

    /// <summary>Connection name of the blob service, as declared in the AppHost.</summary>
    public const string BlobsConnectionName = "blobs";

    private static readonly TimeSpan HealthCheckTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Registers the document database and file store named by <see cref="StorageOptions.Provider"/>:
    /// Cosmos DB and Blob Storage through the Aspire client integrations (the default), or
    /// Firestore and Cloud Storage. Either way the app's own interfaces sit over them.
    /// </summary>
    public static IHostApplicationBuilder AddStorage(this IHostApplicationBuilder builder)
    {
        var options = builder.Configuration.GetSection(StorageOptions.SectionName).Get<StorageOptions>() ?? new StorageOptions();
        if (options.IsGoogle)
        {
            AddGoogleStorage(builder, options);
        }
        else
        {
            // The integrations' own health checks are off: readiness goes through our
            // interfaces instead, so it tests the same path the app uses.
            builder.AddAzureCosmosClient(
                CosmosConnectionName,
                settings => settings.DisableHealthChecks = true,
                (_, options) => DataExtensions.ConfigureCosmosClient(options));
            builder.AddAzureBlobServiceClient(BlobsConnectionName, settings => settings.DisableHealthChecks = true);

            builder.Services.AddSingleton<IDocumentDatabase, CosmosDocumentDatabase>();
            builder.Services.AddSingleton<IFileStore, BlobFileStore>();
            builder.Services.AddRepositories();
        }

        builder.Services.AddHealthChecks()
            .AddCheck<DocumentDatabaseHealthCheck>("document-database", tags: ["ready"], timeout: HealthCheckTimeout)
            .AddCheck<FileStoreHealthCheck>("file-store", tags: ["ready"], timeout: HealthCheckTimeout);

        return builder;
    }

    /// <summary>
    /// Firestore and Cloud Storage, signed in with Application Default Credentials (the
    /// Cloud Run service account). <c>FIRESTORE_EMULATOR_HOST</c> points Firestore at the
    /// emulator instead.
    /// </summary>
    private static void AddGoogleStorage(IHostApplicationBuilder builder, StorageOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.GoogleProjectId))
        {
            throw new InvalidOperationException("Storage:GoogleProjectId is required when Storage:Provider is google (environment variable Storage__GoogleProjectId).");
        }

        builder.Services.AddSingleton(_ => new FirestoreDbBuilder
        {
            ProjectId = options.GoogleProjectId,
            DatabaseId = string.IsNullOrWhiteSpace(options.FirestoreDatabaseId) ? null : options.FirestoreDatabaseId,
            EmulatorDetection = Google.Api.Gax.EmulatorDetection.EmulatorOrProduction,
        }.Build());
        builder.Services.AddSingleton<IDocumentDatabase, FirestoreDocumentDatabase>();

        if (string.IsNullOrWhiteSpace(options.FilesBucket))
        {
            throw new InvalidOperationException("Storage:FilesBucket is required when Storage:Provider is google (environment variable Storage__FilesBucket).");
        }

        builder.Services.AddSingleton(_ => StorageClient.Create());
        builder.Services.AddSingleton<IFileStore>(s => new CloudStorageFileStore(s.GetRequiredService<StorageClient>(), options.FilesBucket));
        builder.Services.AddFirestoreRepositories();
    }

    /// <summary>
    /// Creates the storage clients before the app accepts requests, so a missing connection
    /// setting stops the app at startup instead of failing on the first request. Creating
    /// the clients makes no network call; reachability is what the health checks report.
    /// </summary>
    public static WebApplication EnsureStorageConfigured(this WebApplication app)
    {
        app.Services.GetRequiredService<IDocumentDatabase>();
        app.Services.GetRequiredService<IFileStore>();

        return app;
    }
}
