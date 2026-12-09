using Tevrin.ConsumerApi.Configuration;

namespace Tevrin.UnitTests.Consumer;

/// <summary>FR-489, FR-496 (1.0.0, M103): the consumer API's token settings, its start-up refusal, the key-set
/// backchannel and the contract's token URL.</summary>
public class ConsumerConfigurationRulesTests
{
    private static ConsumerAuthOptions Production() => new()
    {
        Issuer = "https://auth.tevrin.dev/",
        ConsumerAudience = "https://api.tevrin.dev/",
    };

    [Fact]
    public void FR489_production_settings_with_https_issuer_and_audience_start()
    {
        Assert.Empty(ConsumerConfigurationRules.Check(Production(), "Production"));

        var settings = ConsumerConfigurationRules.Settings(Production(), "Production")!;
        Assert.Equal(new Uri("https://auth.tevrin.dev/"), settings.Issuer);
        Assert.Equal("https://api.tevrin.dev/", settings.Audience);
        Assert.Equal(new Uri("https://auth.tevrin.dev/.well-known/openid-configuration"), settings.MetadataAddress);
    }

    [Fact]
    public void FR489_production_refuses_to_start_without_the_issuer_and_the_audience_one_line_each()
    {
        var problems = ConsumerConfigurationRules.Check(new ConsumerAuthOptions(), "Production");

        Assert.Equal([ConsumerConfigurationRules.IssuerKey, ConsumerConfigurationRules.ConsumerAudienceKey], problems.Select(p => p.Key));
        Assert.All(problems, p => Assert.StartsWith($"The consumer API won't start: {p.Key} ", p.LogLine, StringComparison.Ordinal));
        Assert.Null(ConsumerConfigurationRules.Settings(new ConsumerAuthOptions(), "Production"));
    }

    [Theory]
    [InlineData("http://auth.tevrin.dev/")]
    [InlineData("auth.tevrin.dev")]
    [InlineData("ftp://auth.tevrin.dev/")]
    [InlineData("https://auth.tevrin.dev/?x=1")]
    public void FR489_production_refuses_an_issuer_that_isnt_an_https_url(string issuer)
    {
        var options = Production();
        options.Issuer = issuer;

        Assert.Equal(ConsumerConfigurationRules.IssuerKey, Assert.Single(ConsumerConfigurationRules.Check(options, "Production")).Key);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void FR489_development_and_testing_accept_http(string environment)
    {
        var options = new ConsumerAuthOptions { Issuer = "http://localhost:5081/", ConsumerAudience = "http://localhost:5082/" };

        Assert.Empty(ConsumerConfigurationRules.Check(options, environment));
    }

    [Fact]
    public void FR489_http_on_loopback_outside_development_is_opt_in()
    {
        var options = new ConsumerAuthOptions { Issuer = "http://localhost:5081/", ConsumerAudience = "http://localhost:5082/" };

        Assert.Equal(2, ConsumerConfigurationRules.Check(options, "Production").Count);
        options.AllowLoopbackHttp = true;
        Assert.Empty(ConsumerConfigurationRules.Check(options, "Production"));
    }

    [Fact]
    public void FR489_an_http_metadata_address_on_the_private_network_is_opt_in()
    {
        var options = Production();
        options.MetadataAddress = "http://auth.railway.internal:8080/.well-known/openid-configuration";

        Assert.Equal(ConsumerConfigurationRules.MetadataAddressKey, Assert.Single(ConsumerConfigurationRules.Check(options, "Production")).Key);
        options.AllowHttpMetadata = true;
        Assert.Equal(new Uri(options.MetadataAddress), ConsumerConfigurationRules.Settings(options, "Production")!.MetadataAddress);
    }

    [Fact]
    public void FR489_the_key_set_request_goes_to_the_metadata_origin_when_it_differs_from_the_issuer()
    {
        var settings = new ConsumerTokenSettings(
            new Uri("https://auth.tevrin.dev/"), "https://api.tevrin.dev/", new Uri("http://auth.railway.internal:8080/.well-known/openid-configuration"));

        Assert.Equal(
            new Uri("http://auth.railway.internal:8080/.well-known/jwks"),
            ConsumerConfigurationRules.Backchannel(new Uri("https://auth.tevrin.dev/.well-known/jwks"), settings));
        Assert.Equal(
            new Uri("https://other.example/jwks"),
            ConsumerConfigurationRules.Backchannel(new Uri("https://other.example/jwks"), settings));
    }

    [Fact]
    public void FR489_the_key_set_request_is_unchanged_when_the_metadata_is_the_issuers()
    {
        var settings = ConsumerConfigurationRules.Settings(Production(), "Production")!;
        var jwks = new Uri("https://auth.tevrin.dev/.well-known/jwks");

        Assert.Equal(jwks, ConsumerConfigurationRules.Backchannel(jwks, settings));
    }

    [Theory]
    [InlineData("https://auth.tevrin.dev/", "https://auth.tevrin.dev/connect/token")]
    [InlineData("https://auth.tevrin.dev", "https://auth.tevrin.dev/connect/token")]
    [InlineData("http://localhost:5081/", "http://localhost:5081/connect/token")]
    public void FR496_the_token_url_is_the_issuer_plus_connect_token(string issuer, string token) =>
        Assert.Equal(new Uri(token), ConsumerConfigurationRules.TokenUri(new Uri(issuer)));
}
