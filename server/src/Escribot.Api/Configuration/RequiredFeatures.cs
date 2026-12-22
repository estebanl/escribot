using Escribot.Api.Api;

namespace Escribot.Api.Configuration;

/// <summary>
/// The optional features this deployment must have, from <c>App__RequiredFeatures</c>
/// (comma-separated). An optional feature with a setting missing is normally just off, which
/// is right for local runs and dev but would go unnoticed in production. A feature named here
/// stops the app at startup instead, so the deployment fails and the old version stays.
/// </summary>
internal static class RequiredFeatures
{
    public const string Setting = "App:RequiredFeatures";

    /// <summary>Each feature with the settings it needs. An entry with several names needs one of them.</summary>
    private static readonly Dictionary<string, string[][]> Features = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ai"] = [[.. AiProviders.Ids.Select(AiProviders.PlatformKeySetting)]],
        ["apple"] = [["APPLE_CLIENT_ID"], ["APPLE_TEAM_ID"], ["APPLE_KEY_ID"], ["APPLE_PRIVATE_KEY"]],
        ["billing"] = [["STRIPE_SECRET_KEY"], ["STRIPE_WEBHOOK_SECRET"], ["STRIPE_PRICE_PRO_MONTHLY"]],
        ["email"] = [["AZURE_COMMUNICATION_CONNECTION_STRING"], ["EMAIL_FROM"]],
        ["google"] = [["GOOGLE_CLIENT_ID"], ["GOOGLE_CLIENT_SECRET"]],
    };

    /// <summary>Stops the app when a required feature is unknown or incomplete. Messages never include a value.</summary>
    /// <exception cref="InvalidOperationException">A required feature is unknown or lacks a setting.</exception>
    public static WebApplication EnsureRequiredFeatures(this WebApplication app)
    {
        List<string> problems = [];
        var required = (app.Configuration[Setting] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var feature in required)
        {
            if (!Features.TryGetValue(feature, out var needs))
            {
                problems.Add($"\"{feature}\" is not a feature (use {string.Join(", ", Features.Keys)})");
                continue;
            }

            var missing = needs
                .Where(names => names.All(name => string.IsNullOrWhiteSpace(app.Configuration[name])))
                .Select(names => string.Join(" or ", names))
                .ToList();
            if (missing.Count > 0)
            {
                problems.Add($"{feature} needs {string.Join(", ", missing)}");
            }
        }

        return problems.Count == 0
            ? app
            : throw new InvalidOperationException($"{Setting} is not met: {string.Join("; ", problems)}.");
    }
}
