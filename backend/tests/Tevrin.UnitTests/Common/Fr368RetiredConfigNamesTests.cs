using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tevrin.Api.Auth;
using Tevrin.Api.Logging;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Configuration;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.UnitTests.Common;

/// <summary>
/// FR-368 (§4.85, amends FR-325): the pre-0.8.0 config names (<c>ConnectionStrings:Aide</c>, <c>AIDE_DATA_DIR</c>,
/// <c>AIDE_IMPORT_ROOT</c>, <c>AIDE_E2E</c>) are no longer read. One set without its Tevrin name stops the API at
/// startup with one error line naming both; with both set, the Tevrin value is used and the old name gets a warning.
/// </summary>
public sealed class Fr368RetiredConfigNamesTests
{
    private const string NewKey = "ConnectionStrings:Tevrin";
    private const string OldKey = "ConnectionStrings:Aide";

    [Fact]
    public void FR368_The_retired_names_and_their_Tevrin_names()
    {
        Assert.Equal("Tevrin", DependencyInjection.ConnectionStringName);
        Assert.Equal(
            [(NewKey, OldKey), ("TEVRIN_DATA_DIR", "AIDE_DATA_DIR"), ("TEVRIN_IMPORT_ROOT", "AIDE_IMPORT_ROOT"), ("TEVRIN_E2E", "AIDE_E2E")],
            LegacyConfigNames.All.Select(n => (n.NewKey, n.OldKey)));
        Assert.Equal("ConnectionStrings__Tevrin", LegacyConfigNames.ConnectionString.NewEnvName);
        Assert.Equal("ConnectionStrings__Aide", LegacyConfigNames.ConnectionString.OldEnvName);
        Assert.Equal("0.9.0", LegacyConfigNames.RemovedIn);
    }

