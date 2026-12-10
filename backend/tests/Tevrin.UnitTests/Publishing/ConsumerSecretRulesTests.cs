using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Platform.Domain.Access;

namespace Tevrin.UnitTests.Publishing;

/// <summary>
/// FR-523, FR-524, §4.122 (1.0.0, M102): which value a run uses for a secret (one test per row of the table, the subset rule
/// and the worked example), the state an app's owner sees, and the rules of giving a value.
/// </summary>
public sealed class ConsumerSecretRulesTests
{
    private static readonly string[] Api = ["api.acme.test"];

    private static readonly string[] ApiAndHooks = ["api.acme.test", "hooks.acme.test"];

    private static ConsumerSecretFacts Confirmed(params string[] hosts) => new(hosts);

    private static SecretValueSource Resolve(SecretRunContext context, UserPackSecretProvider provider, ConsumerSecretFacts? consumer, IReadOnlyCollection<string> hosts) =>
        ConsumerSecretRules.Resolve(context, provider, consumer, hosts);

    [Theory]
    [InlineData(UserPackSecretProvider.Publisher)]
    [InlineData(UserPackSecretProvider.Either)]
    [InlineData(UserPackSecretProvider.Consumer)]
    public void FR524_S4_122_row_1_the_publishers_engine_project_always_uses_the_publishers_value(UserPackSecretProvider provider)
    {
        Assert.Equal(SecretValueSource.Publisher, Resolve(SecretRunContext.PublisherProject, provider, null, Api));
        Assert.Equal(SecretValueSource.Publisher, Resolve(SecretRunContext.PublisherProject, provider, Confirmed("api.acme.test"), Api));
    }

    [Fact]
    public void FR524_S4_122_row_2_an_app_workspace_uses_the_publishers_value_for_a_publisher_secret() =>
        Assert.Equal(SecretValueSource.Publisher, Resolve(SecretRunContext.AppWorkspace, UserPackSecretProvider.Publisher, Confirmed("api.acme.test"), Api));

    [Fact]
    public void FR524_S4_122_row_3_either_set_and_confirmed_uses_the_consumers_value() =>
        Assert.Equal(SecretValueSource.Consumer, Resolve(SecretRunContext.AppWorkspace, UserPackSecretProvider.Either, Confirmed("api.acme.test"), Api));

    [Fact]
    public void FR524_S4_122_row_4_either_not_set_uses_the_publishers_value() =>
        Assert.Equal(SecretValueSource.Publisher, Resolve(SecretRunContext.AppWorkspace, UserPackSecretProvider.Either, null, Api));

    [Fact]
    public void FR524_S4_122_row_5_either_set_but_not_confirmed_for_a_host_is_refused_never_the_publishers() =>
        Assert.Equal(SecretValueSource.Refused, Resolve(SecretRunContext.AppWorkspace, UserPackSecretProvider.Either, Confirmed("api.acme.test"), ApiAndHooks));

    [Fact]
    public void FR524_S4_122_row_6_consumer_set_and_confirmed_uses_the_consumers_value() =>
        Assert.Equal(SecretValueSource.Consumer, Resolve(SecretRunContext.AppWorkspace, UserPackSecretProvider.Consumer, Confirmed("api.acme.test"), Api));

    [Fact]
    public void FR524_S4_122_row_7_consumer_not_set_or_not_confirmed_is_refused()
    {
        Assert.Equal(SecretValueSource.Refused, Resolve(SecretRunContext.AppWorkspace, UserPackSecretProvider.Consumer, null, Api));
        Assert.Equal(SecretValueSource.Refused, Resolve(SecretRunContext.AppWorkspace, UserPackSecretProvider.Consumer, Confirmed("api.acme.test"), ApiAndHooks));
    }

    [Theory]
    [InlineData(new[] { "api.acme.test", "hooks.acme.test" }, new[] { "api.acme.test" }, true)]
    [InlineData(new[] { "API.Acme.Test." }, new[] { "api.acme.test" }, true)]
    [InlineData(new[] { "api.acme.test" }, new string[0], true)]
    [InlineData(new string[0], new[] { "api.acme.test" }, false)]
    [InlineData(new[] { "api.acme.test" }, new[] { "hooks.acme.test" }, false)]
    public void FR524_S4_122_a_value_is_confirmed_when_the_versions_hosts_are_a_subset_of_the_confirmed_ones(string[] confirmed, string[] versionHosts, bool expected) =>
        Assert.Equal(expected, ConsumerSecretRules.IsConfirmed(confirmed, versionHosts));

