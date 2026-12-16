using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Escribot.Api.Auth;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Escribot.Api.Tests;

/// <summary>
/// "Continue with Apple" through the real OpenID Connect handler. Apple itself is replaced
/// by a stand-in that serves OIDC discovery, JWKS and the token endpoint.
/// </summary>
public class AppleSignInTests
{
    private const string PrivateRelayEmail = "relay123@privaterelay.appleid.com";
    private const string ThirdPartyEmail = "ana@example.test";
    private const string ClientId = "com.escribot.web";
    private const string TeamId = "TEAM123456";
    private const string KeyId = "KEY1234567";

    [Fact]
    public async Task Apple_sign_in_is_off_unless_all_four_settings_are_present()
    {
        await using var factory = new ApiFactory
        {
            Settings = new()
            {
                ["APPLE_CLIENT_ID"] = ClientId,
                ["APPLE_TEAM_ID"] = TeamId,
                ["APPLE_KEY_ID"] = KeyId,
            },
        };
        using var browser = factory.CreateBrowser();

        using var start = await browser.GetAsync("/api/auth/sign-in/apple");
        using var config = await browser.GetAsync("/api/auth/config");

        Assert.Equal(HttpStatusCode.NotFound, start.StatusCode);
        Assert.False((await AuthEndpointTests.Json(config)).GetProperty("appleEnabled").GetBoolean());
    }

    [Fact]
    public void Malformed_apple_private_key_fails_fast_without_leaking_the_secret()
    {
        var badKey = $"secret-not-a-key-{TestSecrets.NewSecret()}";
        var ex = Assert.Throws<InvalidOperationException>(() => AppleSignIn.LoadPrivateKey(badKey));

        Assert.Contains("APPLE_PRIVATE_KEY", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(badKey, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_private_key_accepts_raw_pem_escaped_pem_base64_pem_and_base64_der()
    {
        using var source = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem = source.ExportPkcs8PrivateKeyPem();
        var escapedPem = pem.Replace("\n", "\\n", StringComparison.Ordinal);
        var base64Pem = Convert.ToBase64String(Encoding.UTF8.GetBytes(pem));
        var base64Der = Convert.ToBase64String(source.ExportPkcs8PrivateKey());

        foreach (var format in new[] { pem, escapedPem, base64Pem, base64Der })
        {
            using var loaded = AppleSignIn.LoadPrivateKey(format);
            Assert.Equal(256, loaded.KeySize);
        }
    }

    [Fact]
    public async Task Create_client_secret_mints_a_valid_es256_jwt_for_apple()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var settings = new AuthSettings(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["APPLE_CLIENT_ID"] = ClientId,
                ["APPLE_TEAM_ID"] = TeamId,
                ["APPLE_KEY_ID"] = KeyId,
                ["APPLE_PRIVATE_KEY"] = key.ExportPkcs8PrivateKeyPem(),
            })
            .Build());

        var jwt = AppleSignIn.CreateClientSecret(settings, TimeProvider.System);
        var handler = new JsonWebTokenHandler();
        var validation = await handler.ValidateTokenAsync(jwt, new TokenValidationParameters
        {
            ValidIssuer = TeamId,
            ValidAudience = "https://appleid.apple.com",
            IssuerSigningKey = new ECDsaSecurityKey(key) { KeyId = KeyId },
            ValidateLifetime = true,
        });

        Assert.True(validation.IsValid);
        var token = handler.ReadJsonWebToken(jwt);
        Assert.Equal(KeyId, token.Kid);
        Assert.Equal(SecurityAlgorithms.EcdsaSha256, token.Alg);
        Assert.Equal(ClientId, token.Subject);
    }

    [Theory]
    [InlineData("abc@privaterelay.appleid.com", true)]
    [InlineData("Ana@iCloud.com", true)]
    [InlineData("ana@me.com", true)]
    [InlineData("ana@mac.com", true)]
    [InlineData("ana@example.test", false)]
    [InlineData("ana@noticloud.com", false)]
    [InlineData("icloud.com@example.test", false)]
    public void Apple_vouches_only_for_apple_hosted_and_private_relay_addresses(string email, bool expected)
    {
        Assert.Equal(expected, AppleSignIn.IsAppleAuthoritativeFor(email));
    }

