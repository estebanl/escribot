using System.Net.Mail;
using Escribot.Api.Configuration;
using Escribot.Api.Data;
using Escribot.Api.Data.Models;
using Escribot.Api.Email;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace Escribot.Api.Auth;

public sealed record SignUpRequest(string? Name, string? Email, string? Password, string? CallbackURL);

public sealed record SignInRequest(string? Email, string? Password);

public sealed record EmailRequest(string? Email, string? CallbackURL);

public sealed record ResetPasswordRequest(string? Token, string? NewPassword);

public sealed record DeleteAccountRequest(string? Password);

public sealed record UserResponse(string Id, string Name, string Email, bool EmailVerified, string? Image, bool HasPassword, bool IsOwner, bool IsAdmin);

/// <summary>
/// The sign-in endpoints, under <c>/api/auth/...</c>.
/// Errors are <c>{ "error": "...", "code": "..." }</c>.
/// </summary>
internal static partial class AuthEndpoints
{
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;
    internal const int MaxNameLength = 100;
    private const int MaxEmailLength = 254;

    /// <summary>How recently a person without a password must have signed in to delete their account.</summary>
    private static readonly TimeSpan FreshSession = TimeSpan.FromDays(1);

    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth").LimitPerAddress("any", 100, TimeSpan.FromMinutes(1));

        auth.MapGet("/config", GetConfig);
        auth.MapGet("/me", GetCurrentUser).RequireAuthorization();
        auth.MapPost("/sign-up/email", SignUpAsync).LimitPerAddress("sign-up", 10, TimeSpan.FromHours(1));
        auth.MapPost("/sign-in/email", SignInAsync).LimitPerAddress("sign-in", 5, TimeSpan.FromMinutes(1));
        auth.MapPost("/sign-out", SignOutAsync);
        auth.MapGet("/verify-email", VerifyEmailAsync);
        auth.MapPost("/send-verification-email", SendVerificationEmailAsync).LimitPerAddress("send-verification", 3, TimeSpan.FromHours(1));
        auth.MapPost("/request-password-reset", RequestPasswordResetAsync).LimitPerAddress("request-reset", 3, TimeSpan.FromHours(1));
        auth.MapPost("/reset-password", ResetPasswordAsync).LimitPerAddress("reset", 5, TimeSpan.FromMinutes(10));
        auth.MapPost("/delete-user", DeleteAccountAsync).RequireAuthorization();
        auth.MapGet("/sign-in/google", SignInWithGoogle);
        auth.MapGet("/sign-in/apple", SignInWithApple);

