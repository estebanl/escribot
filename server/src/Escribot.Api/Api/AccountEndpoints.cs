using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Escribot.Api.Ai;
using Escribot.Api.Auth;
using Escribot.Api.Common;
using Escribot.Api.Data;
using Escribot.Api.Data.Models;

namespace Escribot.Api.Api;

/// <summary>Settings, images, the full data export and browser error reports.</summary>
internal static class AccountEndpoints
{
    private const int MaxApiKeyLength = 500;
    private const int MaxModelNameLength = 200;

    /// <summary>API keys from the setup form tried against a provider, per account and per client address.</summary>
    private const int KeyTestsPerHour = 10;

    /// <inheritdoc cref="KeyTestsPerHour"/>
    private const int KeyTestsPerHourPerAddress = 20;

    private static readonly string[] NativeLanguages = ["es", "pt", "fr", "zh", "ar", "hi", "neutral"];

    private static readonly JsonSerializerOptions Indented = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/settings", GetSettingsAsync).OnFailure("Failed to load settings.");
        api.MapPut("/settings", SaveSettingsAsync).OnFailure("Failed to save settings.");
        api.MapPut("/settings/providers/{id}", SaveProviderAsync).OnFailure("Failed to save the provider.");
        api.MapDelete("/settings/providers/{id}", RemoveProviderAsync).OnFailure("Failed to remove the provider.");
        api.MapPost("/settings/providers/{id}/models", ListProviderModelsAsync).OnFailure("Failed to load the provider's models.");
        api.MapGet("/images/{id}", GetImageAsync);
        api.MapGet("/account/export", ExportAccountAsync);
        api.MapPost("/errors", ReportClientErrorAsync);
        return api;
    }

    // ---- Settings ----

    private static readonly (string Name, ModelRole Role)[] Roles =
        [("grader", ModelRole.Grader), ("fast", ModelRole.Fast), ("vision", ModelRole.Vision)];

    private static async Task<IResult> GetSettingsAsync(
        HttpContext context,
        ISettingsRepository settings,
        ISubscriptionRepository subscriptions,
        ApiKeyProtector protector,
        UsageService usage,
        IConfiguration configuration,
        PlanResolver plans,
        CancellationToken cancellationToken)
    {
        var account = context.GetSession()!.Account;
        var stored = await settings.GetOrCreateAsync(account.Id, cancellationToken);
        var subscription = await subscriptions.GetAsync(account.Id, cancellationToken);

        var models = new JsonObject();
        foreach (var (name, role) in Roles)
        {
            var (provider, model) = AiProviders.Chosen(stored, role);
            models[name] = new JsonObject { ["provider"] = provider, ["model"] = model };
        }

        return Results.Json(new JsonObject
        {
            ["settings"] = new JsonObject
            {
                ["currentBand"] = stored.CurrentBand,
                ["targetBand"] = stored.TargetBand,
                ["examDate"] = stored.ExamDate ?? string.Empty,
                ["nativeLanguage"] = stored.NativeLanguage,
                ["l1CoachingEnabled"] = stored.L1CoachingEnabled,
                ["models"] = models,
            },
            ["providers"] = new JsonArray([.. AiProviders.Ids.Select(id => (JsonNode)ProviderJson(stored, id, protector, usage))]),
            ["usage"] = JsonSerializer.SerializeToNode(await usage.GetSummaryAsync(account, stored, cancellationToken), JsonSerializerOptions.Web),
            ["billing"] = new JsonObject
            {
                ["enabled"] = Plans.IsBillingEnabled(configuration),
                ["hasSubscription"] = !string.IsNullOrEmpty(subscription?.StripeSubscriptionId),
                ["status"] = subscription?.Status,
                ["currentPeriodEnd"] = subscription?.CurrentPeriodEnd is { } end ? Wire.Time(end) : null,
                ["cancelAtPeriodEnd"] = subscription?.CancelAtPeriodEnd ?? false,
                // False for a subscription on a price that is not a Pro price: it bills, but
                // does not grant Pro, and Manage billing is where it is switched.
                ["includesPro"] = subscription is null || plans.IsProPrice(subscription.PriceId),
            },
        });
    }

    /// <summary>
    /// One provider as the Settings dialog shows it. A saved key is never returned, only
    /// whether there is one and how it starts and ends.
    /// </summary>
    private static JsonObject ProviderJson(UserSettings stored, string id, ApiKeyProtector protector, UsageService usage)
    {
        var defaults = AiProviders.Defaults[id];
        var savedKey = stored.EncryptedApiKeys.TryGetValue(id, out var encrypted) ? protector.Decrypt(encrypted, stored.UserId, id) : null;
        var hasPlatformKey = usage.HasPlatformKey(id);
        var hasOwnKey = stored.EncryptedApiKeys.Any(k => protector.Decrypt(k.Value, stored.UserId, k.Key) is not null);
        return new JsonObject
        {
            ["id"] = id,
            ["name"] = defaults.Name,
            ["description"] = defaults.Description,
            // Once the user has a key of their own, AI requests use only their keys, so a
            // provider covered only by the platform's key is no longer usable.
            ["configured"] = IsUsable(id, savedKey is not null, hasOwnKey, hasPlatformKey),
            ["hasStoredKey"] = savedKey is not null,
            ["maskedStoredKey"] = savedKey is null ? null : ApiKeyProtector.Mask(savedKey),
            ["hasEnvKey"] = hasPlatformKey,
            ["models"] = new JsonArray([.. ModelsOf(stored, id).Select(m => (JsonNode)m)]),
            ["suggestedModels"] = new JsonArray([.. defaults.SuggestedModels.Select(m => (JsonNode)m)]),
        };
    }

    /// <summary>
    /// Whether AI requests can use a provider, matching <see cref="Ai.AiConfigResolver"/>: the
    /// user's own key for it, or, while the user has no key of their own, the platform's.
    /// </summary>
    private static bool IsUsable(string id, bool hasStoredKey, bool hasAnyOwnKey, bool hasPlatformKey) =>
        hasStoredKey || (!hasAnyOwnKey && hasPlatformKey);

    /// <summary>
    /// Moves every role onto a usable provider and a model that provider lists, so Settings
    /// shows what AI requests will actually use. A role on a provider that is no longer
    /// usable moves to <paramref name="preferred"/> when that is usable, else the first
    /// usable provider. Its model for the role is the one picked from the provider's live
    /// list (<paramref name="picks"/>, for <paramref name="preferred"/>), else one picked
    /// from what the provider lists (<see cref="ModelPicker"/>), else its first listed model.
    /// With no usable provider at all, roles stay as they are.
    /// </summary>
    private static UserSettings WithUsableRoles(
        UserSettings settings,
        IReadOnlyDictionary<string, string> keys,
        UsageService usage,
        IReadOnlyList<OpenRouterModelInfo>? catalog,
        string? preferred = null,
        ProviderPicks? picks = null)
    {
        var hasOwnKey = keys.Count > 0;
        bool Usable(string p) => IsUsable(p, keys.ContainsKey(p), hasOwnKey, usage.HasPlatformKey(p));
        var fallback = preferred is not null && Usable(preferred) ? preferred : AiProviders.Ids.FirstOrDefault(Usable);

        var next = settings;
        foreach (var (_, role) in Roles)
        {
            var (provider, model) = AiProviders.Chosen(next, role);
            var target = Usable(provider) ? provider : fallback;
            if (target is null)
            {
                continue;
            }

            var listed = ModelsOf(next, target);
            if (target == provider && listed.Contains(model))
            {
                continue;
            }

            var preferredModel = target == preferred && picks is not null && listed.Contains(picks.For(role))
                ? picks.For(role)
                : ModelPicker.Resolve(target, listed, catalog).For(role);
            next = WithRole(next, role, target, listed.Contains(preferredModel) ? preferredModel : listed[0]);
        }

        return next;
    }

    /// <summary>The models listed for a provider; its suggested ones until the user lists their own.</summary>
    private static IReadOnlyList<string> ModelsOf(UserSettings stored, string id) =>
        stored.ProviderModels.TryGetValue(id, out var listed) && listed.Where(m => AiProviders.IsValidModel(id, m)).ToList() is { Count: > 0 } valid
            ? valid
            : AiProviders.Defaults[id].SuggestedModels;

    private static async Task<IResult> SaveSettingsAsync(
        JsonElement json,
        HttpContext context,
        ISettingsRepository settings,
        ApiKeyProtector protector,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var userId = context.GetSession()!.Account.Id;
        var body = new Body(json);

        var currentBand = body.Number("currentBand");
        var targetBand = body.Number("targetBand");
        var nativeLanguage = body.Trimmed("nativeLanguage");
        var examDate = body.String("examDate")?.Trim();
        var keyUpdates = body.Object("apiKeysToUpdate")?.Properties().ToList() ?? [];

        // The model each role uses: { grader: { provider, model }, fast: {...}, vision: {...} }.
        var roleChoices = new Dictionary<ModelRole, (string Provider, string Model)>();
        var rolesValid = true;
        if (body.Object("models") is { } modelsBody)
        {
            foreach (var (name, role) in Roles)
            {
                if (!modelsBody.Has(name))
                {
                    continue;
                }

                var choice = modelsBody.Object(name);
                var provider = choice?.Trimmed("provider");
                var model = choice?.Trimmed("model");
                if (provider is null || !AiProviders.IsKnown(provider) || model is null
                    || model.Length > MaxModelNameLength || !AiProviders.IsValidModel(provider, model))
                {
                    rolesValid = false;
                    break;
                }

                roleChoices[role] = (provider, model);
            }
        }

        // Older clients send one provider and three model names for it.
        var legacyProvider = body.Trimmed("activeProvider");
        var legacyModels = new[] { body.Trimmed("graderModel"), body.Trimmed("fastModel"), body.Trimmed("visionModel") };
        var legacyChoice = legacyProvider is not null || legacyModels.Any(m => m is not null);

        if (currentBand is < 0 or > 9 || targetBand is < 0 or > 9
            || (nativeLanguage is not null && !NativeLanguages.Contains(nativeLanguage))
            || (legacyProvider is not null && !AiProviders.IsKnown(legacyProvider))
            || examDate?.Length > 40
            || !rolesValid
            || legacyModels.Any(m => m?.Length > MaxModelNameLength)
            || keyUpdates.Any(k => !AiProviders.IsKnown(k.Name) || (k.Value.ValueKind == JsonValueKind.String && k.Value.GetString()!.Length > MaxApiKeyLength)))
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "These settings are not valid.");
        }

        await settings.UpdateAsync(userId, existing =>
        {
            var keys = ReadableKeys(existing, protector);
            foreach (var update in keyUpdates)
            {
                var value = update.Value.ValueKind == JsonValueKind.String ? update.Value.GetString()!.Trim() : null;
                if (update.Value.ValueKind == JsonValueKind.Null || value == "__CLEAR__")
                {
                    keys.Remove(update.Name);
                }
                else if (!string.IsNullOrEmpty(value))
                {
                    keys[update.Name] = protector.Encrypt(value, userId, update.Name);
                }
            }

            var next = existing with
            {
                CurrentBand = currentBand ?? existing.CurrentBand,
                TargetBand = targetBand ?? existing.TargetBand,
                ExamDate = body.Has("examDate") ? (string.IsNullOrEmpty(examDate) ? null : examDate) : existing.ExamDate,
                NativeLanguage = nativeLanguage ?? existing.NativeLanguage,
                L1CoachingEnabled = body.Boolean("l1CoachingEnabled") ?? existing.L1CoachingEnabled,
                EncryptedApiKeys = keys,
                OnboardedAt = existing.OnboardedAt ?? (body.Boolean("completeOnboarding") == true ? time.GetUtcNow() : null),
            };

            if (roleChoices.Count == 0 && legacyChoice)
            {
                // As before, a model left out of a legacy request goes back to the provider's default.
                var activeProvider = legacyProvider ?? (AiProviders.IsKnown(existing.ActiveProvider) ? existing.ActiveProvider : AiProviders.OpenRouter);
                var defaults = AiProviders.Defaults[activeProvider];
                next = next with
                {
                    ActiveProvider = activeProvider,
                    GraderProvider = null,
                    FastProvider = null,
                    VisionProvider = null,
                    GraderModel = AiProviders.ModelFor(activeProvider, legacyModels[0], defaults.GraderModel),
                    FastModel = AiProviders.ModelFor(activeProvider, legacyModels[1], defaults.FastModel),
                    VisionModel = AiProviders.ModelFor(activeProvider, legacyModels[2], defaults.VisionModel),
                };
            }

            foreach (var (role, (provider, model)) in roleChoices)
            {
                next = WithRole(next, role, provider, model);
            }

            return next;
        }, cancellationToken);

        return Results.Json(new JsonObject { ["ok"] = true });
    }

    /// <summary>
    /// Adds a provider or changes its key or model list. Adding one needs a key, unless the
    /// platform has its own key for it; a provider added without a model list starts with
    /// its suggested models.
    /// </summary>
    private static async Task<IResult> SaveProviderAsync(
        string id,
        JsonElement json,
        HttpContext context,
        ISettingsRepository settings,
        ApiKeyProtector protector,
        UsageService usage,
        IConfiguration configuration,
        ProviderModelsClient providerModels,
        OpenRouterModelsClient openRouterModels,
        CancellationToken cancellationToken)
    {
        if (!AiProviders.IsKnown(id))
        {
            return ApiResults.Error(StatusCodes.Status404NotFound, "Provider not found.");
        }

        var userId = context.GetSession()!.Account.Id;
        var body = new Body(json);
        var apiKey = body.Trimmed("apiKey");
        var models = body.Strings("models");

        if ((body.Has("apiKey") && (apiKey is null || apiKey.Length > MaxApiKeyLength))
            || (body.Has("models") && (models is null || models.Count == 0 || models.Count > AiProviders.MaxModelsPerProvider
                || models.Any(m => m is null || m.Length > MaxModelNameLength || !AiProviders.IsValidModel(id, m)))))
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "These provider settings are not valid.");
        }

        var hasPlatformKey = usage.HasPlatformKey(id);
        var picks = CachedPicks(id, apiKey, await settings.GetOrCreateAsync(userId, cancellationToken), protector, configuration, providerModels, openRouterModels);
        var catalog = openRouterModels.CachedModels;
        var missingKey = false;
        var updated = await settings.UpdateAsync(userId, existing =>
        {
            var keys = ReadableKeys(existing, protector);
            if (apiKey is not null)
            {
                keys[id] = protector.Encrypt(apiKey, userId, id);
            }

            // The platform's key covers a provider only while the user has no key of their own.
            missingKey = !keys.ContainsKey(id) && !(hasPlatformKey && keys.Count == 0);
            if (missingKey)
            {
                return existing;
            }

            var listed = new Dictionary<string, IReadOnlyList<string>>(existing.ProviderModels);
            if (models is not null)
            {
                listed[id] = [.. models.Select(m => m!).Distinct(StringComparer.Ordinal)];
            }
            else if (!listed.ContainsKey(id))
            {
                listed[id] = picks?.Starting ?? AiProviders.Defaults[id].SuggestedModels;
            }

            // Roles on a provider that is not usable (such as the first provider a user adds,
            // or a platform-only one once they have a key) move here, and a role whose model
            // was just taken off this provider's list moves to one it still lists.
            return WithUsableRoles(existing with { EncryptedApiKeys = keys, ProviderModels = listed }, keys, usage, catalog, preferred: id, picks);
        }, cancellationToken);

        if (missingKey)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "Add an API key for this provider.");
        }

        return Results.Json(ProviderJson(updated, id, protector, usage));
    }

    /// <summary>
    /// Removes a provider's saved key and model list. Roles that used it move to another
    /// usable provider; with none left, they fall back when AI requests are resolved.
    /// </summary>
    private static async Task<IResult> RemoveProviderAsync(
        string id,
        HttpContext context,
        ISettingsRepository settings,
        ApiKeyProtector protector,
        UsageService usage,
        OpenRouterModelsClient openRouterModels,
        CancellationToken cancellationToken)
    {
        if (!AiProviders.IsKnown(id))
        {
            return ApiResults.Error(StatusCodes.Status404NotFound, "Provider not found.");
        }

        var userId = context.GetSession()!.Account.Id;
        await settings.UpdateAsync(userId, existing =>
        {
            var keys = ReadableKeys(existing, protector);
            keys.Remove(id);
            var listed = new Dictionary<string, IReadOnlyList<string>>(existing.ProviderModels);
            listed.Remove(id);
            // Roles on a provider that is no longer usable move to another one, preferring the
            // user's own keys; roles that stay (on the platform's key) move off removed models.
            return WithUsableRoles(existing with { EncryptedApiKeys = keys, ProviderModels = listed }, keys, usage, openRouterModels.CachedModels);
        }, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>
    /// The models a provider offers right now, newest first, from its own list-models API.
    /// The setup form sends the key it is about to save; otherwise the user's saved key for
    /// the provider is used, then the platform's (listing models costs nothing). OpenRouter's
    /// catalog is public and needs no key. POST so a pasted key never lands in a URL.
    /// </summary>
    private static async Task<IResult> ListProviderModelsAsync(
        string id,
        JsonElement json,
        HttpContext context,
        ISettingsRepository settings,
        ApiKeyProtector protector,
        IConfiguration configuration,
        IRateLimiter limiter,
        ProviderModelsClient providerModels,
        OpenRouterModelsClient openRouterModels,
        CancellationToken cancellationToken)
    {
        if (!AiProviders.IsKnown(id))
        {
            return ApiResults.Error(StatusCodes.Status404NotFound, "Provider not found.");
        }

        var body = new Body(json);
        var apiKey = body.Trimmed("apiKey");
        if (apiKey?.Length > MaxApiKeyLength)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "This API key is not valid.");
        }

        if (id == AiProviders.OpenRouter)
        {
            var all = await openRouterModels.GetModelsAsync(cancellationToken);
            return ModelsJson(id, [.. all.Select(m => new ProviderModel(m.Id, m.Name))], all);
        }

        var userId = context.GetSession()!.Account.Id;
        var rate = await limiter.CheckAsync($"provider-models:{userId}", 30, TimeSpan.FromMinutes(10), cancellationToken);
        if (!rate.Allowed)
        {
            context.Response.Headers.RetryAfter = rate.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            return ApiResults.Error(StatusCodes.Status429TooManyRequests, "Too many requests. Please try again later.");
        }

        // A key from the form is tried against the provider. Kept to what setting up a few
        // providers needs, per account and per client address, so this server cannot be
        // used to check a list of keys from elsewhere.
        if (apiKey is not null)
        {
            var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            foreach (var (key, limit) in new[] { ($"provider-key-test:{userId}", KeyTestsPerHour), ($"provider-key-test-ip:{address}", KeyTestsPerHourPerAddress) })
            {
                var keyRate = await limiter.CheckAsync(key, limit, TimeSpan.FromHours(1), cancellationToken);
                if (!keyRate.Allowed)
                {
                    context.Response.Headers.RetryAfter = keyRate.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                    return ApiResults.Error(StatusCodes.Status429TooManyRequests, "Too many API keys tried. Please try again later.");
                }
            }
        }

        if (apiKey is null)
        {
            var stored = await settings.GetOrCreateAsync(userId, cancellationToken);
            apiKey = stored.EncryptedApiKeys.TryGetValue(id, out var encrypted) ? protector.Decrypt(encrypted, userId, id) : null;
            apiKey ??= configuration[AiProviders.PlatformKeySetting(id)]?.Trim() is { Length: > 0 } platform ? platform : null;
        }

        if (apiKey is null)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "Add an API key for this provider.");
        }

        try
        {
            var live = await providerModels.ListAsync(id, apiKey, cancellationToken);
            // OpenRouter's catalogue prices each model for the role picks; it never throws.
            return ModelsJson(id, live, await openRouterModels.GetModelsAsync(cancellationToken));
        }
        catch (ProviderKeyRejectedException)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "The provider rejected this API key.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return ApiResults.Error(StatusCodes.Status502BadGateway, "Could not load this provider's models. Please try again.");
        }
    }

    private static IResult ModelsJson(string id, IReadOnlyList<ProviderModel> models, IReadOnlyList<OpenRouterModelInfo> catalog) =>
        Results.Json(Wire.ProviderModels(models, ModelPicker.Resolve(id, [.. models.Select(m => m.Id)], catalog)));

    /// <summary>
    /// The picks for a provider from the list the setup form loaded moments ago, so saving
    /// never waits on the provider. Null when that list is not cached (the configured
    /// defaults are used then).
    /// </summary>
    private static ProviderPicks? CachedPicks(
        string id, string? apiKey, UserSettings stored, ApiKeyProtector protector, IConfiguration configuration,
        ProviderModelsClient providerModels, OpenRouterModelsClient openRouterModels)
    {
        if (!ProviderModelsClient.Supports(id))
        {
            return null;
        }

        apiKey ??= stored.EncryptedApiKeys.TryGetValue(id, out var encrypted) ? protector.Decrypt(encrypted, stored.UserId, id) : null;
        apiKey ??= configuration[AiProviders.PlatformKeySetting(id)]?.Trim() is { Length: > 0 } platform ? platform : null;
        return apiKey is not null && providerModels.Cached(id, apiKey) is { Count: > 0 } live
            ? ModelPicker.Resolve(id, [.. live.Select(m => m.Id)], openRouterModels.CachedModels)
            : null;
    }

    /// <summary>
    /// The saved keys this server can still read. Keys saved under another secret are
    /// dropped rather than kept as text that looks like a saved key but can never be used.
    /// Keys in the original stored form or under the previous secret are saved again in the
    /// current form (see <see cref="ApiKeyProtector"/>).
    /// </summary>
    private static Dictionary<string, string> ReadableKeys(UserSettings settings, ApiKeyProtector protector)
    {
        var keys = new Dictionary<string, string>();
        foreach (var (provider, stored) in settings.EncryptedApiKeys)
        {
            if (AiProviders.IsKnown(provider) && protector.Decrypt(stored, settings.UserId, provider) is { } key)
            {
                keys[provider] = protector.NeedsReencryption(stored) ? protector.Encrypt(key, settings.UserId, provider) : stored;
            }
        }

        return keys;
    }

    private static UserSettings WithRole(UserSettings settings, ModelRole role, string provider, string model) => role switch
    {
        ModelRole.Grader => settings with { GraderProvider = provider, GraderModel = model },
        ModelRole.Fast => settings with { FastProvider = provider, FastModel = model },
        _ => settings with { VisionProvider = provider, VisionModel = model },
    };

    // ---- Images ----

    /// <summary>Sends an uploaded image to its owner only.</summary>
    private static async Task<IResult> GetImageAsync(string id, HttpContext context, ImageStore images, CancellationToken cancellationToken)
    {
        var image = await images.GetOwnedAsync(context.GetSession()!.Account.Id, id, cancellationToken);
        if (image is not { } found)
        {
            return ApiResults.Error(StatusCodes.Status404NotFound, "Image not found.");
        }

        // Private to this browser. Ids never change what they point to, so caching is safe.
        context.Response.Headers.CacheControl = "private, max-age=86400, immutable";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        if (string.Equals(found.ContentType, ImageStore.SvgContentType, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Headers.ContentSecurityPolicy = Hosting.SecurityHeaders.UploadedSvgContentSecurityPolicy;
        }

        return Results.Bytes(found.Data, found.ContentType);
    }

    // ---- Export of everything ----

    /// <summary>
    /// Everything stored about the signed-in user as one download (GDPR access and
    /// portability). Saved API keys are listed by provider but never exported, even encrypted.
    /// </summary>
    private static async Task<IResult> ExportAccountAsync(
        HttpContext context,
        IUserDataRepository userData,
        IRateLimiter limiter,
        ImageStore images,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var account = context.GetSession()!.Account;
        var userId = account.Id;

        var rate = await limiter.CheckAsync($"export:{userId}", 5, TimeSpan.FromHours(1), cancellationToken);
        if (!rate.Allowed)
        {
            context.Response.Headers.RetryAfter = rate.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            return ApiResults.Error(StatusCodes.Status429TooManyRequests, "Too many exports. Please try again later.");
        }

        var export = await userData.ExportAsync(userId, cancellationToken);
        var now = time.GetUtcNow();

        var signInMethods = new JsonArray();
        if (account.PasswordHash is not null)
        {
            signInMethods.Add(new JsonObject { ["provider"] = "credential", ["createdAt"] = Wire.Time(account.CreatedAt) });
        }

        foreach (var login in account.ExternalLogins)
        {
            signInMethods.Add(new JsonObject { ["provider"] = login.Provider, ["createdAt"] = Wire.Time(login.CreatedAt) });
        }

        var payload = new JsonObject
        {
            ["exportedAt"] = Wire.Time(now),
            ["app"] = "Escribot",
            ["account"] = new JsonObject
            {
                ["name"] = account.Name,
                ["email"] = account.Email,
                ["emailVerified"] = account.EmailVerified,
                ["createdAt"] = Wire.Time(account.CreatedAt),
                ["signInMethods"] = signInMethods,
            },
            ["settings"] = export.Settings is not { } s ? null : new JsonObject
            {
                ["currentBand"] = s.CurrentBand,
                ["targetBand"] = s.TargetBand,
                ["examDate"] = s.ExamDate,
                ["nativeLanguage"] = s.NativeLanguage,
                ["l1CoachingEnabled"] = s.L1CoachingEnabled,
                ["activeProvider"] = s.ActiveProvider,
                ["graderProvider"] = s.GraderProvider,
                ["graderModel"] = s.GraderModel,
                ["fastProvider"] = s.FastProvider,
                ["fastModel"] = s.FastModel,
                ["visionProvider"] = s.VisionProvider,
                ["visionModel"] = s.VisionModel,
                ["providerModels"] = JsonSerializer.SerializeToNode(s.ProviderModels),
                ["plan"] = s.Plan,
                ["onboardedAt"] = s.OnboardedAt is { } onboarded ? Wire.Time(onboarded) : null,
                ["updatedAt"] = Wire.Time(s.UpdatedAt),
                ["savedApiKeyProviders"] = new JsonArray([.. export.SavedApiKeyProviders.Select(p => (JsonNode)p)]),
            },
            ["subscription"] = export.Subscription is not { } subscription ? null : new JsonObject
            {
                ["status"] = subscription.Status,
                ["currentPeriodEnd"] = subscription.CurrentPeriodEnd is { } end ? Wire.Time(end) : null,
                ["cancelAtPeriodEnd"] = subscription.CancelAtPeriodEnd,
            },
            ["data"] = await BackupEndpoints.DataAsync(export, userId, images, cancellationToken, includeAiUsage: true),
        };

        context.Response.Headers.ContentDisposition = $"attachment; filename=\"escribot-my-data-{Wire.Time(now)[..10]}.json\"";
        context.Response.Headers.CacheControl = "no-store";
        return Results.Text(payload.ToJsonString(Indented), "application/json; charset=utf-8");
    }

    // ---- Browser error reports ----

    /// <summary>Receives errors caught by the browser's error boundaries, also from signed-out pages.</summary>
    private static async Task<IResult> ReportClientErrorAsync(HttpContext context, IRateLimiter limiter, ErrorReporter reporter, CancellationToken cancellationToken)
    {
        var userId = context.GetSession()?.Account.Id;
        var reporterKey = userId ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        // Over the limit the report is dropped quietly: the page that sent it has nothing to do about it.
        var rate = await limiter.CheckAsync($"client-error:{reporterKey}", 10, TimeSpan.FromMinutes(1), cancellationToken);
        if (!rate.Allowed)
        {
            return Results.NoContent();
        }

        Body body;
        try
        {
            body = new Body(await context.Request.ReadFromJsonAsync<JsonElement>(cancellationToken));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or BadHttpRequestException)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "Invalid report.");
        }

        if (body.String("message") is not { } message)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "Invalid report.");
        }

        await reporter.ReportClientErrorAsync(message, body.String("stack"), body.String("path"), body.String("digest"), userId);
        return Results.NoContent();
    }
}
