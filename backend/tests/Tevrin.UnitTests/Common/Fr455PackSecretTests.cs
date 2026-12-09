using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Auth;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Security;

namespace Tevrin.UnitTests.Common;

/// <summary>
/// FR-455, FR-457 (1.0.0 M91): pack secret values round-trip through Data Protection under their own purpose (no other
/// purpose reads them, and the ciphertext holds no plaintext); only the last 4 characters are kept to show; the tool test
/// is limited to 10 a minute per user by default; the codes are in the error table.
/// </summary>
public sealed class Fr455PackSecretTests
{
    private static ISecretProtectors Protectors()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [DataProtectionSetup.KeysPathKey] = Path.Combine(Path.GetTempPath(), "tevrin-unit-keys") })
            .Build();
        var services = new ServiceCollection();
        services.AddTevrinDataProtection(configuration);
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        return services.BuildServiceProvider().GetRequiredService<ISecretProtectors>();
    }

    [Fact]
    public void FR455_a_pack_secret_value_round_trips_under_its_own_purpose_and_no_other_purpose_reads_it()
    {
        const string value = "sk-live-0123456789abcdef";
        var protectors = Protectors();

        var cipher = protectors.ForPurpose(SecretPurposes.PackSecret).Protect(value);

        Assert.DoesNotContain(value, cipher, StringComparison.Ordinal);
        Assert.True(protectors.ForPurpose(SecretPurposes.PackSecret).TryUnprotect(cipher, out var plain));
        Assert.Equal(value, plain);
        Assert.False(protectors.ForPurpose(SecretPurposes.LlmApiKey).TryUnprotect(cipher, out _));
        Assert.False(protectors.ForPurpose(SecretPurposes.GitHostUserToken).TryUnprotect(cipher, out _));
    }

    [Fact]
    public void FR455_the_pack_secret_purpose_is_distinct_from_every_other_purpose()
    {
        var others = typeof(SecretPurposes).GetFields()
            .Where(f => f.IsLiteral && f.Name != nameof(SecretPurposes.PackSecret))
            .Select(f => (string)f.GetRawConstantValue()!);

        Assert.DoesNotContain(SecretPurposes.PackSecret, others);
    }

    [Fact]
    public void FR523_an_apps_secret_value_has_its_own_purpose_and_the_publishers_protector_cant_read_it()
    {
        const string value = "consumer-0123456789";
        var protectors = Protectors();
        var cipher = protectors.ForPurpose(SecretPurposes.AppPackSecret).Protect(value);

        Assert.True(protectors.ForPurpose(SecretPurposes.AppPackSecret).TryUnprotect(cipher, out var plain));
        Assert.Equal(value, plain);
        Assert.False(protectors.ForPurpose(SecretPurposes.PackSecret).TryUnprotect(cipher, out _));
        Assert.False(protectors.ForPurpose(SecretPurposes.AppPackSecret).TryUnprotect(protectors.ForPurpose(SecretPurposes.PackSecret).Protect(value), out _));
        Assert.Single(typeof(SecretPurposes).GetFields(), f => f.IsLiteral && (string)f.GetRawConstantValue()! == SecretPurposes.AppPackSecret);
    }

    [Fact]
    public void FR455_only_the_last_4_characters_of_a_value_are_kept_to_show() =>
        Assert.Equal("cdef", LlmCredential.Last4Of("sk-live-0123456789abcdef"));

    [Fact]
    public void FR457_the_tool_test_is_limited_to_10_a_minute_per_user_by_default()
    {
        Assert.Equal(10, new TevrinAuthOptions.RateLimitSettings().ToolTestPerMinute);
        Assert.Equal("pack-tool-test", AuthConstants.ToolTestRateLimit);
        Assert.Equal(10, AuthSetup.PerMinute(10).PermitLimit);
        Assert.Equal(TimeSpan.FromMinutes(1), AuthSetup.PerMinute(10).Window);
        Assert.Equal(0, AuthSetup.PerMinute(10).QueueLimit);
    }

    [Fact]
    public void FR456_FR457_TOOL_CALL_BLOCKED_is_400_and_TOOL_RESPONSE_TOO_LARGE_is_a_tool_result_without_a_status()
    {
        Assert.Equal(400, ErrorCodes.StatusCodeFor(ErrorCodes.ToolCallBlocked));
        Assert.Null(ErrorCodes.StatusCodeFor(ErrorCodes.ToolResponseTooLarge));
        Assert.Equal(429, ErrorCodes.StatusCodeFor(ErrorCodes.RateLimited));
    }
}
