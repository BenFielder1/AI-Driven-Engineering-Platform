using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.UnitTests.Auth;

/// <summary>FR-471, D-1.0.0-17: the OpenIddict entities are in the one <see cref="TevrinDbContext"/> model (so the
/// <c>api</c> and <c>auth</c> hosts see the same model), with <see cref="Guid"/> keys, <c>openiddict_*</c> tables and
/// snake_case columns. Built without a database.</summary>
public partial class OpenIddictModelTests
{
    private static TevrinDbContext Context() => new(new DbContextOptionsBuilder<TevrinDbContext>()
        .UseNpgsql("Host=model-only;Database=tevrin", o => o.MigrationsHistoryTable(DependencyInjection.MigrationsHistoryTable))
        .UseSnakeCaseNamingConvention()
        .Options);

    [Fact]
    public void FR471_openiddict_tables_have_guid_keys_and_snake_case_columns()
    {
        using var db = Context();
        var entities = db.Model.GetEntityTypes().Where(e => e.GetTableName()?.StartsWith("openiddict_", StringComparison.Ordinal) == true).ToList();

        Assert.Equal(
            [OpenIddictModel.ApplicationsTable, OpenIddictModel.AuthorizationsTable, OpenIddictModel.ScopesTable, OpenIddictModel.TokensTable],
            entities.Select(e => e.GetTableName()!).Order(StringComparer.Ordinal));
        Assert.All(entities, e => Assert.Equal(typeof(Guid), Assert.Single(e.FindPrimaryKey()!.Properties).ClrType));
        Assert.All(entities.SelectMany(e => e.GetProperties()), p => Assert.Matches(SnakeCase(), p.GetColumnName()));
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex SnakeCase();
}
