using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OpenIddict.Abstractions;
using Tevrin.Auth.Pruning;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>FR-471: the OpenIddict store's migration (tables and columns) and the pruning service.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class OpenIddictStoreTests(TevrinApiFactory api) : IAsyncLifetime
{
    private TevrinAuthFactory _auth = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _auth = new TevrinAuthFactory(api.ConnectionString);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _auth.DisposeAsync();

    [Fact]
    public async Task FR471_the_migration_creates_openiddict_tables_with_snake_case_columns()
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "SELECT table_name, column_name FROM information_schema.columns WHERE table_schema = 'public' AND table_name LIKE 'openiddict%'", connection);
        var columns = new List<(string Table, string Column)>();
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                columns.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        Assert.Equal(
            ["openiddict_applications", "openiddict_authorizations", "openiddict_scopes", "openiddict_tokens"],
            columns.Select(c => c.Table).Distinct().Order(StringComparer.Ordinal));
        Assert.All(columns, c => Assert.Matches("^[a-z][a-z0-9_]*$", c.Column));
        Assert.Contains(("openiddict_applications", "client_id"), columns);
    }

    [Fact]
    public async Task FR471_tokens_older_than_14_days_are_gone_after_the_pruning_service_runs()
    {
        var now = DateTimeOffset.UtcNow;
        string oldId, recentId;
        await using (var scope = _auth.Services.CreateAsyncScope())
        {
            var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
            oldId = (await tokens.GetIdAsync(await tokens.CreateAsync(Token(now.AddDays(-15)), Ct), Ct))!;
            recentId = (await tokens.GetIdAsync(await tokens.CreateAsync(Token(now.AddDays(-1)), Ct), Ct))!;
        }

        await _auth.Services.GetRequiredService<OpenIddictPruningService>().RunOnceAsync(Ct);

        await using (var scope = _auth.Services.CreateAsyncScope())
        {
            var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
            Assert.Null(await tokens.FindByIdAsync(oldId, Ct));
            Assert.NotNull(await tokens.FindByIdAsync(recentId, Ct));
        }
    }

    private static OpenIddictTokenDescriptor Token(DateTimeOffset created) => new()
    {
        CreationDate = created,
        ExpirationDate = created.AddMinutes(30),
        Status = Statuses.Valid,
        Type = TokenTypeHints.AccessToken,
        Subject = "fr471-test",
    };
}
