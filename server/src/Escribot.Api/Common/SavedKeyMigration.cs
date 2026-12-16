using Escribot.Api.Data;

namespace Escribot.Api.Common;

/// <summary>What one run of <see cref="SavedKeyMigration"/> did and found.</summary>
/// <param name="Reencrypted">Keys moved to the current form and secret in this run.</param>
/// <param name="Remaining">Keys still not in the current form: unreadable with either secret, or not saved.</param>
public sealed record SavedKeyMigrationResult(int Reencrypted, int Remaining);

/// <summary>
/// Moves every saved provider key to the current stored form (<see cref="ApiKeyProtector"/>:
/// <c>v2</c>, bound to its user and provider, under the current <c>App:EncryptionSecret</c>).
/// Keys are otherwise re-encrypted only when settings are saved, and a key used for AI but
/// never edited would keep depending on the old form or the previous secret. Runs once after
/// every start (<see cref="SavedKeyMigrationService"/>) and from the admin page; when
/// <see cref="SavedKeyMigrationResult.Remaining"/> is 0, <c>App:PreviousEncryptionSecret</c>
/// can be removed.
/// </summary>
public sealed partial class SavedKeyMigration(
    IAdminRepository admin,
    ISettingsRepository settings,
    ApiKeyProtector protector,
    ILogger<SavedKeyMigration> logger)
{
    public async Task<SavedKeyMigrationResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var reencrypted = 0;
        var remaining = 0;
        foreach (var user in await admin.ListSavedApiKeysAsync(cancellationToken))
        {
            if (!user.EncryptedApiKeys.Values.Any(protector.NeedsReencryption))
            {
                continue;
            }

            var moved = 0;
            var left = 0;
            try
            {
                await settings.UpdateAsync(user.UserId, stored =>
                {
                    moved = 0;
                    left = 0;
                    var keys = new Dictionary<string, string>(stored.EncryptedApiKeys);
                    foreach (var (provider, value) in stored.EncryptedApiKeys)
                    {
                        if (!protector.NeedsReencryption(value))
                        {
                            continue;
                        }

                        if (protector.Decrypt(value, stored.UserId, provider) is { } key)
                        {
                            keys[provider] = protector.Encrypt(key, stored.UserId, provider);
                            moved++;
                        }
                        else
                        {
                            left++;
                        }
                    }

                    return moved == 0 ? stored : stored with { EncryptedApiKeys = keys };
                }, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogUserFailed(logger, ex);
                left = user.EncryptedApiKeys.Values.Count(protector.NeedsReencryption);
                moved = 0;
            }

            reencrypted += moved;
            remaining += left;
        }

        LogFinished(logger, reencrypted, remaining);
        return new SavedKeyMigrationResult(reencrypted, remaining);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not re-encrypt one account's saved API keys.")]
    private static partial void LogUserFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Saved API key migration: {Reencrypted} re-encrypted, {Remaining} still on an old form or secret (0 means App__PreviousEncryptionSecret can be removed).")]
    private static partial void LogFinished(ILogger logger, int reencrypted, int remaining);
}

/// <summary>Runs <see cref="SavedKeyMigration"/> once, shortly after the app starts.</summary>
internal sealed partial class SavedKeyMigrationService(IServiceProvider services, ILogger<SavedKeyMigrationService> logger) : BackgroundService
{
    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(20);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartDelay, stoppingToken);
            using var scope = services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<SavedKeyMigration>().RunAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LogFailed(logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The saved API key migration did not run.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
