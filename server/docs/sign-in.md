# Sign-in

How accounts, sessions and email work, under `/api/auth/...`. The code is in `Escribot.Api/Auth` and
`Escribot.Api/Email`.

## Parts

| Part | What it does |
|---|---|
| ASP.NET Core Identity (`UserManager<AppUser>`) | Validates new users, hashes and checks passwords |
| `AccountUserStore` | The Identity user store, over `IUserAccountRepository` and so Cosmos DB |
| `SessionManager`, `SessionAuthenticationHandler` | The session cookie and its check on every request |
| `ApiGuard` | Requires a session on every `/api` route unless it is public; refuses cross-site changes |
| `AccountService` | Creates accounts under the allowlist and gives them their starting data |
| `AccountDeletion` | Deletes a user's files, then their documents |
| `IEmailSender` | Sends the verification and reset emails |

## Endpoints

All under `/api/auth`. Errors are `{ "error": "...", "code": "..." }`.

| Method and path | Body or query | Result |
|---|---|---|
| `POST /sign-up/email` | `name`, `email`, `password`, `callbackURL?` | `{ user, verificationRequired }` |
| `POST /sign-in/email` | `email`, `password` | `{ user }`; 401 `INVALID_EMAIL_OR_PASSWORD`; 403 `EMAIL_NOT_VERIFIED` |
| `POST /sign-out` | | `{ success }` |
| `GET /me` | | `{ user }`, or 401 |
| `GET /verify-email` | `token`, `callbackURL?` | Redirect to `callbackURL`, signed in if this browser asked for the link, otherwise to `/login?verified=1`; `?error=invalid_token` on failure |
| `POST /send-verification-email` | `email`, `callbackURL?` | `{ success }` always |
| `POST /request-password-reset` | `email` | `{ success }` always; the emailed link always opens `/reset-password` |
| `POST /reset-password` | `token`, `newPassword` | `{ success }`; 400 `INVALID_TOKEN` |
| `POST /delete-user` | `password` | `{ success }`; 400 `INVALID_PASSWORD` |
| `GET /config` | | `{ googleEnabled, appleEnabled, passwordResetAvailable, emailVerificationRequired }` |
| `GET /sign-in/google` | `callbackURL?` | Redirect to Google |
| `GET /callback/google` | | Google's redirect URI; redirects to `callbackURL`, signed in |
| `GET /sign-in/apple` | `callbackURL?` | Redirect to Apple |
| `POST /callback/apple` | `code`, `state`, `user?` | Apple's `form_post` return URL; redirects to `callbackURL`, signed in |

`user` is `{ id, name, email, emailVerified, image, hasPassword, isOwner, isAdmin }`.

Google and Apple sign-in start with a plain link to `GET /sign-in/google` or `GET /sign-in/apple`,
and the reset email links straight to the `/reset-password?token=...` page.

## Sessions

- The cookie holds a random 256-bit token and nothing else. The session is a `lookups`
  document found by the SHA-256 of the token, so a copy of the database gives nobody a
  working session.
- A session lasts 30 days. When one is used more than a day after it was last extended,
  it and its cookie get 30 days again.
- Every request reads the session and its account. Signing out, resetting the password and
  deleting the account remove sessions on the server, so they end at once everywhere.
- The cookie is `HttpOnly`, `SameSite=Lax`, `Path=/`. Over HTTPS, and always in production,
  it is also `Secure` and named `__Host-escribot-session`.

## Rules

- **Passwords:** 8 to 128 characters. Stored as Identity's PBKDF2 hash. In production, sign-up
  and reset also refuse a password listed in Have I Been Pwned (`PwnedPasswordsChecker`: the
  k-anonymity range API with padding, so only 5 hex characters of the SHA-1 leave the server;
  3-second timeout; if the check fails the password is accepted). `PWNED_PASSWORDS_CHECK=false`
  turns it off.
- **Email verification** is required only when email is configured. Until then a new
  account has no session and sign-in answers 403. Opening the link signs in only the browser
  that asked for it: sign-up and resend set the `escribot-verify` cookie (path `/api/auth`,
  HttpOnly, 1 hour, up to 3 entries). Each entry is the tag of one link: an HMAC of its token
  under a key derived from `App:EncryptionSecret`, so it binds this browser to that link only,
  not to the account, and is spent with the link. A link opened anywhere else verifies the
  address and goes to `/login?verified=1`, so a link someone forwards cannot sign the
  reader into the sender's account. Where no link is sent because the address already has
  a verified account, the cookie gets a random entry of the same shape. Without email, outside production, the
  link is printed to the console and the account is signed in straight away.