    [Fact]
    public void FR524_S4_122_worked_example_c1_uses_its_CRM_TOKEN_and_the_publishers_GEO_KEY_and_c2_is_refused_naming_CRM_TOKEN()
    {
        string[] geo = ["geo.example"];
        var c1 = new[]
        {
            new SecretUseFacts("CRM_TOKEN", UserPackSecretProvider.Consumer, Confirmed("api.acme.test"), Api),
            new SecretUseFacts("GEO_KEY", UserPackSecretProvider.Either, null, geo),
        };
        var c2 = new[]
        {
            new SecretUseFacts("CRM_TOKEN", UserPackSecretProvider.Consumer, null, Api),
            new SecretUseFacts("GEO_KEY", UserPackSecretProvider.Either, null, geo),
        };

        Assert.Equal(SecretValueSource.Consumer, Resolve(SecretRunContext.AppWorkspace, c1[0].ProvidedBy, c1[0].Consumer, c1[0].Hosts));
        Assert.Equal(SecretValueSource.Publisher, Resolve(SecretRunContext.AppWorkspace, c1[1].ProvidedBy, c1[1].Consumer, c1[1].Hosts));
        Assert.Empty(ConsumerSecretRules.Required(SecretRunContext.AppWorkspace, c1));
        Assert.Equal(["CRM_TOKEN"], ConsumerSecretRules.Required(SecretRunContext.AppWorkspace, c2));
        Assert.Empty(ConsumerSecretRules.Required(SecretRunContext.PublisherProject, c2));

        // 1.1.0 also sends CRM_TOKEN to hooks.acme.test: c1 is refused there until it confirms that host; 1.0.0 still starts.
        var onNext = new[] { c1[0] with { Hosts = ApiAndHooks }, c1[1] };
        Assert.Equal(["CRM_TOKEN"], ConsumerSecretRules.Required(SecretRunContext.AppWorkspace, onNext));
        Assert.Empty(ConsumerSecretRules.Required(SecretRunContext.AppWorkspace, c1));
    }

    [Fact]
    public void FR523_the_owner_sees_not_set_set_or_needs_confirming()
    {
        Assert.Equal(ConsumerSecretState.NotSet, ConsumerSecretRules.State(null, Api));
        Assert.Equal(ConsumerSecretState.Set, ConsumerSecretRules.State(Confirmed("api.acme.test"), Api));
        Assert.Equal(ConsumerSecretState.NeedsConfirming, ConsumerSecretRules.State(Confirmed("api.acme.test"), ApiAndHooks));
    }

    [Fact]
    public void FR523_a_publisher_secret_takes_no_app_value()
    {
        Assert.Equal(ErrorCodes.Validation, ConsumerSecretRules.CheckProvider("BASE", UserPackSecretProvider.Publisher)!.Code);
        Assert.Null(ConsumerSecretRules.CheckProvider("CRM_TOKEN", UserPackSecretProvider.Either));
        Assert.Null(ConsumerSecretRules.CheckProvider("CRM_TOKEN", UserPackSecretProvider.Consumer));
    }

    [Fact]
    public void FR523_giving_a_value_confirms_exactly_the_hosts_listed_now()
    {
        var set = ConsumerSecretRules.CheckSet("tok-1234", hasStoredValue: false, ["Hooks.Acme.Test.", "api.acme.test"], ApiAndHooks);
        Assert.Equal(ApiAndHooks, set.Value);

        var fewer = ConsumerSecretRules.CheckSet("tok-1234", false, ["api.acme.test"], ApiAndHooks);
        Assert.Equal((ErrorCodes.Validation, ConsumerSecretRules.HostsField), (fewer.Error!.Code, fewer.Error.Field));
        var more = ConsumerSecretRules.CheckSet("tok-1234", false, ["api.acme.test", "evil.test"], Api);
        Assert.Equal(ConsumerSecretRules.HostsField, more.Error!.Field);
        Assert.True(ConsumerSecretRules.CheckSet("tok-1234", false, null, []).IsSuccess);
    }

    [Fact]
    public void FR523_confirming_without_a_value_needs_a_stored_one()
    {
        Assert.True(ConsumerSecretRules.CheckSet(null, hasStoredValue: true, ["api.acme.test"], Api).IsSuccess);
        Assert.Equal(ConsumerSecretRules.ValueField, ConsumerSecretRules.CheckSet(null, hasStoredValue: false, ["api.acme.test"], Api).Error!.Field);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("line\nbreak")]
    [InlineData("café-latte-1")]
    public void FR523_a_value_is_printable_ascii(string value) =>
        Assert.Equal(ConsumerSecretRules.ValueField, ConsumerSecretRules.CheckSet(value, false, ["api.acme.test"], Api).Error!.Field);

    [Fact]
    public void FR523_a_value_is_8_to_4000_characters_so_its_last_4_shown_are_never_the_whole_value()
    {
        Assert.True(ConsumerSecretRules.CheckSet(new string('a', ConsumerSecretRules.MinValueLength), false, [], []).IsSuccess);
        var tooShort = ConsumerSecretRules.CheckSet(new string('a', ConsumerSecretRules.MinValueLength - 1), false, [], []);
        Assert.Equal((ErrorCodes.Validation, ConsumerSecretRules.ValueField), (tooShort.Error!.Code, tooShort.Error.Field));
        Assert.Contains("at least 8", tooShort.Error.Message, StringComparison.Ordinal);
        Assert.Equal(ConsumerSecretRules.ValueField, ConsumerSecretRules.CheckSet("abcd", false, [], []).Error!.Field);
        Assert.True(ConsumerSecretRules.CheckSet(new string('a', ConsumerSecretRules.MaxValueLength), false, [], []).IsSuccess);
        Assert.True(ConsumerSecretRules.CheckSet(new string('a', ConsumerSecretRules.MaxValueLength + 1), false, [], []).IsFailure);
        Assert.Equal("cdef", ConsumerSecretRules.Last4("sk-live-0123456789abcdef"));
        Assert.Equal("5678", ConsumerSecretRules.Last4("12345678"));
    }
}
