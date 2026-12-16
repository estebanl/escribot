using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Escribot.Api.Configuration;
using Escribot.Api.Data;
using Escribot.Api.Email;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Escribot.Api.Auth;

/// <summary>"Continue with Apple". Registered only when all four Apple settings are present.</summary>
internal static class AppleSignIn
{
    public const string Scheme = "Apple";
    public const string Provider = "apple";

    /// <summary>The return URL registered with Apple is the public URL followed by this path.</summary>
    public const string CallbackPath = "/api/auth/callback/apple";

    private const string Authority = "https://appleid.apple.com";
    private const string SubjectClaim = "sub";
    private const string EmailClaim = "email";
    private const string EmailVerifiedClaim = "email_verified";

    /// <summary>The same allowance as <c>/api/auth/send-verification-email</c>.</summary>
    private const int VerificationEmailsPerHour = 3;

    private static readonly TimeSpan ClientSecretLifetime = TimeSpan.FromMinutes(5);

    private static readonly string[] AuthoritativeDomains =
    [
        "@privaterelay.appleid.com",
        "@icloud.com",
        "@me.com",
        "@mac.com",
    ];

    public static AuthenticationBuilder AddAppleSignIn(this AuthenticationBuilder builder, AuthSettings settings)
    {
        // Fail fast at startup if the configured key cannot be parsed, without ever exposing its value.
        using (LoadPrivateKey(settings.ApplePrivateKey))
        {
        }

        builder.AddOpenIdConnect(Scheme, options =>
        {
            options.Authority = Authority;
            options.ClientId = settings.AppleClientId;
            options.CallbackPath = CallbackPath;
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.ResponseMode = OpenIdConnectResponseMode.FormPost;
            options.UsePkce = false;
            options.GetClaimsFromUserInfoEndpoint = false;
            options.MapInboundClaims = false;

            options.Scope.Clear();
            options.Scope.Add("openid");
            options.Scope.Add("email");
            options.Scope.Add("name");

            // Apple sends the callback as a cross-site form POST from appleid.apple.com,
            // so both correlation and nonce cookies must be SameSite=None and Secure.
            options.CorrelationCookie.SameSite = SameSiteMode.None;
            options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
            options.NonceCookie.SameSite = SameSiteMode.None;
            options.NonceCookie.SecurePolicy = CookieSecurePolicy.Always;

            options.Events.OnAuthorizationCodeReceived = context =>
            {
                var time = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
                context.TokenEndpointRequest!.ClientSecret = CreateClientSecret(settings, time);
                return Task.CompletedTask;
            };
            options.Events.OnTicketReceived = CompleteAsync;
            options.Events.OnRemoteFailure = context =>
            {
                // The person cancelled at Apple, or the round trip was tampered with or expired.
                context.Response.Redirect("/login?error=apple_sign_in_failed");
                context.HandleResponse();
                return Task.CompletedTask;
            };
        });

        builder.Services.AddOptions<OpenIdConnectOptions>(Scheme)
            .Configure<IOptions<AppOptions>>((options, app) =>
                options.DataProtectionProvider = new SecretDataProtectionProvider(app.Value.EncryptionSecret));

        return builder;
    }

    /// <summary>Apple has confirmed who the person is: open one of our own sessions for them.</summary>
    private static async Task CompleteAsync(TicketReceivedContext context)
    {
        var http = context.HttpContext;
        var principal = context.Principal;
        var subject = principal?.FindFirstValue(SubjectClaim);
        var email = principal?.FindFirstValue(EmailClaim);
        var emailVerified = string.Equals(principal?.FindFirstValue(EmailVerifiedClaim), "true", StringComparison.OrdinalIgnoreCase);

        context.HandleResponse();

        if (string.IsNullOrEmpty(subject) || string.IsNullOrEmpty(email) || !emailVerified)
        {
            http.Response.Redirect("/login?error=apple_email_not_verified");
            return;
        }

        var name = http.Request.HasFormContentType
            ? ParseUserName(http.Request.Form["user"].ToString())
            : null;

        var result = await http.RequestServices.GetRequiredService<AccountService>().SignInExternalAsync(
            Provider,
            subject,
            email,
            IsAppleAuthoritativeFor(email),
            name,
            image: null,
            http.RequestAborted);

        if (result.User is null)
        {
            http.Response.Redirect(result.Outcome switch
            {
                AccountCreation.NotAllowed => "/login?error=signup_not_allowed",
                AccountCreation.NotLinked => "/login?error=apple_account_not_linked",
                _ => "/login?error=apple_sign_in_failed",
            });
            return;
        }

        // An account whose address Apple could not vouch for verifies it by email, like any other.
        var emailSettings = http.RequestServices.GetRequiredService<EmailSettings>();
        if (!result.User.EmailVerified)
        {
            if ((result.IsNew || emailSettings.VerificationRequired) && emailSettings.SendsVerificationLinks
                && (await http.RequestServices.GetRequiredService<IRateLimiter>().CheckAsync(
                    $"auth:apple-verification:{result.User.Id}", VerificationEmailsPerHour, TimeSpan.FromHours(1), http.RequestAborted)).Allowed)
            {
                await http.RequestServices.GetRequiredService<AuthEmails>().TrySendVerificationAsync(http, result.User, context.ReturnUri, http.RequestAborted);
            }

            if (emailSettings.VerificationRequired)
            {
                http.Response.Redirect("/login?verify=1");
                return;
            }
        }

        await http.RequestServices.GetRequiredService<SessionManager>().StartAsync(http, result.User.Id, http.RequestAborted);
        http.Response.Redirect(LocalPath.OrRoot(context.ReturnUri));
    }

