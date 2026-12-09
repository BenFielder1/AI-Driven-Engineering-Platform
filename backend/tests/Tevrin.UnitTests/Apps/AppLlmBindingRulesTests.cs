using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Platform.Domain.Apps;

namespace Tevrin.UnitTests.Apps;

/// <summary>FR-497, §4.115 (1.0.0, M103): an app's LLM binding: when it can run the app's runs, and what its owner may set.</summary>
public sealed class AppLlmBindingRulesTests
{
    private static readonly Guid Owner = Guid.CreateVersion7();

    private static readonly Guid Someone = Guid.CreateVersion7();

    private static readonly AppLlmConnection OwnersAnthropic = new(Guid.CreateVersion7(), Owner, LlmProvider.Anthropic);

    [Fact]
    public void FR497_S4_115_no_binding_refuses_the_start_with_provider_not_configured() =>
        Assert.Equal(ErrorCodes.ProviderNotConfigured, AppLlmBindingRules.CheckUsable(new AppLlmBinding(null, null, null), null, Owner)!.Code);

    [Fact]
    public void FR497_S4_115_a_keyed_provider_needs_the_owners_own_connection_for_that_provider()
    {
        var binding = new AppLlmBinding(LlmProvider.Anthropic, "claude-sonnet", OwnersAnthropic.Id);
        Assert.Null(AppLlmBindingRules.CheckUsable(binding, OwnersAnthropic, Owner));
        Assert.NotNull(AppLlmBindingRules.CheckUsable(binding, null, Owner));
        Assert.NotNull(AppLlmBindingRules.CheckUsable(binding, OwnersAnthropic with { UserId = Someone }, Owner));
        Assert.NotNull(AppLlmBindingRules.CheckUsable(binding, OwnersAnthropic with { Provider = LlmProvider.Openai }, Owner));
        Assert.NotNull(AppLlmBindingRules.CheckUsable(binding with { Model = " " }, OwnersAnthropic, Owner));
    }

    [Fact]
    public void FR497_S4_115_a_keyless_provider_needs_no_connection() =>
        Assert.Null(AppLlmBindingRules.CheckUsable(new AppLlmBinding(LlmProvider.Ollama, "llama3", null), null, Owner));

    [Fact]
    public void FR497_the_owner_binds_their_own_connection_for_the_provider()
    {
        var set = AppLlmBindingRules.CheckSet(LlmProvider.Anthropic, " claude-sonnet ", OwnersAnthropic.Id, OwnersAnthropic, Owner);
        Assert.Equal(new AppLlmBinding(LlmProvider.Anthropic, "claude-sonnet", OwnersAnthropic.Id), set.Value);
    }

    [Fact]
    public void FR497_someone_elses_connection_is_credential_not_owner()
    {
        var set = AppLlmBindingRules.CheckSet(LlmProvider.Anthropic, "claude-sonnet", OwnersAnthropic.Id, OwnersAnthropic with { UserId = Someone }, Owner);
        Assert.Equal(ErrorCodes.CredentialNotOwner, set.Error!.Code);
    }

    [Fact]
    public void FR497_a_missing_connection_is_not_found_and_another_providers_is_a_validation_error()
    {
        Assert.Equal(ErrorCodes.NotFound, AppLlmBindingRules.CheckSet(LlmProvider.Anthropic, "m", Guid.CreateVersion7(), null, Owner).Error!.Code);
        Assert.Equal(
            ("VALIDATION", "credentialId"),
            (AppLlmBindingRules.CheckSet(LlmProvider.Openai, "m", OwnersAnthropic.Id, OwnersAnthropic, Owner).Error!.Code,
                AppLlmBindingRules.CheckSet(LlmProvider.Openai, "m", OwnersAnthropic.Id, OwnersAnthropic, Owner).Error!.Field));
    }

    [Fact]
    public void FR497_provider_and_model_are_required_and_a_keyless_provider_takes_no_connection()
    {
        Assert.Equal("provider", AppLlmBindingRules.CheckSet(null, "m", null, null, Owner).Error!.Field);
        Assert.Equal("model", AppLlmBindingRules.CheckSet(LlmProvider.Ollama, null, null, null, Owner).Error!.Field);
        Assert.Equal("model", AppLlmBindingRules.CheckSet(LlmProvider.Ollama, new string('m', 201), null, null, Owner).Error!.Field);
        Assert.Equal("credentialId", AppLlmBindingRules.CheckSet(LlmProvider.Ollama, "llama3", OwnersAnthropic.Id, OwnersAnthropic, Owner).Error!.Field);
        Assert.Equal("credentialId", AppLlmBindingRules.CheckSet(LlmProvider.Anthropic, "m", null, null, Owner).Error!.Field);
    }
}
