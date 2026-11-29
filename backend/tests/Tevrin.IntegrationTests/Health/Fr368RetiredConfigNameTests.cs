using System.Net;
using Microsoft.Extensions.Logging;
using Tevrin.Infrastructure.Configuration;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Health;

/// <summary>FR-368 (§4.85, amends FR-325): an API configured only with the pre-0.8.0 connection string name doesn't start
/// (its entry point returns 1 before the host runs) and logs one error naming <c>ConnectionStrings__Tevrin</c>. With both
/// names set it starts with the Tevrin value.</summary>
[Collection(ApiTestGroup.Name)]
public class Fr368RetiredConfigNameTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static bool IsRefusal(CapturedLog e) =>
        e.Level == LogLevel.Error && e.Category == "Tevrin.Api.Configuration" && e.Message.Contains("won't start", StringComparison.Ordinal);

    private static bool IsIgnoredWarning(CapturedLog e) =>
        e.Level == LogLevel.Warning
        && e.State.Any(kv => kv.Key == "OldName" && Equals(kv.Value, LegacyConfigNames.ConnectionString.OldKey));

    [Fact]
    public async Task FR368_Only_ConnectionStrings_Aide_set_the_API_does_not_start_and_logs_the_Tevrin_name()
    {
        var name = LegacyConfigNames.ConnectionString;
        // The log sink is shared by the "Api" collection, so count only the entries this test adds.
        var before = factory.Logs.Entries.Count(IsRefusal);
        await using var legacy = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting(name.NewKey, string.Empty); // unset the factory's new name
            b.UseSetting(name.OldKey, factory.ConnectionString);
        });

        // The host is built but never started, so no request can be served.
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            using var client = legacy.CreateClient();
            using var response = await client.GetAsync(new Uri("/api/health/ready", UriKind.Relative), Ct);
        });

        var refusal = Assert.Single(factory.Logs.Entries.Where(IsRefusal).Skip(before));
        Assert.Contains("ConnectionStrings__Tevrin", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("ConnectionStrings__Aide", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(factory.ConnectionString, refusal.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR368_Both_names_set_the_API_starts_with_the_Tevrin_value_and_warns_once()
    {
        var name = LegacyConfigNames.ConnectionString;
        var before = factory.Logs.Entries.Count(IsIgnoredWarning);
        await using var both = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting(name.NewKey, factory.ConnectionString);
            b.UseSetting(name.OldKey, "Host=unreachable.invalid;Database=old");
        });
        using var client = both.CreateClient();

        var response = await client.GetAsync(new Uri("/api/health/ready", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // connected with the Tevrin value
        var warning = Assert.Single(factory.Logs.Entries.Where(IsIgnoredWarning).Skip(before));
        Assert.Equal("Tevrin.Api.Configuration", warning.Category);
        Assert.DoesNotContain("unreachable.invalid", warning.AllText, StringComparison.Ordinal);
    }
}
