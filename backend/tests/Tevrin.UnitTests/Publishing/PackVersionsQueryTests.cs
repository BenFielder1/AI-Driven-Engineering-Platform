using Microsoft.EntityFrameworkCore;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Packs;

namespace Tevrin.UnitTests.Publishing;

/// <summary>
/// FR-479, FR-481 (1.0.0, M101): the versions query translates to SQL (checked without a database). Filtering the
/// constructor-projected rows (<c>.FirstAsync(v =&gt; v.Id == id)</c>) can't be translated, which was the publish 500.
/// </summary>
public class PackVersionsQueryTests
{
    private static TevrinDbContext ModelOnly() => new(new DbContextOptionsBuilder<TevrinDbContext>()
        .UseNpgsql("Host=model-only;Database=tevrin", o => o.MigrationsHistoryTable(DependencyInjection.MigrationsHistoryTable))
        .UseSnakeCaseNamingConvention()
        .Options);

    [Fact]
    public void FR479_the_versions_query_and_one_version_translate_to_SQL()
    {
        using var db = ModelOnly();

        var all = PackPublisher.VersionsQuery(db, Guid.NewGuid()).ToQueryString();
        var one = PackPublisher.VersionsQuery(db, Guid.NewGuid(), Guid.NewGuid()).Take(1).ToQueryString();

        Assert.Contains("LEFT JOIN", all, StringComparison.Ordinal);
        Assert.Contains("p.id = @versionId", one, StringComparison.Ordinal);
    }

    [Fact]
    public void FR479_filtering_the_projected_versions_cant_be_translated()
    {
        using var db = ModelOnly();
        var id = Guid.NewGuid();

        Assert.Throws<InvalidOperationException>(() => PackPublisher.VersionsQuery(db, Guid.NewGuid()).Where(v => v.Id == id).ToQueryString());
    }
}
