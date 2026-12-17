using System.ComponentModel.DataAnnotations;

namespace Tevrin.Api.Auth;

/// <summary>Authentication settings (section <c>Auth</c>). No secrets here.</summary>
public sealed class TevrinAuthOptions
{
    public const string SectionName = "Auth";

    public CookieSettings Cookie { get; set; } = new();

    public RateLimitSettings RateLimits { get; set; } = new();

    public sealed class CookieSettings
    {
        /// <summary><c>Auth:Cookie:SecurePolicy</c>. Default <c>SameAsRequest</c>, because local Kubernetes serves
        /// plain http://localhost:8080; set <c>Always</c> wherever the app is behind TLS.</summary>
        public CookieSecurePolicy SecurePolicy { get; set; } = CookieSecurePolicy.SameAsRequest;
    }

    public sealed class RateLimitSettings
    {
        /// <summary>Unused since FR-538 (1.0.0, M109) removed <c>/api/auth/login</c>: password sign-in is on the auth host
        /// (<c>Auth:RateLimits:SignInPerIpPerMinute</c> there). Kept so existing configuration still binds.</summary>
        [Range(1, 100_000)]
        public int LoginPerMinute { get; set; } = 5;

        /// <summary>Unused since FR-538 (1.0.0, M109) removed <c>/api/auth/register</c> (see <see cref="LoginPerMinute"/>).</summary>
        [Range(1, 100_000)]
        public int RegisterPerMinute { get; set; } = 5;

        /// <summary>FR-337: pipeline webhook calls per minute per client IP (the anonymous hook route).</summary>
        [Range(1, 100_000)]
        public int WebhookPerMinute { get; set; } = 120;

        /// <summary>FR-457: tool tests per minute per user (§6: 10).</summary>
        [Range(1, 100_000)]
        public int ToolTestPerMinute { get; set; } = 10;

        /// <summary>FR-460: pipeline validations per minute per user (the builder validates as the user edits).</summary>
        [Range(1, 100_000)]
        public int PipelineValidatePerMinute { get; set; } = 120;

        /// <summary>FR-514: rule tests per minute per user (the Rules page tests as the user edits).</summary>
        [Range(1, 100_000)]
        public int RuleTestPerMinute { get; set; } = 60;

        /// <summary>FR-485: marketplace searches per minute per user (the page searches as the user types).</summary>
        [Range(1, 100_000)]
        public int MarketplaceSearchPerMinute { get; set; } = 120;

        /// <summary>FR-483: verification emails asked for per minute per user.</summary>
        [Range(1, 100_000)]
        public int VerifyEmailPerMinute { get; set; } = 3;

        /// <summary>FR-483: verification link confirmations per minute per client IP (the anonymous confirm route).</summary>
        [Range(1, 100_000)]
        public int VerifyEmailConfirmPerMinute { get; set; } = 10;

        /// <summary>FR-482: invite-list additions per minute per user (each may email new addresses).</summary>
        [Range(1, 100_000)]
        public int PackInvitePerMinute { get; set; } = 30;

        /// <summary>FR-589 (1.1.0): profile picture uploads per user in a 10-minute window (each decodes a picture of up
        /// to 4096 × 4096 px).</summary>
        [Range(1, 100_000)]
        public int AvatarUploadsPer10Minutes { get; set; } = 10;

        /// <summary>FR-592 (1.1.0): personal channel test messages per minute per user (each sends one real message).</summary>
        [Range(1, 100_000)]
        public int NotificationChannelTestPerMinute { get; set; } = 5;
    }
}

/// <summary>Scheme, cookie, claim and policy names used across the auth setup.</summary>
public static class AuthConstants
{
    /// <summary>Default policy scheme: Bearer API token when an <c>Authorization: Bearer</c> header is present,
    /// otherwise the Identity cookie.</summary>
    public const string SmartScheme = "Tevrin";

    public const string ApiTokenScheme = "ApiToken";

    public const string GitHubScheme = "GitHub";

    /// <summary>The session cookie. FR-368 (§4.85): it is the only one read; a cookie under the pre-0.8.0 name is ignored.</summary>
    public const string AuthCookieName = "tevrin.auth";

    public const string ExternalCookieName = "tevrin.external";

    public const string AntiforgeryCookieName = "tevrin.af";

    /// <summary>Readable (non-HttpOnly) cookie carrying the antiforgery request token for the SPA.</summary>
    public const string XsrfCookieName = "XSRF-TOKEN";

    public const string XsrfHeaderName = "X-XSRF-TOKEN";

    /// <summary>Marks an API-token principal. Built per request by <see cref="ApiTokenAuthenticationHandler"/> and never
    /// stored in a cookie, so no other claim name is read (FR-368).</summary>
    public const string TokenIdClaim = "tevrin:token_id";

    public const string AdminPolicy = "Admin";

    /// <summary>Signed in with the browser cookie, not an API token: token management and role changes can't be
    /// done with a (possibly leaked) API token.</summary>
    public const string BrowserSessionPolicy = "BrowserSession";

    /// <summary>FR-337: the anonymous pipeline webhook route.</summary>
    public const string WebhookRateLimit = "pipeline-webhook";

    /// <summary>FR-457: a user pack's tool tests, per signed-in user.</summary>
    public const string ToolTestRateLimit = "pack-tool-test";

    /// <summary>FR-460: a user pack's pipeline validations, per signed-in user.</summary>
    public const string PipelineValidateRateLimit = "pack-pipeline-validate";

    /// <summary>FR-514: a user pack's rule tests, per signed-in user.</summary>
    public const string RuleTestRateLimit = "pack-rule-test";

    /// <summary>FR-485: marketplace searches, per signed-in user.</summary>
    public const string MarketplaceSearchRateLimit = "marketplace-search";

    /// <summary>FR-483: asking for a verification email, per signed-in user.</summary>
    public const string VerifyEmailRateLimit = "verify-email";

    /// <summary>FR-483: confirming a verification link, per client IP.</summary>
    public const string VerifyEmailConfirmRateLimit = "verify-email-confirm";

    /// <summary>FR-482: adding invites to a pack, per signed-in user.</summary>
    public const string PackInviteRateLimit = "pack-invite";

    /// <summary>FR-589: uploading a profile picture, per signed-in user (a 10-minute window).</summary>
    public const string AvatarUploadRateLimit = "avatar-upload";

    /// <summary>FR-592: testing a personal notification channel, per signed-in user.</summary>
    public const string NotificationChannelTestRateLimit = "notification-channel-test";
}
