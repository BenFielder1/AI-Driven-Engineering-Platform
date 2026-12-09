using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.Engine.Tests.Agents;

/// <summary>FR-497, §4.115 and FR-524 (1.0.0, M103): an agent's model preference under an app's binding, and the secret
/// source recorded on each call.</summary>
public sealed class AppRunLlmAndSecretSourceTests
{
    [Fact]
    public void FR497_S4_115_an_agent_model_applies_only_when_the_bindings_provider_offers_it()
    {
        var resolved = new ResolvedLlm(LlmProvider.Anthropic, "claude-sonnet", "key", null) { OfferedModels = ["claude-sonnet", "claude-opus"] };

        Assert.Equal("claude-opus", resolved.ModelFor("claude-opus"));
        Assert.Equal("claude-sonnet", resolved.ModelFor("gpt-5"));
        Assert.Equal("claude-sonnet", resolved.ModelFor(null));
    }

    [Fact]
    public void FR497_outside_an_app_workspace_any_agent_model_applies() =>
        Assert.Equal("gpt-5", new ResolvedLlm(LlmProvider.Anthropic, "claude-sonnet", "key", null).ModelFor("gpt-5"));

    [Fact]
    public void FR524_each_call_records_whose_value_it_sent_never_the_value()
    {
        var values = new Dictionary<string, PackSecretValue>(StringComparer.Ordinal)
        {
            ["MINE"] = new("s3cret-publisher", ["api.acme.test"]),
            ["YOURS"] = new("s3cret-consumer", ["api.acme.test"]) { Source = PackSecretValue.ConsumerSource },
        };

        var sources = PackSecretSources.Of(["YOURS", "MINE", "UNSET"], values);

        Assert.Equal(new Dictionary<string, string> { ["MINE"] = "publisher", ["YOURS"] = "consumer" }, sources);
        Assert.DoesNotContain(sources!.Values, v => v.Contains("s3cret", StringComparison.Ordinal));
        Assert.Null(PackSecretSources.Of([], values));
    }

    [Fact]
    public void FR497_FR157_a_bound_provider_turned_off_is_not_configured_and_says_why()
    {
        var resolved = new ResolvedLlm(LlmProvider.Fake, "fake-model", null) { Disabled = true };

        Assert.False(resolved.IsConfigured);
        Assert.Contains("turned off", resolved.NotConfiguredMessage, StringComparison.Ordinal);
        Assert.True((resolved with { Disabled = false }).IsConfigured);
        Assert.StartsWith("No API key", new ResolvedLlm(LlmProvider.Anthropic, "m", null).NotConfiguredMessage, StringComparison.Ordinal);
    }
}