    /// <summary>
    /// Whether Apple itself controls the mailbox today: Hide My Email relays and Apple-hosted
    /// addresses. For any third-party address registered as an Apple ID, Apple verified the
    /// mailbox when the account was created and does not control whether it later changed hands.
    /// </summary>
    internal static bool IsAppleAuthoritativeFor(string email) =>
        AuthoritativeDomains.Any(domain => email.EndsWith(domain, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Mints the short-lived ES256 JWT Apple requires as <c>client_secret</c> when exchanging
    /// an authorization code.
    /// </summary>
    internal static string CreateClientSecret(AuthSettings settings, TimeProvider time)
    {
        using var ecdsa = LoadPrivateKey(settings.ApplePrivateKey);
        var key = new ECDsaSecurityKey(ecdsa) { KeyId = settings.AppleKeyId };
        var credentials = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256)
        {
            CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false },
        };
        var now = time.GetUtcNow().UtcDateTime;
        var handler = new JsonWebTokenHandler();
        return handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = settings.AppleTeamId,
            Audience = Authority,
            Subject = new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, settings.AppleClientId)]),
            IssuedAt = now,
            NotBefore = now,
            Expires = now.Add(ClientSecretLifetime),
            SigningCredentials = credentials,
        });
    }

    /// <summary>
    /// Loads Apple's ECDSA P-256 <c>.p8</c> private key from raw PEM, <c>\n</c>-escaped PEM,
    /// Base64-encoded PEM, or Base64-encoded PKCS#8 DER bytes.
    /// </summary>
    internal static ECDsa LoadPrivateKey(string raw)
    {
        var normalized = raw.Trim().Replace("\\n", "\n", StringComparison.Ordinal);
        var ecdsa = ECDsa.Create();
        try
        {
            if (normalized.Contains("-----BEGIN", StringComparison.Ordinal))
            {
                ecdsa.ImportFromPem(normalized);
            }
            else
            {
                var bytes = Convert.FromBase64String(normalized);
                var asText = Encoding.UTF8.GetString(bytes);
                if (asText.Contains("-----BEGIN", StringComparison.Ordinal))
                {
                    ecdsa.ImportFromPem(asText);
                }
                else
                {
                    ecdsa.ImportPkcs8PrivateKey(bytes, out _);
                }
            }

            if (ecdsa.KeySize != 256)
            {
                throw new InvalidOperationException("APPLE_PRIVATE_KEY must be an ECDSA P-256 private key.");
            }

            return ecdsa;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or CryptographicException)
        {
            ecdsa.Dispose();
            throw new InvalidOperationException("APPLE_PRIVATE_KEY is not a valid ECDSA P-256 private key.", ex);
        }
        catch
        {
            ecdsa.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Apple sends the person's name only on the very first authorization, as a JSON
    /// <c>user</c> form field: <c>{"name":{"firstName":"...","lastName":"..."}}</c>.
    /// </summary>
    internal static string? ParseUserName(string? userJson)
    {
        if (string.IsNullOrWhiteSpace(userJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(userJson);
            if (!doc.RootElement.TryGetProperty("name", out var nameObj) || nameObj.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var first = nameObj.TryGetProperty("firstName", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString()?.Trim() : null;
            var last = nameObj.TryGetProperty("lastName", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString()?.Trim() : null;
            var full = string.Join(" ", new[] { first, last }.Where(part => !string.IsNullOrEmpty(part)));
            if (full.Length == 0)
            {
                return null;
            }

            return full.Length > AuthEndpoints.MaxNameLength ? full[..AuthEndpoints.MaxNameLength] : full;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