    [Theory]
    [InlineData("""{"name":{"firstName":"Ana","lastName":"Perez"}}""", "Ana Perez")]
    [InlineData("""{"name":{"firstName":"Ana"}}""", "Ana")]
    [InlineData("""{"name":{"firstName":"  ","lastName":""}}""", null)]
    [InlineData("""{"email":"ana@icloud.com"}""", null)]
    [InlineData("not-json", null)]
    [InlineData(null, null)]
    public void Parse_user_name_reads_apple_first_login_payload(string? json, string? expected)
    {
        Assert.Equal(expected, AppleSignIn.ParseUserName(json));
    }

    [Fact]
    public async Task A_first_apple_sign_in_creates_a_verified_account_and_signs_in()
    {
        using var apple = new FakeApple { Email = PrivateRelayEmail };
        await using var factory = Factory(apple);
        using var browser = factory.CreateBrowser();

        using var config = await browser.GetAsync("/api/auth/config");
        Assert.True((await AuthEndpointTests.Json(config)).GetProperty("appleEnabled").GetBoolean());

        var userJson = """{"name":{"firstName":"Ana","lastName":"Perez"},"email":"relay123@privaterelay.appleid.com"}""";
        using var callback = await SignInWithAppleAsync(browser, "/vault", userJson);

        Assert.Equal("/vault", callback.Headers.Location!.OriginalString);
        Assert.True(apple.VerifiedClientSecret);
        var account = Assert.Single(factory.Data.Accounts.Values);
        Assert.True(account.EmailVerified);
        Assert.Null(account.PasswordHash);
        Assert.Equal("Ana Perez", account.Name);
        Assert.Equal(new[] { ("apple", apple.Subject) }, account.ExternalLogins.Select(l => (l.Provider, l.ProviderKey)));
        Assert.True(factory.Data.Settings.ContainsKey(account.Id));

        using var me = await browser.GetAsync("/api/auth/me");
        var user = (await AuthEndpointTests.Json(me)).GetProperty("user");
        Assert.Equal(PrivateRelayEmail, user.GetProperty("email").GetString());
        Assert.Equal("Ana Perez", user.GetProperty("name").GetString());
        Assert.False(user.GetProperty("hasPassword").GetBoolean());

        // Subsequent sign-in has no `user` form field and finds the same account.
        using var again = await SignInWithAppleAsync(factory.CreateBrowser(), "/");
        Assert.Equal("/", again.Headers.Location!.OriginalString);
        Assert.Single(factory.Data.Accounts);
        Assert.Single(factory.Data.Accounts.Values.Single().ExternalLogins);
    }