        return app;
    }

    /// <summary>What the sign-in pages need to know before anyone is signed in.</summary>
    private static IResult GetConfig(AuthSettings settings, EmailSettings email) => Results.Ok(new
    {
        googleEnabled = settings.GoogleEnabled,
        appleEnabled = settings.AppleEnabled,
        passwordResetAvailable = email.PasswordResetAvailable,
        emailVerificationRequired = email.VerificationRequired,
    });

    private static IResult GetCurrentUser(HttpContext context)
    {
        var session = context.GetSession()!;
        return Results.Ok(new { user = ToResponse(session.Account, session.IsOwner, session.IsAdmin) });
    }

    private static async Task<IResult> SignUpAsync(
        SignUpRequest request,
        HttpContext context,
        AccountService accounts,
        UserManager<AppUser> users,
        SessionManager sessions,
        AuthSettings settings,
        EmailSettings emailSettings,
        AuthEmails emails,
        IPasswordBreachChecker breaches,
        CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim() ?? string.Empty;
        var name = request.Name?.Trim() ?? string.Empty;
        if (!IsEmailAddress(email))
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "Enter a valid email address.", "INVALID_EMAIL");
        }

        if (PasswordProblem(request.Password) is { } problem)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, problem, "INVALID_PASSWORD");
        }

        if (name.Length > MaxNameLength)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, $"A name can be at most {MaxNameLength} characters long.", "INVALID_NAME");
        }

        if (await breaches.IsBreachedAsync(request.Password!, cancellationToken))
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, BreachedPasswordMessage, "INVALID_PASSWORD");
        }

        var result = await accounts.CreateAsync(new AppUser { Email = email, Name = name }, request.Password, cancellationToken);
        switch (result.Outcome)
        {
            case AccountCreation.NotAllowed:
                return ApiResults.Error(StatusCodes.Status403Forbidden, result.Error!, "SIGNUP_NOT_ALLOWED");

            case AccountCreation.Invalid:
                return ApiResults.Error(StatusCodes.Status400BadRequest, result.Error!, "INVALID_SIGNUP");

            case AccountCreation.EmailTaken when !emailSettings.VerificationRequired:
                return ApiResults.Error(StatusCodes.Status422UnprocessableEntity, result.Error!, "USER_ALREADY_EXISTS");

            case AccountCreation.EmailTaken:
                // Answer exactly as for a new account, so this cannot be used to find out
                // who has one. If the existing account is still unverified, its owner may
                // have lost the first email: send the link again.
                if (await users.FindByEmailAsync(email) is { EmailVerified: false } existing)
                {
                    await emails.TrySendVerificationAsync(context, existing, request.CallbackURL, cancellationToken);
                }
                else
                {
                    emails.MarkPendingVerificationDecoy(context);
                }

                return Results.Ok(new { user = (UserResponse?)null, verificationRequired = true });
        }

        var user = result.User!;
        if (emailSettings.SendsVerificationLinks)
        {
            await emails.TrySendVerificationAsync(context, user, request.CallbackURL, cancellationToken);
        }

        if (emailSettings.VerificationRequired)
        {
            // No session until the address is verified.
            return Results.Ok(new { user = (UserResponse?)null, verificationRequired = true });
        }

        await sessions.StartAsync(context, user.Id, cancellationToken);
        return Results.Ok(new { user = ToResponse(user, settings), verificationRequired = false });
    }

    private static async Task<IResult> SignInAsync(
        SignInRequest request,
        HttpContext context,
        UserManager<AppUser> users,
        SessionManager sessions,
        AuthSettings settings,
        EmailSettings emailSettings,
        IRateLimiter limiter,
        CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim() ?? string.Empty;
        var password = request.Password ?? string.Empty;

        // Per address as well as per client address: guesses spread over many client
        // addresses still hit this. It answers the same whether or not the account exists.
        if (IsEmailAddress(email))
        {
            var perAccount = await limiter.CheckAsync($"auth:sign-in-account:{email.ToLowerInvariant()}", SignInAttemptsPerAccount, SignInAccountWindow, cancellationToken);
            if (!perAccount.Allowed)
            {
                context.Response.Headers.RetryAfter = perAccount.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return ApiResults.Error(StatusCodes.Status429TooManyRequests, "Too many sign-in attempts for this account. Try again later, or reset your password.", "RATE_LIMITED");
            }
        }
        var user = IsEmailAddress(email) && password.Length <= MaxPasswordLength ? await users.FindByEmailAsync(email) : null;

        if (user?.PasswordHash is null)
        {
            // Spend the time a real check takes, so the response does not show whether
            // the address has an account.
            users.PasswordHasher.VerifyHashedPassword(DummyUser, DummyHash.Value, password);
            return InvalidCredentials();
        }

        // Also upgrades the stored hash when the hashing parameters have changed.
        if (!await users.CheckPasswordAsync(user, password))
        {
            return InvalidCredentials();
        }

        if (emailSettings.VerificationRequired && !user.EmailVerified)
        {
            return ApiResults.Error(StatusCodes.Status403Forbidden, "Verify your email address before signing in.", "EMAIL_NOT_VERIFIED");
        }

        await sessions.StartAsync(context, user.Id, cancellationToken);
        return Results.Ok(new { user = ToResponse(user, settings) });
    }

    private static async Task<IResult> SignOutAsync(HttpContext context, SessionManager sessions, CancellationToken cancellationToken)
    {
        await sessions.EndAsync(context, cancellationToken);
        return Results.Ok(new { success = true });
    }

    /// <summary>
    /// The link in the verification email. Verifies the address, signs the person in and
    /// sends them on. Mail scanners and link previews often open a link before the person
    /// does, so opening it again within its hour is not an error: the address stays
    /// verified and the person goes on to the app. Only the first opening signs in.
    /// </summary>
    private static async Task<IResult> VerifyEmailAsync(
        string? token,
        string? callbackURL,
        HttpContext context,
        IOneTimeTokenStore tokens,
        UserManager<AppUser> users,
        SessionManager sessions,
        AuthEmails emails,
        CancellationToken cancellationToken)
    {
        var destination = LocalPath.OrRoot(callbackURL);
        var userId = string.IsNullOrEmpty(token) ? null : await tokens.FindUserIdAsync(OneTimeTokenPurpose.EmailVerification, token, cancellationToken);
        var user = userId is null ? null : await users.FindByIdAsync(userId);
        if (user is null)
        {
            return Results.Redirect(QueryHelpers.AddQueryString(destination, "error", "invalid_token"));
        }

        if (user.EmailVerified)
        {
            return Results.Redirect(destination);
        }

        user.EmailVerified = true;
        if (!(await users.UpdateAsync(user)).Succeeded)
        {
            return Results.Redirect(QueryHelpers.AddQueryString(destination, "error", "invalid_token"));
        }

        // Only the browser that asked for this link is signed in. Anyone can forward their
        // own link to someone else, and opening it must not sign that person into an
        // account that is not theirs (whatever they then wrote would land in it). The
        // binding is to the link, not the account: a link asked for in another browser,
        // even for the same account, does not sign this one in.
        if (!emails.IsPendingVerificationFor(context, token!))
        {
            var login = QueryHelpers.AddQueryString("/login", "verified", "1");
            return Results.Redirect(destination == "/" ? login : QueryHelpers.AddQueryString(login, "next", destination));
        }

        AuthEmails.ClearPendingVerification(context);
        await sessions.StartAsync(context, user.Id, cancellationToken);
        return Results.Redirect(destination);
    }

    private static async Task<IResult> SendVerificationEmailAsync(
        EmailRequest request,
        HttpContext context,
        UserManager<AppUser> users,
        EmailSettings emailSettings,
        AuthEmails emails,
        CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim() ?? string.Empty;
        if (emailSettings.SendsVerificationLinks && IsEmailAddress(email)
            && await users.FindByEmailAsync(email) is { EmailVerified: false } user)
        {
            await emails.TrySendVerificationAsync(context, user, request.CallbackURL, cancellationToken);
        }
        else if (emailSettings.SendsVerificationLinks && IsEmailAddress(email))
        {
            emails.MarkPendingVerificationDecoy(context);
        }

        // The same answer whether or not the address has an account.
        return Results.Ok(new { success = true });
    }

    private static async Task<IResult> RequestPasswordResetAsync(
        EmailRequest request,
        HttpContext context,
        UserManager<AppUser> users,
        EmailSettings emailSettings,
        AuthEmails emails,
        CancellationToken cancellationToken)
    {
        if (!emailSettings.PasswordResetAvailable)
        {
            // Without a way to deliver the link, say so rather than pretend an email was sent.
            return ApiResults.Error(StatusCodes.Status400BadRequest, "Password reset is not available.", "RESET_PASSWORD_DISABLED");
        }

        var email = request.Email?.Trim() ?? string.Empty;
        if (IsEmailAddress(email) && await users.FindByEmailAsync(email) is { } user)
        {
            await emails.TrySendPasswordResetAsync(context, user, cancellationToken);
        }

        // The same answer whether or not the address has an account.
        return Results.Ok(new { success = true });
    }

    private static async Task<IResult> ResetPasswordAsync(
        ResetPasswordRequest request,
        UserManager<AppUser> users,
        IOneTimeTokenStore tokens,
        IAuthSessionStore sessionStore,
        EmailSettings emailSettings,
        IPasswordBreachChecker breaches,
        CancellationToken cancellationToken)
    {
        if (!emailSettings.PasswordResetAvailable)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "Password reset is not available.", "RESET_PASSWORD_DISABLED");
        }

        // Checked before the token is used up, so a rejected password does not cost the link.
        if (PasswordProblem(request.NewPassword) is { } problem)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, problem, "INVALID_PASSWORD");
        }

        if (await breaches.IsBreachedAsync(request.NewPassword!, cancellationToken))
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, BreachedPasswordMessage, "INVALID_PASSWORD");
        }

        var userId = string.IsNullOrEmpty(request.Token) ? null : await tokens.RedeemAsync(OneTimeTokenPurpose.PasswordReset, request.Token, cancellationToken);
        var user = userId is null ? null : await users.FindByIdAsync(userId);
        if (user is null)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "This reset link is invalid or has expired.", "INVALID_TOKEN");
        }

        user.PasswordHash = users.PasswordHasher.HashPassword(user, request.NewPassword!);
        // Changing the security stamp also saves the user.
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
        {
            return ApiResults.Error(StatusCodes.Status400BadRequest, "This reset link is invalid or has expired.", "INVALID_TOKEN");
        }

        // Whoever knew the old password is signed out everywhere, and other reset links stop working.
        await sessionStore.RemoveAllForUserAsync(user.Id, cancellationToken);
        await tokens.RemoveAllForUserAsync(OneTimeTokenPurpose.PasswordReset, user.Id, cancellationToken);

        return Results.Ok(new { success = true });
    }

    private static async Task<IResult> DeleteAccountAsync(
        DeleteAccountRequest request,
        HttpContext context,
        UserManager<AppUser> users,
        SessionManager sessions,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var session = context.GetSession()!;
        var user = await users.FindByIdAsync(session.Account.Id);
        if (user is null)
        {
            return ApiResults.Error(StatusCodes.Status401Unauthorized, ApiResults.UnauthorizedMessage);
        }

        if (user.PasswordHash is not null)
        {
            var password = request.Password ?? string.Empty;
            if (password.Length == 0 || password.Length > MaxPasswordLength || !await users.CheckPasswordAsync(user, password))
            {
                return ApiResults.Error(StatusCodes.Status400BadRequest, "The password is not correct.", "INVALID_PASSWORD");
            }
        }
        else if (time.GetUtcNow() - session.Session.CreatedAt > FreshSession)
        {
            // An account without a password is confirmed by a recent sign-in instead.
            return ApiResults.Error(StatusCodes.Status400BadRequest, "Sign out and sign in again, then delete your account.", "SESSION_NOT_FRESH");
        }

        try
        {
            await users.DeleteAsync(user);
        }
        catch (BillingCancellationException ex)
        {
            return ApiResults.Error(StatusCodes.Status502BadGateway, ex.Message, "BILLING_UNAVAILABLE");
        }

        sessions.ClearCookie(context);
        return Results.Ok(new { success = true });
    }

    private static IResult SignInWithGoogle(string? callbackURL, AuthSettings settings) =>
        settings.GoogleEnabled
            ? Results.Challenge(new AuthenticationProperties { RedirectUri = LocalPath.OrRoot(callbackURL) }, [GoogleDefaults.AuthenticationScheme])
            : ApiResults.Error(StatusCodes.Status404NotFound, "Google sign-in is not enabled.", "PROVIDER_NOT_FOUND");

    private static IResult SignInWithApple(string? callbackURL, AuthSettings settings) =>
        settings.AppleEnabled
            ? Results.Challenge(new AuthenticationProperties { RedirectUri = LocalPath.OrRoot(callbackURL) }, [AppleSignIn.Scheme])
            : ApiResults.Error(StatusCodes.Status404NotFound, "Apple sign-in is not enabled.", "PROVIDER_NOT_FOUND");

    private const int SignInAttemptsPerAccount = 10;

    private static readonly TimeSpan SignInAccountWindow = TimeSpan.FromMinutes(15);

    private const string BreachedPasswordMessage = "This password has appeared in a data breach, so it is one of the first that attackers try. Choose a different one.";

    private static readonly AppUser DummyUser = new() { Email = "nobody@invalid" };

    private static readonly Lazy<string> DummyHash = new(() => new PasswordHasher<AppUser>().HashPassword(DummyUser, Guid.NewGuid().ToString()));

    private static IResult InvalidCredentials() =>
        ApiResults.Error(StatusCodes.Status401Unauthorized, "Invalid email or password.", "INVALID_EMAIL_OR_PASSWORD");

    private static bool IsEmailAddress(string email) =>
        email.Length is > 0 and <= MaxEmailLength
        && !email.Any(char.IsWhiteSpace)
        && MailAddress.TryCreate(email, out var parsed)
        && parsed.Address == email;

    private static string? PasswordProblem(string? password) => password switch
    {
        null or { Length: < MinPasswordLength } => $"A password must be at least {MinPasswordLength} characters long.",
        { Length: > MaxPasswordLength } => $"A password can be at most {MaxPasswordLength} characters long.",
        _ => null,
    };

    private static UserResponse ToResponse(AppUser user, AuthSettings settings)
    {
        var account = user.ToAccount();
        return ToResponse(account, settings.IsOwner(account), settings.IsAdmin(account));
    }

    private static UserResponse ToResponse(UserAccount account, bool isOwner, bool isAdmin) =>
        new(account.Id, account.Name, account.Email, account.EmailVerified, account.Image, account.PasswordHash is not null, isOwner, isAdmin);
}

