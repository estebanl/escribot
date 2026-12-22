using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Escribot.Api.Data.Firestore;

internal static class FirestoreDataExtensions
{
    /// <summary>
    /// Registers the repositories over Firestore, the counterpart of
    /// <see cref="DataExtensions.AddRepositories"/>. Expects a <see cref="Google.Cloud.Firestore.FirestoreDb"/>.
    /// </summary>
    public static IServiceCollection AddFirestoreRepositories(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton<FirestoreStore>();
        services.AddSingleton<FirestoreUserDocuments>();
        services.AddSingleton<FirestoreLookupStore>();

        services.AddSingleton<IUserAccountRepository, FirestoreUserAccountRepository>();
        services.AddSingleton<IAuthSessionStore, FirestoreAuthSessionStore>();
        services.AddSingleton<IOneTimeTokenStore, FirestoreOneTimeTokenStore>();
        services.AddSingleton<ISettingsRepository, FirestoreSettingsRepository>();
        services.AddSingleton<ISubscriptionRepository, FirestoreSubscriptionRepository>();

        services.AddSingleton<FirestorePromptRepository>();
        services.AddSingleton<IPromptRepository>(s => s.GetRequiredService<FirestorePromptRepository>());
        services.AddSingleton<ICuratedPromptStore>(s => s.GetRequiredService<FirestorePromptRepository>());

        services.AddSingleton<IWritingRepository, FirestoreWritingRepository>();
        services.AddSingleton<IVaultRepository, FirestoreVaultRepository>();
        services.AddSingleton<IBuilderRepository, FirestoreBuilderRepository>();
        services.AddSingleton<IDrillRepository, FirestoreDrillRepository>();
        services.AddSingleton<IAiUsageRepository, FirestoreAiUsageRepository>();
        services.AddSingleton<IImageRepository, FirestoreImageRepository>();

        services.AddSingleton<IRateLimiter, FirestoreRateLimiter>();
        services.AddSingleton<IFreeAiDailyCounter, FirestoreFreeAiDailyCounter>();
        services.AddSingleton<IFreeAllowanceClaims, FirestoreFreeAllowanceClaims>();

        services.AddSingleton<FirestoreErrorEventRepository>();
        services.AddSingleton<IErrorEventRepository>(s => s.GetRequiredService<FirestoreErrorEventRepository>());

        services.AddSingleton<IUserDataRepository, FirestoreUserDataRepository>();
        services.AddSingleton<IAdminRepository, FirestoreAdminRepository>();

        services.AddSingleton<CuratedPromptSynchronizer>();
        services.AddHostedService<CuratedPromptSeeder>();

        return services;
    }
}