    [Fact]
    public async Task Apple_sign_in_takes_over_an_unverified_account_and_drops_its_unproven_password()
    {
        var password = $"pw-{TestSecrets.NewSecret()}";
        using var apple = new FakeApple { Email = "ana@icloud.com" };
        await using var factory = Factory(apple);
        using var squatter = factory.CreateBrowser();
        (await AuthEndpointTests.SignUpAsync(squatter, "ana@icloud.com", password)).Dispose();

        using var owner = factory.CreateBrowser();
        (await SignInWithAppleAsync(owner, "/")).Dispose();

        var account = Assert.Single(factory.Data.Accounts.Values);
        Assert.True(account.EmailVerified);
        Assert.Null(account.PasswordHash);
        using var squatterSession = await squatter.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, squatterSession.StatusCode);
        using var ownerSession = await owner.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, ownerSession.StatusCode);
    }

    [Fact]
    public async Task Apple_sign_in_keeps_the_password_of_an_account_that_was_already_verified()
    {
        var password = $"pw-{TestSecrets.NewSecret()}";
        using var apple = new FakeApple { Email = "ana@icloud.com" };
        await using var factory = Factory(apple);
        using var browser = factory.CreateBrowser();
        (await AuthEndpointTests.SignUpAsync(browser, "ana@icloud.com", password)).Dispose();
        (await browser.GetAsync(AuthEndpointTests.Link(factory.Emails.Sent.Single().Text))).Dispose();

        (await SignInWithAppleAsync(factory.CreateBrowser(), "/")).Dispose();

        Assert.NotNull(factory.Data.Accounts.Values.Single().PasswordHash);
        using var stillSignedIn = await browser.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, stillSignedIn.StatusCode);
    }

    [Fact]
    public async Task An_address_apple_has_not_verified_is_not_accepted()
    {
        using var apple = new FakeApple { Email = PrivateRelayEmail, EmailVerified = false };
        await using var factory = Factory(apple);
        using var browser = factory.CreateBrowser();

        using var callback = await SignInWithAppleAsync(browser, "/");

        Assert.Equal("/login?error=apple_email_not_verified", callback.Headers.Location!.OriginalString);
        Assert.Empty(factory.Data.Accounts);
        Assert.Empty(factory.Data.Sessions);
    }

    [Fact]
    public async Task An_apple_id_with_a_third_party_address_cannot_enter_an_existing_account()
    {
        var password = $"pw-{TestSecrets.NewSecret()}";
        using var apple = new FakeApple { Email = ThirdPartyEmail };
        await using var factory = Factory(apple);
        using var owner = factory.CreateBrowser();
        (await AuthEndpointTests.SignUpAsync(owner, ThirdPartyEmail, password)).Dispose();
        (await owner.GetAsync(AuthEndpointTests.Link(factory.Emails.Sent.Single().Text))).Dispose();

        using var stranger = factory.CreateBrowser();
        using var callback = await SignInWithAppleAsync(stranger, "/");

        Assert.Equal("/login?error=apple_account_not_linked", callback.Headers.Location!.OriginalString);
        using var me = await stranger.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        var account = Assert.Single(factory.Data.Accounts.Values);
        Assert.Empty(account.ExternalLogins);
        Assert.NotNull(account.PasswordHash);
    }

    [Fact]
    public async Task A_new_account_with_a_third_party_address_must_verify_before_signing_in_when_email_is_configured()
    {
        var settings = ApiFactory.EmailConfigured();
        settings["OWNER_EMAIL"] = ThirdPartyEmail;
        using var apple = new FakeApple { Email = ThirdPartyEmail };
        await using var factory = Factory(apple, settings);
        using var browser = factory.CreateBrowser();

        using var callback = await SignInWithAppleAsync(browser, "/vault");

        Assert.Equal("/login?verify=1", callback.Headers.Location!.OriginalString);
        Assert.False(factory.Data.Accounts.Values.Single().EmailVerified);
        Assert.Empty(factory.Data.Sessions);
        var email = Assert.Single(factory.Emails.Sent);
        Assert.Equal("Verify your Escribot email", email.Subject);

        // Resends stop after three in an hour.
        for (var i = 0; i < 4; i++)
        {
            using var repeat = await SignInWithAppleAsync(factory.CreateBrowser(), "/vault");
            Assert.Equal("/login?verify=1", repeat.Headers.Location!.OriginalString);
        }

        Assert.Equal(3, factory.Emails.Sent.Count);

        // Opening the verification link verifies the address and signs in.
        using var verify = await browser.GetAsync(AuthEndpointTests.Link(email.Text));
        Assert.Equal("/vault", verify.Headers.Location!.OriginalString);
        using var verified = await browser.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        Assert.True((await AuthEndpointTests.Json(verified)).GetProperty("user").GetProperty("isOwner").GetBoolean());
    }

    [Fact]
    public async Task The_allowlist_applies_to_apple_sign_ups_too()
    {
        using var apple = new FakeApple { Email = PrivateRelayEmail };
        await using var factory = Factory(apple, new() { ["ALLOWED_SIGNUP_EMAILS"] = "invited@example.test" });
        using var browser = factory.CreateBrowser();

        using var callback = await SignInWithAppleAsync(browser, "/");

        Assert.Equal("/login?error=signup_not_allowed", callback.Headers.Location!.OriginalString);
        Assert.Empty(factory.Data.Accounts);
    }

    [Fact]
    public async Task A_callback_that_does_not_belong_to_a_sign_in_started_in_this_browser_is_refused()
    {
        using var apple = new FakeApple { Email = PrivateRelayEmail };
        await using var factory = Factory(apple);
        using var victim = factory.CreateBrowser();
        using var attacker = factory.CreateBrowser();
        using var start = await attacker.GetAsync("/api/auth/sign-in/apple");
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"].ToString();

        using var forged = await PostAppleCallbackAsync(victim, "stolen", state);
        using var madeUp = await PostAppleCallbackAsync(victim, "stolen", "not-a-real-state");

        Assert.Equal("/login?error=apple_sign_in_failed", forged.Headers.Location!.OriginalString);
        Assert.Equal("/login?error=apple_sign_in_failed", madeUp.Headers.Location!.OriginalString);
        Assert.Empty(factory.Data.Sessions);
    }

    [Fact]
    public async Task The_sign_in_started_on_one_instance_can_finish_on_another()
    {
        var secret = TestSecrets.NewSecret();
        using var apple = new FakeApple { Email = PrivateRelayEmail };
        await using var first = Factory(apple, secret: secret);
        await using var second = Factory(apple, secret: secret);
        using var onFirst = first.CreateBrowser();
        using var start = await onFirst.GetAsync("/api/auth/sign-in/apple");
        var query = QueryHelpers.ParseQuery(start.Headers.Location!.Query);
        apple.NextNonce = query["nonce"].ToString();

        using var onSecond = second.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        var request = BuildAppleCallbackRequest("a-code", query["state"].ToString(), userJson: null);
        request.Headers.Add("Cookie", string.Join("; ", start.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0])));
        using var callback = await onSecond.SendAsync(request);

        Assert.Equal("/", callback.Headers.Location!.OriginalString);
        Assert.Single(second.Data.Accounts);
    }

    private static ApiFactory Factory(FakeApple apple, Dictionary<string, string?>? settings = null, string? secret = null) => new()
    {
        EncryptionSecret = secret ?? TestSecrets.NewSecret(),
        Settings = new(settings ?? [])
        {
            ["APPLE_CLIENT_ID"] = ClientId,
            ["APPLE_TEAM_ID"] = TeamId,
            ["APPLE_KEY_ID"] = KeyId,
            ["APPLE_PRIVATE_KEY"] = apple.ClientSigningKeyPem,
        },
        ConfigureServices = services => services.Configure<OpenIdConnectOptions>(AppleSignIn.Scheme, options => options.BackchannelHttpHandler = apple),
    };

    /// <summary>Starts the sign-in, pretends the person approved it at Apple, and posts the form_post callback.</summary>
    private static async Task<HttpResponseMessage> SignInWithAppleAsync(HttpClient browser, string callbackUrl, string? userJson = null)
    {
        using var start = await browser.GetAsync($"/api/auth/sign-in/apple?callbackURL={Uri.EscapeDataString(callbackUrl)}");
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var toApple = start.Headers.Location!;
        Assert.Equal("appleid.apple.com", toApple.Host);
        var query = QueryHelpers.ParseQuery(toApple.Query);
        Assert.Equal("https://localhost/api/auth/callback/apple", query["redirect_uri"].ToString());
        Assert.Equal("form_post", query["response_mode"].ToString());

        // Pass the nonce via the authorization code so FakeApple embeds it in the id_token.
        return await PostAppleCallbackAsync(browser, $"code:{query["nonce"]}", query["state"].ToString(), userJson);
    }

    private static Task<HttpResponseMessage> PostAppleCallbackAsync(HttpClient browser, string code, string state, string? userJson = null) =>
        browser.SendAsync(BuildAppleCallbackRequest(code, state, userJson));

    private static HttpRequestMessage BuildAppleCallbackRequest(string code, string state, string? userJson)
    {
        var form = new Dictionary<string, string>
        {
            ["code"] = code,
            ["state"] = state,
        };
        if (userJson is not null)
        {
            form["user"] = userJson;
        }

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/callback/apple")
        {
            Content = new FormUrlEncodedContent(form),
        };
        // Mimic the real cross-site form POST sent by Apple's sign-in page.
        request.Headers.Add("Origin", "https://appleid.apple.com");
        request.Headers.Add("Sec-Fetch-Site", "cross-site");
        return request;
    }

    private sealed class FakeApple : HttpMessageHandler
    {
        private readonly ECDsa _clientKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly RSA _appleIdTokenKey = RSA.Create(2048);
        private const string AppleSigningKid = "apple-test-key";

        public string ClientSigningKeyPem => _clientKey.ExportPkcs8PrivateKeyPem();

        public string Subject { get; } = Guid.NewGuid().ToString("N");

        public required string Email { get; init; }

        public bool EmailVerified { get; init; } = true;

        public string? NextNonce { get; set; }

        public bool VerifiedClientSecret { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/.well-known/openid-configuration", StringComparison.Ordinal))
            {
                return JsonResponse(new
                {
                    issuer = "https://appleid.apple.com",
                    authorization_endpoint = "https://appleid.apple.com/auth/authorize",
                    token_endpoint = "https://appleid.apple.com/auth/token",
                    jwks_uri = "https://appleid.apple.com/auth/keys",
                    response_types_supported = new[] { "code" },
                    subject_types_supported = new[] { "public" },
                    id_token_signing_alg_values_supported = new[] { "RS256" },
                });
            }

            if (path.EndsWith("/auth/keys", StringComparison.Ordinal))
            {
                var rsaKey = new RsaSecurityKey(_appleIdTokenKey) { KeyId = AppleSigningKid };
                var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(rsaKey);
                return JsonResponse(new
                {
                    keys = new[]
                    {
                        new { kty = jwk.Kty, kid = AppleSigningKid, use = "sig", alg = "RS256", n = jwk.N, e = jwk.E },
                    },
                });
            }

            if (path.EndsWith("/auth/token", StringComparison.Ordinal))
            {
                var formBody = await request.Content!.ReadAsStringAsync(cancellationToken);
                var form = QueryHelpers.ParseQuery(formBody);
                var clientSecret = form["client_secret"].ToString();
                var handler = new JsonWebTokenHandler();
                var validation = await handler.ValidateTokenAsync(clientSecret, new TokenValidationParameters
                {
                    ValidIssuer = TeamId,
                    ValidAudience = "https://appleid.apple.com",
                    IssuerSigningKey = new ECDsaSecurityKey(_clientKey) { KeyId = KeyId },
                    ValidateLifetime = true,
                });
                Assert.True(validation.IsValid, "Apple client_secret JWT did not validate.");
                VerifiedClientSecret = true;

                var code = form["code"].ToString();
                var nonce = code.StartsWith("code:", StringComparison.Ordinal) ? code["code:".Length..] : NextNonce;

                var claims = new List<Claim>
                {
                    new(JwtRegisteredClaimNames.Sub, Subject),
                    new(JwtRegisteredClaimNames.Email, Email),
                    new("email_verified", EmailVerified ? "true" : "false"),
                };
                if (!string.IsNullOrEmpty(nonce))
                {
                    claims.Add(new Claim(JwtRegisteredClaimNames.Nonce, nonce));
                }

                var now = DateTime.UtcNow;
                var signingKey = new RsaSecurityKey(_appleIdTokenKey) { KeyId = AppleSigningKid };
                var idToken = handler.CreateToken(new SecurityTokenDescriptor
                {
                    Issuer = "https://appleid.apple.com",
                    Audience = ClientId,
                    Subject = new ClaimsIdentity(claims),
                    IssuedAt = now,
                    NotBefore = now,
                    Expires = now.AddMinutes(5),
                    SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256),
                });

                return JsonResponse(new
                {
                    access_token = "apple-access-token",
                    token_type = "Bearer",
                    expires_in = 3600,
                    id_token = idToken,
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage JsonResponse(object body) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _clientKey.Dispose();
                _appleIdTokenKey.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
