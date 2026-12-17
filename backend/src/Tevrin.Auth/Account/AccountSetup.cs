using Microsoft.AspNetCore.Identity;
using Tevrin.Auth.Configuration;
using Tevrin.Auth.Hardening;
using Tevrin.Platform.Accounts;

namespace Tevrin.Auth.Account;

/// <summary>
/// FR-532–FR-534 (1.0.0): accounts on the auth host. ASP.NET Identity over the <c>users</c> tables with the rules shared
/// with <c>api</c> (<see cref="TevrinIdentity"/>), the <c>tevrin.idp</c> session cookie (<see cref="IdpSession"/>),
/// antiforgery for the forms, the Razor Pages under <c>/account</c>, their per-IP limits and the key ring in the
/// database (<see cref="AuthKeyRing"/>).
/// </summary>
public static class AccountSetup
{
    public static IServiceCollection AddAuthAccounts(this IServiceCollection services, AuthStartup startup, string environmentName)
    {
        ArgumentNullException.ThrowIfNull(startup);
        var development = string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase);
        var secure = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

        services.AddTevrinIdentity();
        services.AddTevrinSignInTickets(); // FR-537: tickets, the "Continue with …" providers and the login linker
        services.AddTevrinPasswordChanges(); // FR-588: /account/password; the notice email is queued for api's worker
        services.AddAuthentication(options =>
            {
                options.DefaultScheme = IdpSession.Scheme;
                options.DefaultSignInScheme = IdpSession.Scheme;
            })
            .AddCookie(IdpSession.Scheme, options =>
            {
                options.Cookie.Name = IdpSession.CookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.Path = "/";
                options.Cookie.SecurePolicy = secure;
                options.Cookie.IsEssential = true;
                options.ExpireTimeSpan = IdpSession.Lifetime;
                options.SlidingExpiration = true;
                options.LoginPath = "/account/signin";
                options.AccessDeniedPath = "/account/error";
                options.ReturnUrlParameter = "ReturnUrl";
                options.Events.OnValidatePrincipal = SecurityStampValidator.ValidatePrincipalAsync;
            });
        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = IdpSession.SecurityStampInterval;
            options.OnRefreshingPrincipal = IdpSession.KeepSessionClaimsAsync;
        });

        services.AddAntiforgery(options =>
        {
            options.Cookie.Name = IdpSession.AntiforgeryCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/account";
            options.Cookie.SecurePolicy = secure;
            // FR-532: frame-ancestors 'none' (AuthPageHeaders) and X-Frame-Options DENY (Tevrin.Hosting) already apply.
            options.SuppressXFrameOptionsHeader = true;
        });

        services.AddRazorPages();
        services.AddSingleton<AccountRateLimiter>();
        services.AddSingleton<AuthWebLinks>();
        services.AddAuthKeyRing(startup, AuthConfigurationRules.IsEphemeralEnvironment(environmentName));
        return services;
    }
}
