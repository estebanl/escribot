using Escribot.Api.Auth;
using Escribot.Api.Data.Models;

namespace Escribot.Api.Api;

/// <summary>
/// How much free (non-AI) content one user can keep. AI features are bounded by the plan's
/// quota; these are bounded here so a script cannot fill storage or slow the lists down.
/// Uploaded tasks have their own limit, <see cref="WritingEndpoints.MaxUploadedPrompts"/>.
/// </summary>
internal static class ContentLimits
{
    public const int MaxBuilderEssays = 200;

    /// <summary>Vault items the user added by hand. Items saved from a graded essay are bounded by the AI quota.</summary>
    public const int MaxManualVaultItems = 2_000;

    /// <summary>Characters in each text of a Vault item added by hand.</summary>
    public const int MaxVaultText = 2_000;

    public const int MaxSessions = 2_000;

    public const string LimitReachedCode = "limit_reached";

    public static bool IsManual(VaultItem item) => item.SourceDraftId is null;

    public static IResult BuilderLimit() => ApiResults.Error(StatusCodes.Status409Conflict,
        $"You can keep up to {MaxBuilderEssays} Builder essays. Delete some to start another.", LimitReachedCode);

    public static IResult VaultLimit() => ApiResults.Error(StatusCodes.Status409Conflict,
        $"You can keep up to {MaxManualVaultItems} Vault items you added yourself. Delete some to add more.", LimitReachedCode);

    public static IResult SessionLimit() => ApiResults.Error(StatusCodes.Status409Conflict,
        $"You have reached the limit of {MaxSessions} writing sessions.", LimitReachedCode);
}
