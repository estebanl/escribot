using System.Security.Cryptography;
using System.Text;

namespace Escribot.Api.Auth;

/// <summary>Whether a password is known from data breaches, and so is among the first that attackers try.</summary>
public interface IPasswordBreachChecker
{
    Task<bool> IsBreachedAsync(string password, CancellationToken cancellationToken = default);
}

/// <summary>
/// Asks Have I Been Pwned's Pwned Passwords range API. Only the first five characters of
/// the password's SHA-1 leave the server (k-anonymity), and the response is padded so its
/// size says nothing either. On by default in production; <c>PWNED_PASSWORDS_CHECK=false</c>
/// turns it off. If the service is slow or down, the password is accepted: sign-up must not
/// depend on it.
/// </summary>
internal sealed partial class PwnedPasswordsChecker(
    HttpClient http,
    IHostEnvironment environment,
    IConfiguration configuration,
    ILogger<PwnedPasswordsChecker> logger) : IPasswordBreachChecker
{
    public const string HttpClientName = "pwned-passwords";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    private bool Enabled =>
        environment.IsProduction()
        && !string.Equals(configuration["PWNED_PASSWORDS_CHECK"]?.Trim(), "false", StringComparison.OrdinalIgnoreCase);

    public async Task<bool> IsBreachedAsync(string password, CancellationToken cancellationToken = default)
    {
        if (!Enabled)
        {
            return false;
        }

        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
        var prefix = hash[..5];
        var suffix = hash[5..];

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(Timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.pwnedpasswords.com/range/{prefix}");
            request.Headers.TryAddWithoutValidation("Add-Padding", "true");
            using var response = await http.SendAsync(request, cts.Token);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync(cts.Token);
            return IsListed(body, suffix);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LogCheckFailed(logger, ex.GetType().Name);
            return false;
        }
    }

    /// <summary>Whether the range response lists the suffix with a count above zero (padding entries have zero).</summary>
    internal static bool IsListed(string rangeResponse, string suffix)
    {
        foreach (var line in rangeResponse.Split('\n'))
        {
            var colon = line.IndexOf(':');
            if (colon > 0
                && line.AsSpan(0, colon).Equals(suffix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(line.AsSpan(colon + 1).Trim(), out var count)
                && count > 0)
            {
                return true;
            }
        }

        return false;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The breached-password check could not be completed ({Reason}); the password was accepted.")]
    private static partial void LogCheckFailed(ILogger logger, string reason);
}