- **Password reset** needs a way to deliver the link: email, or the console outside
  production. In production without email it is disabled and says so.
- **Allowlist:** with `ALLOWED_SIGNUP_EMAILS` set, only those addresses and `OWNER_EMAIL` can
  create an account, by password, Google or Apple.
- **Owner and admins:** `OWNER_EMAIL` and `ADMIN_EMAILS` count only for a verified address.
  The session carries the roles `owner` and `admin`, and the `Admin` authorization policy
  requires the second.
- **Deleting an account** needs the password. An account without one (Google or Apple only) needs
  a session started within the last day instead. The Stripe customer is deleted first;
  if Stripe cannot be reached nothing is deleted and the answer is 502 with
  `code: "BILLING_UNAVAILABLE"`.
- **Rate limits per client address:** sign-in 5 a minute, sign-up 10 an hour, reset request
  3 an hour (the same for sending the verification email again), reset 5 in 10 minutes,
  and 100 a minute over all of `/api/auth`. They are always on, counted by `IRateLimiter`.
  Sign-in is also limited per address signed in to: 10 attempts in 15 minutes
  (`auth:sign-in-account:{email}`), 429 `RATE_LIMITED`, so guesses spread over many client
  addresses still stop.
- **Signed-out API calls** get 401 with `{"error":"Unauthorized — please sign in."}`. Public:
  `/api/auth/...`, `/api/stripe/webhook`, `/api/errors`, `/api/billing/prices`.

## Links, enumeration and Google

- **Enumeration:** when verification is required, signing up with a taken address answers
  exactly as for a new one. Reset and resend always answer the same.
- **Links last an hour.** A reset link works once, and a reset also signs the account out
  everywhere and cancels its other reset links. A verification link signs in only the
  first time it is opened; opening it again just goes on to the app, because mail
  scanners often open links before the person does.
- **Google and existing accounts.** An account already linked to a Google identity is
  entered by that identity. Otherwise accounts are matched by email address, and only
  when Google itself knows who controls the address today: a Gmail address, or a Google
  Workspace account (it carries its domain in `hd`). For any other address Google checked
  the mailbox once, when the Google Account was made, so `email_verified` proves nothing
  now. Such a sign-in never enters or links an existing account (`/login?error=
  google_account_not_linked`), and a new account from it starts unverified and gets the
  verification email like any other. When email verification is required, no session is
  started and the callback redirects to `/login?verify=1` until the address is verified.
  Each such Google sign-in also sends the verification email again, up to three times an
  hour per account; past that it still redirects but sends nothing.
- **Google and an unverified account.** If the matching account was never verified, its
  password was set by someone who never proved they own the address: that password and
  its sessions are removed when a Google sign-in that does prove it takes the account over.
