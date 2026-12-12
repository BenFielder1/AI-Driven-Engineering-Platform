using Microsoft.Extensions.Options;
using Tevrin.Auth.Configuration;

namespace Tevrin.Auth.Account;

/// <summary>FR-532: the web app's links the sign-in pages show: home (<c>App:PublicBaseUrl</c>, else the origin of the
/// first web client redirect URI) and "Sign in again" (its <c>/login</c>).</summary>
public sealed class AuthWebLinks(IOptions<AuthAppOptions> app, IOptions<AuthServerOptions> server)
{
    public string Home { get; } = HomeUrl(app.Value.PublicBaseUrl, server.Value.WebClient.RedirectUris);

    public string SignInAgain => Home.TrimEnd('/') + "/login";

    /// <summary>The web app's home (pure); <c>/</c> when nothing is configured.</summary>
    public static string HomeUrl(string? publicBaseUrl, IEnumerable<string> redirectUris)
    {
        if (Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var configured) && (configured.Scheme == Uri.UriSchemeHttps || configured.Scheme == Uri.UriSchemeHttp))
        {
            return configured.AbsoluteUri.TrimEnd('/') + "/";
        }

        return Hardening.AuthPageHeaders.WebOrigins(null, redirectUris) is [var origin, ..] ? origin + "/" : "/";
    }
}
