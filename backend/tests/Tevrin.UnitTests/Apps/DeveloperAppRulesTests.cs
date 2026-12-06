using Tevrin.Domain.Apps;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;

namespace Tevrin.UnitTests.Apps;

/// <summary>FR-472, FR-473, FR-476 (1.0.0): the pure rules of developer apps.</summary>
public class DeveloperAppRulesTests
{
    [Fact]
    public void FR472_valid_fields_are_trimmed_and_blank_optionals_become_null()
    {
        var result = DeveloperAppRules.Validate("  Acme bot ", "   ", " https://acme.example/app ");

        Assert.True(result.IsSuccess);
        Assert.Equal(new DeveloperAppFields("Acme bot", null, "https://acme.example/app"), result.Value);
    }

    [Fact]
    public void FR472_every_invalid_field_is_reported_at_once()
    {
        var result = DeveloperAppRules.Validate(" ", new string('d', DeveloperAppRules.MaxDescriptionLength + 1), "ftp://acme.example");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.Validation, result.Error!.Code);
        Assert.Equal(3, result.Error.Details.Count);
        Assert.Contains(result.Error.Details, d => d.StartsWith("name: ", StringComparison.Ordinal));
        Assert.Contains(result.Error.Details, d => d.StartsWith("description: ", StringComparison.Ordinal));
        Assert.Contains(result.Error.Details, d => d.StartsWith("websiteUrl: ", StringComparison.Ordinal));
    }

    [Fact]
    public void FR472_a_name_longer_than_100_characters_is_refused()
    {
        Assert.True(DeveloperAppRules.Validate(new string('n', 100), null, null).IsSuccess);
        Assert.True(DeveloperAppRules.Validate(new string('n', 101), null, null).IsFailure);
    }

    [Theory]
    [InlineData("https://acme.example", true)]
    [InlineData("http://localhost:3000/x", true)]
    [InlineData("acme.example", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("ftp://acme.example", false)]
    [InlineData("", false)]
    public void FR472_the_website_is_an_absolute_http_or_https_url(string url, bool valid) =>
        Assert.Equal(valid, DeveloperAppRules.IsWebsiteUrl(url));

    [Fact]
    public void FR472_a_user_with_20_apps_gets_LIMIT_EXCEEDED_naming_apps()
    {
        Assert.Null(DeveloperAppRules.CheckAdd(19));

        var error = DeveloperAppRules.CheckAdd(20);

        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.LimitExceeded, error.Code);
        Assert.Equal(DeveloperAppRules.AppsLimit, error.Reason);
        Assert.Equal(409, ErrorCodes.StatusCodeFor(error.Code));
    }

    [Fact]
    public void FR472_a_name_in_use_is_CONFLICT_on_the_name_field()
    {
        var error = DeveloperAppRules.NameTaken();

        Assert.Equal(ErrorCodes.Conflict, error.Code);
        Assert.Equal("name", error.Field);
        Assert.Equal(409, ErrorCodes.StatusCodeFor(error.Code));
    }

    [Fact]
    public void FR472_client_ids_are_app_and_32_hex_characters()
    {
        var id = DeveloperAppRules.FormatClientId(Enumerable.Range(0, 16).Select(i => (byte)i).ToArray());

        Assert.Equal("app_000102030405060708090a0b0c0d0e0f", id);
        Assert.Throws<ArgumentException>(() => DeveloperAppRules.FormatClientId(new byte[15]));
    }

    [Fact]
    public void FR473_client_secrets_carry_the_tevrin_cs_prefix_and_43_base64url_characters()
    {
        var secret = DeveloperAppRules.FormatClientSecret(new byte[32]);

        Assert.Matches("^tevrin_cs_[A-Za-z0-9_-]{43}$", secret);
        Assert.Throws<ArgumentException>(() => DeveloperAppRules.FormatClientSecret(new byte[31]));
    }

    [Fact]
    public void FR473_a_leaked_client_secret_is_found_by_the_secret_scanner()
    {
        var secret = DeveloperAppRules.FormatClientSecret(new byte[32]);

        Assert.NotEmpty(Tevrin.Domain.Execution.SecretScanner.Scan($"token = \"{secret}\"", "leaked.txt"));
    }

    [Theory]
    [InlineData(DeveloperAppStatus.Disabled, true)]
    [InlineData(DeveloperAppStatus.Active, false)]
    [InlineData(null, false)]
    public void FR473_a_disabled_app_is_refused_at_the_token_endpoint(DeveloperAppStatus? status, bool refused) =>
        Assert.Equal(refused, DeveloperAppRules.IsRefusedAtTokenEndpoint(status));

    [Fact]
    public void FR476_last_use_is_written_at_most_every_five_minutes()
    {
        var now = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

        Assert.True(DeveloperAppRules.ShouldRecordUse(null, now));
        Assert.False(DeveloperAppRules.ShouldRecordUse(now.AddMinutes(-4), now));
        Assert.True(DeveloperAppRules.ShouldRecordUse(now.AddMinutes(-5), now));
    }
}