- **Cross-site requests:** a `POST`, `PUT`, `PATCH` or `DELETE` to `/api` with an `Origin`
  header must come from the app's own address (`App:PublicUrl` or the address requested).
  One the browser marks `Sec-Fetch-Site: cross-site` is refused too, with or without
  `Origin`. Both answer 403. `/api/stripe/webhook` is exempt from the `Sec-Fetch-Site`
  rule (Stripe's signature authenticates it; see `billing.md`), and `POST /api/auth/callback/apple`
  is exempt from both because Apple delivers its OIDC `form_post` callback cross-site (the
  sealed OIDC `state` correlation cookie authenticates it).
- **Redirect targets** taken from a request (`callbackURL`) are used only if they are a
  path on this site. The password-reset link is never taken from the request: it always
  opens `/reset-password`, which is served with `Referrer-Policy: no-referrer`.

## Email

`IEmailSender` has three implementations, chosen at startup:

| When | Sender |
|---|---|
| `AZURE_COMMUNICATION_CONNECTION_STRING` and `EMAIL_FROM` are set | Azure Communication Services |
| Neither, outside production | Prints the message to standard output (not to logs or telemetry) |
| Neither, in production | Sends nothing and logs a warning without the link |

- `EMAIL_FROM` must be a MailFrom address on a domain connected to the Communication
  Services resource. `Name <address>` is accepted and reduced to the address.
- A send returns once Azure has accepted the message; the app does not wait for delivery.
  What happened next (delivered, bounced, suppressed, filtered as spam) is in the
  `ACSEmailStatusUpdateOperational` table of the app's Log Analytics workspace; the
  diagnostic setting is in `infra/acs/acs.bicep`.
- A failed send is logged as `Email delivery failed (status)` with no other detail and
  does not fail the request, which would reveal whether the address has an account.
- **Azure sending limits:** 30 a minute and 100 an hour on a verified custom domain, 5 and
  10 on an Azure-managed domain. The app's limits are per client address, so many
  different visitors can still exceed them; ask Azure for higher limits before a launch.

## Google

On when `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET` are both set. The redirect URI to
register is `<public URL>/api/auth/callback/google` (for local development through the
AppHost, `http://localhost:5173/api/auth/callback/google`, with both values set in the
AppHost's user secrets).

The state of the round trip to Google is sealed with a key derived from
`App:EncryptionSecret` (`SecretDataProtectionProvider`) instead of ASP.NET Core's data
protection key ring. A key ring would have to be stored and shared between instances
that start from nothing; every instance already has the secret. The correlation cookie
uses `SameSite=Lax` so the top-level GET callback works over both HTTPS and local HTTP.

## Apple

On when `APPLE_CLIENT_ID` (Services ID), `APPLE_TEAM_ID`, `APPLE_KEY_ID` and
`APPLE_PRIVATE_KEY` (the `.p8` ECDSA P-256 private key, as raw PEM, `\n`-escaped PEM, or
Base64) are all set. The return URL to register in the Apple Developer portal is
`<public URL>/api/auth/callback/apple` (Apple requires HTTPS and a real domain).

The handler uses OpenID Connect (`response_type=code`, `response_mode=form_post`, scopes
`openid email name`), mints Apple's short-lived ES256 `client_secret` JWT on each code
exchange, and reads the person's name from Apple's first-login `user` form field. The OIDC
state and nonce cookies are sealed with `SecretDataProtectionProvider` and set
`SameSite=None; Secure` so Apple's cross-site `form_post` callback carries them back.

Apple is treated as authoritative for the mailbox only for Apple-controlled domains
(`@privaterelay.appleid.com`, `@icloud.com`, `@me.com`, `@mac.com`). For any other Apple ID
address, Apple sign-in follows the same rule as a non-Gmail Google account: it never enters
or links an existing account (`/login?error=apple_account_not_linked`), and a new account
starts unverified and verifies by email (`/login?verify=1`, resending up to three times an
hour per account).

## Behind the Azure Container Apps ingress

Set `App__TrustForwardedHeaders=true`. The client address for rate limits and the `https`
scheme for Google's redirect URI then come from `X-Forwarded-For` and `X-Forwarded-Proto`.
Only the last `X-Forwarded-For` entry, the one the ingress adds, is used. Do not set it
when clients can reach the app directly.

Do not set `ASPNETCORE_FORWARDEDHEADERS_ENABLED`. It adds ASP.NET Core's own
forwarded-headers pass ahead of the app's, which takes the ingress's entry and leaves the
app reading the one before it, written by the client. The app refuses to start when it
is set.

## Behind Cloudflare's proxy

There, the last `X-Forwarded-For` entry is a Cloudflare edge server, shared by many
visitors: rate limits keyed on it would let one abuser lock everyone out of sign-in.
Set `App__CloudflareIpRanges` to Cloudflare's CIDR ranges (the deployment does, from
`infra/cloudflare-ips.json`, when `BEHIND_CLOUDFLARE=true`). A request whose forwarded
address is in one of those ranges then takes its client address from `CF-Connecting-IP`
(`CloudflareClientAddress`). Any other request keeps the forwarded address and ignores
the header, since anyone could send it. The setting requires
`App__TrustForwardedHeaders=true`, and the ingress admits only Cloudflare's ranges, so
the proxy can't be skipped.

## Not done here

- **Changing an email address** is still not supported.
