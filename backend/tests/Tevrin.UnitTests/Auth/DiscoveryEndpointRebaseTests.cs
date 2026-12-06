using Tevrin.Auth.Server;

namespace Tevrin.UnitTests.Auth;

/// <summary>FR-468: discovery endpoints are absolute under <c>Auth:Issuer</c>, never the request's host.</summary>
public class DiscoveryEndpointRebaseTests
{
    private static readonly Uri Issuer = new("https://auth.tevrin.dev/");

    [Theory]
    [InlineData("http://localhost/", "http://localhost/.well-known/jwks", "https://auth.tevrin.dev/.well-known/jwks")]
    [InlineData("http://10.0.0.5:8080/", "http://10.0.0.5:8080/connect/token", "https://auth.tevrin.dev/connect/token")]
    [InlineData(null, "http://elsewhere/connect/token", "https://auth.tevrin.dev/connect/token")]
    public void FR468_an_endpoint_built_from_the_request_host_is_rebased_onto_the_issuer(string? baseUri, string endpoint, string expected)
    {
        var rebased = RegistrationEndpointMetadataHandler.Rebase(Issuer, baseUri is null ? null : new Uri(baseUri), new Uri(endpoint));

        Assert.Equal(expected, rebased!.AbsoluteUri);
    }

    [Fact]
    public void FR468_an_issuer_without_a_trailing_slash_keeps_its_path_and_null_stays_null()
    {
        var rebased = RegistrationEndpointMetadataHandler.Rebase(new Uri("https://tevrin.example/auth"), null, new Uri("connect/register", UriKind.Relative));

        Assert.Equal("https://tevrin.example/auth/connect/register", rebased!.AbsoluteUri);
        Assert.Null(RegistrationEndpointMetadataHandler.Rebase(Issuer, null, null));
    }
}