/// <summary>The two emails the app sends. Each carries a link that works for one hour.</summary>
internal sealed partial class AuthEmails(
    IEmailSender sender,
    IOneTimeTokenStore tokens,
    IOptions<AppOptions> options,
    TimeProvider time,
    ILogger<AuthEmails> logger)
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(1);

    private const string PendingVerificationCookie = "escribot-verify";

    /// <summary>
    /// Whether this browser is the one that asked for this very link (see
    /// <see cref="AuthEndpoints"/>' verify-email): its cookie holds the link's tag.
    /// </summary>
    public bool IsPendingVerificationFor(HttpContext context, string token) =>
        context.Request.Cookies[PendingVerificationCookie] is { Length: > 0 } pending
        && pending.Split('|').Contains(PendingTag(token), StringComparer.Ordinal);

    /// <summary>
    /// The tag of one verification link: an HMAC of its token under a key derived from
    /// <c>App:EncryptionSecret</c>. Only the server can make it, so a browser holds it only
    /// if the server gave it with that link; it lasts as long as the link and is spent with
    /// it. Being random-looking, a request for an address that already has a verified
    /// account can set a random entry of the same shape (see
    /// <see cref="MarkPendingVerificationDecoy"/>) and the response does not tell the two apart.
    /// </summary>
    private string PendingTag(string token)
    {
        var key = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"escribot/verify-browser-key\n{options.Value.EncryptionSecret}"));
        var mac = System.Security.Cryptography.HMACSHA256.HashData(key, System.Text.Encoding.UTF8.GetBytes($"escribot/verify-browser\n{token}"));
        return Convert.ToHexString(mac.AsSpan(0, 12)).ToLowerInvariant();
    }

    public static void ClearPendingVerification(HttpContext context) =>
        context.Response.Cookies.Delete(PendingVerificationCookie, PendingVerificationOptions(context, null));

    private static CookieOptions PendingVerificationOptions(HttpContext context, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = context.Request.IsHttps || context.RequestServices.GetRequiredService<IHostEnvironment>().IsProduction(),
        SameSite = SameSiteMode.Lax,
        Path = "/api/auth",
        Expires = expires,
        IsEssential = true,
    };

    /// <summary>Remembers in this browser that it asked for the user's link, for the link's lifetime.</summary>
    private void MarkPendingVerification(HttpContext context, string token) => AppendPendingTag(context, PendingTag(token));

    /// <summary>
    /// Sets the same cookie as a real request for a link, with a random entry that matches no
    /// account, where no link is sent because the address already has a verified account.
    /// </summary>
    public void MarkPendingVerificationDecoy(HttpContext context) =>
        AppendPendingTag(context, Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)).ToLowerInvariant());

    private void AppendPendingTag(HttpContext context, string tag)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        var existing = context.Request.Cookies[PendingVerificationCookie]?.Split('|', StringSplitOptions.RemoveEmptyEntries) ?? [];
        var tags = existing.Where(t => t != tag).TakeLast(2).Append(tag);
        context.Response.Cookies.Append(PendingVerificationCookie, string.Join('|', tags), PendingVerificationOptions(context, time.GetUtcNow() + TokenLifetime));
    }

    public Task TrySendVerificationAsync(HttpContext context, AppUser user, string? callbackUrl, CancellationToken cancellationToken) =>
        TrySendAsync(OneTimeTokenPurpose.EmailVerification, user, cancellationToken, token =>
        {
            // This browser, and only it, is signed in when it opens this link.
            MarkPendingVerification(context, token);
            var link = QueryHelpers.AddQueryString($"{BaseUrl(context)}/api/auth/verify-email", new Dictionary<string, string?>
            {
                ["token"] = token,
                ["callbackURL"] = LocalPath.OrRoot(callbackUrl),
            });
            return new OutgoingEmail(
                user.Email,
                "Verify your Escribot email",
                $"Welcome to Escribot. Confirm your email address by opening this link:\n\n{link}");
        });

    public Task TrySendPasswordResetAsync(HttpContext context, AppUser user, CancellationToken cancellationToken) =>
        TrySendAsync(OneTimeTokenPurpose.PasswordReset, user, cancellationToken, token =>
        {
            // Always the reset page: it is the one page that reads the token, and the one
            // the security headers serve with no-referrer.
            var link = QueryHelpers.AddQueryString($"{BaseUrl(context)}/reset-password", "token", token);
            return new OutgoingEmail(
                user.Email,
                "Reset your Escribot password",
                $"Open this link to choose a new password:\n\n{link}\n\nIf you did not request this, you can ignore this email.");
        });

    /// <summary>
    /// A failed delivery is logged, not reported to the caller: the response must not
    /// depend on whether the address has an account, and the person can ask again.
    /// </summary>
    private async Task TrySendAsync(OneTimeTokenPurpose purpose, AppUser user, CancellationToken cancellationToken, Func<string, OutgoingEmail> compose)
    {
        var token = SessionManager.NewToken();
        await tokens.CreateAsync(purpose, token, user.Id, time.GetUtcNow() + TokenLifetime, cancellationToken);
        try
        {
            await sender.SendAsync(compose(token), cancellationToken);
        }
        catch (EmailDeliveryException ex)
        {
            LogDeliveryFailed(logger, purpose, ex.Message);
        }
    }

    /// <summary>
    /// Links use the configured public address. Only outside production, where it may be
    /// unset, do they fall back to the address the request came to.
    /// </summary>
    private string BaseUrl(HttpContext context) =>
        options.Value.PublicUrl?.GetLeftPart(UriPartial.Authority) ?? $"{context.Request.Scheme}://{context.Request.Host}";

    [LoggerMessage(Level = LogLevel.Error, Message = "The {Purpose} email could not be sent. {Reason}")]
    private static partial void LogDeliveryFailed(ILogger logger, OneTimeTokenPurpose purpose, string reason);
}
