using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Internal;
using Npgsql;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Migrations;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.IntegrationTests.Persistence;

/// <summary>
/// FR-577, SPEC §4.128: the 1.1.0 baseline migration, one test per row of §4.128's table, each on its own database.
/// A 1.0.0 database is built here with the baseline plus the history rows a real one carries; FR-578's CI job
/// (scripts/ci/check-migration-baseline.sh) proves the baseline's schema and rows equal the 1.0.0 migrations'.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class BaselineMigrationTests(TevrinApiFactory factory)
{
    /// <summary>Ids of deleted migrations as a 1.0.0 database holds them: they stay and are ignored (§4.128).</summary>
    private static readonly string[] Deleted100History =
    [
        "20261007140834_InitialCreate",
        "20261007151445_CoreSchema",
        "20261201222411_M78OutcomeBranches",
        "20261203153702_M86EngineProjects",
        "20261212103041_M108AuthDataProtectionKeys",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void FR577_the_baseline_reuses_the_id_of_the_last_1_0_0_migration()
    {
        Assert.Equal("20261212115240_M109SignInTickets", Baseline.MigrationId);
        Assert.Equal(Baseline.MigrationId, typeof(Baseline).GetCustomAttribute<MigrationAttribute>()?.Id);
    }

    [Fact]
    public async Task FR577_an_empty_database_gets_the_full_schema_and_one_history_row()
    {
        var connectionString = await factory.CreateEmptyDatabaseAsync(Ct);
        await using var db = NewContext(connectionString);

        await db.Database.MigrateAsync(Ct);

        // The baseline is the first history row, followed by exactly the migrations 1.1.0 adds after it, in order.
        var expected = db.Database.GetMigrations().ToList();
        Assert.Equal(Baseline.MigrationId, expected[0]);
        Assert.Equal(expected, await HistoryAsync(connectionString));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
        Assert.Equal(1L, await ScalarAsync(connectionString, "SELECT count(*) FROM pg_extension WHERE extname = 'citext'"));
        // The hand-written statements of the old migrations (§4.128): the official packs, the expression index, the
        // deferred foreign key and the column defaults the model doesn't hold.
        Assert.Equal(5L, await ScalarAsync(connectionString, "SELECT count(*) FROM packs WHERE kind = 'official'"));
        Assert.Equal(1L, await ScalarAsync(connectionString,
            "SELECT count(*) FROM pg_indexes WHERE indexname = 'ux_outcome_scores_run_metric_branch_current' AND indexdef LIKE '%COALESCE(branch%'"));
        Assert.Equal(1L, await ScalarAsync(connectionString,
            "SELECT count(*) FROM pg_constraint WHERE conname = 'fk_projects_release_versions_current_release_version_id' AND condeferrable AND condeferred"));
        Assert.Equal(2L, await ScalarAsync(connectionString,
            """
            SELECT count(*) FROM information_schema.columns
            WHERE (table_name, column_name, column_default) IN
                (('deployment_env_vars', 'public', 'false'), ('developer_apps', 'run_starts_that_day', '0'))
            """));
    }

    [Fact]
    public async Task FR577_a_database_on_1_0_0_is_not_changed()
    {
        var connectionString = await Database1_0_0Async();
        var schemaBefore = await SchemaFingerprintAsync(connectionString);
        var historyBefore = await HistoryAsync(connectionString);
        await using var db = NewContext(connectionString);

        // The baseline counts as applied: migrating up to it changes nothing (later 1.1.0 migrations are the next test's).
        Assert.DoesNotContain(Baseline.MigrationId, await db.Database.GetPendingMigrationsAsync(Ct));
        await db.GetService<IMigrator>().MigrateAsync(Baseline.MigrationId, Ct);

        Assert.Equal(historyBefore, await HistoryAsync(connectionString));
        Assert.Equal(schemaBefore, await SchemaFingerprintAsync(connectionString));
        Assert.Equal(1L, await ScalarAsync(connectionString, "SELECT count(*) FROM packs WHERE title = 'Kept from 1.0.0'"));
    }

    [Fact]
    public async Task FR577_a_database_older_than_1_0_0_fails_before_any_change_with_the_upgrade_message()
    {
        // A 0.9.0 database, cut down: its history ends at M78OutcomeBranches and it has Tevrin tables.
        var connectionString = await factory.CreateEmptyDatabaseAsync(Ct);
        await ExecuteAsync(connectionString,
            $"""
            CREATE TABLE {DependencyInjection.MigrationsHistoryTable} (
                migration_id character varying(150) NOT NULL PRIMARY KEY, product_version character varying(32) NOT NULL);
            INSERT INTO {DependencyInjection.MigrationsHistoryTable} VALUES
                ('20261007140834_InitialCreate', '10.0.0'), ('20261201222411_M78OutcomeBranches', '10.0.0');
            CREATE TABLE projects (id uuid PRIMARY KEY, name character varying(200) NOT NULL);
            INSERT INTO projects VALUES ('01990000-0000-7000-8000-000000000577', 'Kept from 0.9.0');
            """);
        var schemaBefore = await SchemaFingerprintAsync(connectionString);
        var historyBefore = await HistoryAsync(connectionString);
        await using var db = NewContext(connectionString);

        var error = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.MigrateAsync(Ct));

        var postgres = FindPostgresException(error);
        Assert.NotNull(postgres);
        Assert.Equal(Baseline.UpgradeFirstMessage, postgres.MessageText);
        Assert.Equal(historyBefore, await HistoryAsync(connectionString));
        Assert.Equal(schemaBefore, await SchemaFingerprintAsync(connectionString));
        Assert.Equal(0L, await ScalarAsync(connectionString, "SELECT count(*) FROM pg_extension WHERE extname = 'citext'"));
        Assert.Equal(1L, await ScalarAsync(connectionString, "SELECT count(*) FROM projects WHERE name = 'Kept from 0.9.0'"));
    }

    [Fact]
    public async Task FR577_a_database_on_1_0_0_then_a_1_1_0_migration_runs_only_the_new_migration()
    {
        // §4.128: only migrations after the baseline run; the baseline isn't re-run and the 1.0.0 rows stay.
        var connectionString = await Database1_0_0Async();
        var historyBefore = await HistoryAsync(connectionString);
        await using var db = NewContext(connectionString, withLaterMigration: true);
        var afterBaseline = db.Database.GetMigrations().SkipWhile(id => id != Baseline.MigrationId).Skip(1).ToList();
        Assert.Equal(LaterMigration.Id, afterBaseline[^1]);

        Assert.Equal(afterBaseline, await db.Database.GetPendingMigrationsAsync(Ct));
        // If the baseline ran again, its guard would fail: the database has tables.
        await db.Database.MigrateAsync(Ct);

        Assert.Equal([.. historyBefore, .. afterBaseline], await HistoryAsync(connectionString));
        Assert.Equal(1L, await ScalarAsync(connectionString, "SELECT count(*) FROM pg_tables WHERE tablename = 'fr577_later'"));
        Assert.Equal(1L, await ScalarAsync(connectionString, "SELECT count(*) FROM packs WHERE title = 'Kept from 1.0.0'"));
    }

    /// <summary>
    /// A database as 1.0.0 leaves it: the schema (from the baseline), the history rows of the deleted 1.0.0 migrations
    /// besides the reused id, and a changed row that must survive. Only the baseline is applied: 1.1.0's later
    /// migrations are not.
    /// </summary>
    private async Task<string> Database1_0_0Async()
    {
        var connectionString = await factory.CreateEmptyDatabaseAsync(Ct);
        await using (var db = NewContext(connectionString))
        {
            await db.GetService<IMigrator>().MigrateAsync(Baseline.MigrationId, Ct);
        }

        var rows = string.Join(", ", Deleted100History.Select(id => $"('{id}', '10.0.16')"));
        await ExecuteAsync(connectionString,
            $"""
            INSERT INTO {DependencyInjection.MigrationsHistoryTable} (migration_id, product_version) VALUES {rows};
            UPDATE packs SET title = 'Kept from 1.0.0' WHERE slug = 'coach';
            """);
        return connectionString;
    }

    private static TevrinDbContext NewContext(string connectionString, bool withLaterMigration = false)
    {
        var builder = new DbContextOptionsBuilder<TevrinDbContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable(DependencyInjection.MigrationsHistoryTable))
            .UseSnakeCaseNamingConvention();
        if (withLaterMigration)
        {
            builder.ReplaceService<IMigrationsAssembly, WithLaterMigrationAssembly>();
        }

        return new TevrinDbContext(builder.Options);
    }

    private static PostgresException? FindPostgresException(Exception? error)
    {
        for (; error is not null; error = error.InnerException)
        {
            if (error is PostgresException postgres)
            {
                return postgres;
            }
        }

        return null;
    }

    private static async Task<List<string>> HistoryAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            $"SELECT migration_id FROM {DependencyInjection.MigrationsHistoryTable} ORDER BY migration_id", connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var ids = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    /// <summary>Every column, constraint and index in the public schema, as one sorted list.</summary>
    private static async Task<List<string>> SchemaFingerprintAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT 'column ' || table_name || '.' || column_name || ' ' || data_type || ' ' || is_nullable || ' ' || coalesce(column_default, '')
            FROM information_schema.columns WHERE table_schema = 'public'
            UNION ALL
            SELECT 'constraint ' || conrelid::regclass::text || '.' || conname || ' ' || pg_get_constraintdef(oid)
            FROM pg_constraint WHERE connamespace = 'public'::regnamespace
            UNION ALL
            SELECT 'index ' || indexname || ' ' || indexdef FROM pg_indexes WHERE schemaname = 'public'
            UNION ALL
            SELECT 'extension ' || extname FROM pg_extension
            ORDER BY 1
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var lines = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }

    private static async Task<long> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>A stand-in for a later 1.1.0 migration, with an id after every real one (test only). EF reads the id
    /// from the attribute, so it must have one.</summary>
    [Migration(Id)]
    public sealed class LaterMigration : Migration
    {
        public const string Id = "29991231000000_FR577Later";

        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("CREATE TABLE fr577_later (id integer PRIMARY KEY);");
    }

    /// <summary>Tevrin's migrations plus <see cref="LaterMigration"/>, as a 1.1.0 build would ship them.</summary>
#pragma warning disable EF1001 // MigrationsAssembly is internal EF API; the test only extends its migration list.
    private sealed class WithLaterMigrationAssembly(
        ICurrentDbContext currentContext,
        IDbContextOptions options,
        IMigrationsIdGenerator idGenerator,
        IDiagnosticsLogger<DbLoggerCategory.Migrations> logger)
        : MigrationsAssembly(currentContext, options, idGenerator, logger)
    {
        public override IReadOnlyDictionary<string, TypeInfo> Migrations =>
            new SortedDictionary<string, TypeInfo>(base.Migrations.ToDictionary(), StringComparer.Ordinal)
            {
                [LaterMigration.Id] = typeof(LaterMigration).GetTypeInfo(),
            };
    }
#pragma warning restore EF1001
}
