using Microsoft.Extensions.Options;
using Tevrin.Auth.Configuration;

namespace Tevrin.Auth.Hardening;

/// <summary>
/// FR-532, FR-540 (1.0.0): the auth host's Content-Security-Policy. Its pages load only their own stylesheet and images,
/// run no script, can't be framed, and post forms only to <c>auth</c> itself and the web app (the sign-in post's redirect
/// chain ends on the web app's callback, which <c>form-action</c> covers in some browsers). Set on every response: the
/// OAuth endpoints answer JSON or redirects, which the policy doesn't affect.
/// </summary>
public static class AuthPageHeaders
{
    public const string ContentSecurityPolicyHeader = "Content-Security-Policy";

    /// <summary>The policy (pure): <c>default-src 'none'; style-src 'self'; img-src 'self'; font-src 'self';
    /// form-action 'self' &lt;web origins&gt;; frame-ancestors 'none'; base-uri 'none'</c>.</summary>
    public static string ContentSecurityPolicy(IEnumerable<string> webOrigins)
    {
        ArgumentNullException.ThrowIfNull(webOrigins);
        var formAction = "'self'" + string.Concat(webOrigins.Distinct(StringComparer.OrdinalIgnoreCase).Select(origin => " " + origin));
        return $"default-src 'none'; style-src 'self'; img-src 'self'; font-src 'self'; form-action {formAction}; frame-ancestors 'none'; base-uri 'none'";
    }

    /// <summary>The web app's origins (pure): those of <c>App:PublicBaseUrl</c> and of the web client's redirect URIs
    /// (normally one), without paths.</summary>
    public static IReadOnlyList<string> WebOrigins(string? publicBaseUrl, IEnumerable<string> redirectUris)
    {
        ArgumentNullException.ThrowIfNull(redirectUris);
        return new[] { publicBaseUrl }.Concat(redirectUris)
            .Select(value => Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                ? uri.GetLeftPart(UriPartial.Authority)
                : null)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Adds the policy to every response, unless an endpoint already set one.</summary>
    public static IApplicationBuilder UseAuthPageHeaders(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var server = app.ApplicationServices.GetRequiredService<IOptions<AuthServerOptions>>().Value;
        var web = app.ApplicationServices.GetRequiredService<IOptions<AuthAppOptions>>().Value;
        var policy = ContentSecurityPolicy(WebOrigins(web.PublicBaseUrl, server.WebClient.RedirectUris));
        return app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                context.Response.Headers.TryAdd(ContentSecurityPolicyHeader, policy);
                return Task.CompletedTask;
            });
            await next(context);
        });
    }
}
