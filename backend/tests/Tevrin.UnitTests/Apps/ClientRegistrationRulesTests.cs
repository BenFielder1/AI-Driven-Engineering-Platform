using System.Text.Json;
using Tevrin.Platform.Domain.Apps;

namespace Tevrin.UnitTests.Apps;

/// <summary>FR-474 (1.0.0), RFC 7591: the one registration profile (client credentials, secret basic or post).</summary>
public class ClientRegistrationRulesTests
{
    private static ClientRegistrationCheck Check(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ClientRegistrationRules.Check(document.RootElement.Clone());
    }

    [Fact]
    public void FR474_the_profile_is_accepted_with_client_secret_basic_by_default()
    {
        var check = Check("""{"client_name":" Acme bot ","grant_types":["client_credentials"],"client_uri":"https://acme.example"}""");

        Assert.True(check.IsValid);
        Assert.Equal(new ClientRegistrationMetadata("Acme bot", "https://acme.example", "client_secret_basic"), check.Metadata);
    }

    [Fact]
    public void FR474_client_secret_post_is_accepted()
    {
        var check = Check("""{"client_name":"Acme","grant_types":["client_credentials"],"token_endpoint_auth_method":"client_secret_post"}""");

        Assert.Equal("client_secret_post", check.Metadata?.TokenEndpointAuthMethod);
    }

    [Fact]
    public void FR474_redirect_uris_give_invalid_client_metadata()
    {
        var check = Check("""{"client_name":"Acme","grant_types":["client_credentials"],"redirect_uris":["https://acme.example/cb"]}""");

        Assert.False(check.IsValid);
        Assert.Contains("redirect_uris", check.Problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"client_name":"Acme","grant_types":["client_credentials"],"response_types":["code"]}""", "response_types")]
    [InlineData("""{"client_name":"Acme","grant_types":["authorization_code"]}""", "grant_types")]
    [InlineData("""{"client_name":"Acme","grant_types":["client_credentials","refresh_token"]}""", "grant_types")]
    [InlineData("""{"client_name":"Acme"}""", "grant_types")]
    [InlineData("""{"grant_types":["client_credentials"]}""", "client_name")]
    [InlineData("""{"client_name":"  ","grant_types":["client_credentials"]}""", "client_name")]
    [InlineData("""{"client_name":"Acme","grant_types":["client_credentials"],"token_endpoint_auth_method":"private_key_jwt"}""", "token_endpoint_auth_method")]
    [InlineData("""{"client_name":"Acme","grant_types":["client_credentials"],"client_uri":"acme.example"}""", "client_uri")]
    [InlineData("""{"client_name":"Acme","grant_types":["client_credentials"],"scope":"pack:coach"}""", "scope")]
    [InlineData("""["client_credentials"]""", "JSON object")]
    public void FR474_other_metadata_gives_invalid_client_metadata_naming_it(string json, string named)
    {
        var check = Check(json);

        Assert.False(check.IsValid);
        Assert.Null(check.Metadata);
        Assert.Contains(named, check.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void FR474_an_unparsed_body_is_refused()
    {
        Assert.False(ClientRegistrationRules.Check(default).IsValid);
    }

    [Fact]
    public void FR474_every_problem_is_named_at_once()
    {
        var check = Check("""{"redirect_uris":[],"grant_types":["implicit"]}""");

        Assert.Contains("redirect_uris", check.Problem, StringComparison.Ordinal);
        Assert.Contains("client_name", check.Problem, StringComparison.Ordinal);
        Assert.Contains("grant_types", check.Problem, StringComparison.Ordinal);
    }
}