    [Fact]
    public void FR368_Only_the_new_name_set_starts_without_a_log_line()
    {
        var config = Config((NewKey, "Host=new"));
        var logger = new ListLogger();

        Assert.Equal(LegacyConfigUse.None, LegacyConfigNames.Classify(config, LegacyConfigNames.ConnectionString));
        Assert.True(LegacyConfigNames.CheckAtStartup(config, logger));
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void FR368_Only_ConnectionStrings_Aide_set_refuses_to_start_with_one_error_naming_both_names()
    {
        var config = Config((OldKey, "Host=old"));
        var logger = new ListLogger();

        Assert.Equal(LegacyConfigUse.OldOnly, LegacyConfigNames.Classify(config, LegacyConfigNames.ConnectionString));
        Assert.False(LegacyConfigNames.CheckAtStartup(config, logger));

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains("ConnectionStrings__Aide", entry.Message, StringComparison.Ordinal);
        Assert.Contains("ConnectionStrings__Tevrin", entry.Message, StringComparison.Ordinal);
        Assert.Contains("ConnectionStrings:Tevrin", entry.Message, StringComparison.Ordinal);
        Assert.Contains("0.9.0", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Host=old", entry.Message, StringComparison.Ordinal); // never the value (a secret)
    }

    [Theory]
    [InlineData("AIDE_DATA_DIR", "TEVRIN_DATA_DIR")]
    [InlineData("AIDE_IMPORT_ROOT", "TEVRIN_IMPORT_ROOT")]
    [InlineData("AIDE_E2E", "TEVRIN_E2E")]
    public void FR368_Each_retired_env_var_set_alone_refuses_to_start(string oldName, string newName)
    {
        var config = Config((NewKey, "Host=new"), (oldName, "x"));
        var logger = new ListLogger();

        Assert.False(LegacyConfigNames.CheckAtStartup(config, logger));

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains($"{oldName} -> {newName}", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR368_Several_retired_names_are_reported_in_one_error_line()
    {
        var config = Config((OldKey, "Host=old"), ("AIDE_DATA_DIR", "/data"));
        var logger = new ListLogger();

        Assert.False(LegacyConfigNames.CheckAtStartup(config, logger));

        var entry = Assert.Single(logger.Entries);
        Assert.Contains("ConnectionStrings__Tevrin", entry.Message, StringComparison.Ordinal);
        Assert.Contains("TEVRIN_DATA_DIR", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR368_Both_names_set_starts_with_the_new_one_and_warns_that_the_old_one_is_ignored()
    {
        var config = Config((NewKey, "Host=new"), (OldKey, "Host=old"));
        var logger = new ListLogger();

        Assert.Equal(LegacyConfigUse.OldIgnored, LegacyConfigNames.Classify(config, LegacyConfigNames.ConnectionString));
        Assert.True(LegacyConfigNames.CheckAtStartup(config, logger));

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("ignored", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Host=", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR368_An_empty_new_name_counts_as_unset()
    {
        var config = Config((NewKey, " "), (OldKey, "Host=old"));

        Assert.Equal(LegacyConfigUse.OldOnly, LegacyConfigNames.Classify(config, LegacyConfigNames.ConnectionString));
        Assert.False(LegacyConfigNames.CheckAtStartup(config, new ListLogger()));
    }

    [Fact]
    public void FR368_An_empty_old_name_counts_as_unset()
    {
        var config = Config((OldKey, ""));

        Assert.Equal(LegacyConfigUse.None, LegacyConfigNames.Classify(config, LegacyConfigNames.ConnectionString));
        Assert.True(LegacyConfigNames.CheckAtStartup(config, new ListLogger()));
    }

    [Fact]
    public void FR368_The_old_env_var_ConnectionStrings_Aide_alone_refuses_to_start()
    {
        // A prefixed copy of the real variable, so parallel tests never see it in the process environment.
        var prefix = $"FR368_{Guid.NewGuid():N}_";
        Environment.SetEnvironmentVariable(prefix + "ConnectionStrings__Aide", "Host=from-env");
        try
        {
            var config = new ConfigurationBuilder().AddEnvironmentVariables(prefix).Build();
            var logger = new ListLogger();

            Assert.False(LegacyConfigNames.CheckAtStartup(config, logger));
            Assert.Contains("ConnectionStrings__Tevrin", Assert.Single(logger.Entries).Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(prefix + "ConnectionStrings__Aide", null);
        }
    }

    [Fact]
    public void FR368_The_database_context_does_not_read_the_old_connection_string()
    {
        var services = new ServiceCollection();
        var configuration = Config((OldKey, "Host=old-host;Port=5432;Database=aide;Username=aide"));
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddTevrinInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var error = Assert.ThrowsAny<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<TevrinDbContext>());

        Assert.Contains("ConnectionStrings:Tevrin", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR368_The_database_context_connects_with_the_Tevrin_connection_string()
    {
        const string New = "Host=new-host;Port=5432;Database=tevrin;Username=tevrin";
        var services = new ServiceCollection();
        var configuration = Config((NewKey, New));
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddTevrinInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();

        Assert.Equal(New, db.Database.GetConnectionString());
    }

    [Fact]
    public void FR325_The_auth_scheme_is_Tevrin() => Assert.Equal("Tevrin", AuthConstants.SmartScheme);

    [Fact]
    public void FR325_The_activity_source_is_Tevrin_and_its_tags_are_tevrin_names()
    {
        Assert.Equal("Tevrin", TevrinTelemetry.SourceName);
        Assert.Equal("Tevrin", TevrinTelemetry.Source.Name);
        var tags = typeof(TevrinTelemetry).GetFields()
            .Where(f => f.IsLiteral && f.Name.EndsWith("Tag", StringComparison.Ordinal))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();
        Assert.NotEmpty(tags);
        Assert.All(tags, tag => Assert.StartsWith("tevrin.", tag, StringComparison.Ordinal));
        Assert.Contains("tevrin.run_id", tags);
        Assert.Contains("tevrin.project_id", tags);
        Assert.Contains("tevrin.stage", tags);
        Assert.Contains("tevrin.run_status", tags);
        Assert.Contains("tevrin.user_id", tags);
    }

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    private sealed record Entry(LogLevel Level, string Message);

    private sealed class ListLogger : ILogger
    {
        public List<Entry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add(new Entry(logLevel, formatter(state, exception)));
    }
}
