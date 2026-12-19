using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Security;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.UnitTests.Hosting;

/// <summary>FR-432: <c>AddTevrinPersistence()</c> registers the context, its interceptors and the secret protector, and
/// nothing else. No database is touched: resolving the context opens no connection.</summary>
public class PersistenceRegistrationTests
{
    private const string ConnectionString = "Host=persistence-only;Port=5432;Database=tevrin;Username=tevrin";

    /// <summary>Namespaces of the services a persistence-only host must not get (Git, LLM, market data, catalogs, deploys,
    /// trackers, agents).</summary>
    private static readonly string[] ForbiddenNamespaces =
    [
        "Tevrin.Infrastructure.Git",
        "Tevrin.Infrastructure.GitHub",
        "Tevrin.Infrastructure.GitLab",
        "Tevrin.Infrastructure.Bitbucket",
        "Tevrin.Infrastructure.Llm",
        "Tevrin.Infrastructure.Agents",
        "Tevrin.Infrastructure.MarketData",
        "Tevrin.Infrastructure.Stack",
        "Tevrin.Infrastructure.Deployments",
        "Tevrin.Infrastructure.Databases",
        "Tevrin.Infrastructure.Platforms",
        "Tevrin.Infrastructure.Trackers",
        "Tevrin.Infrastructure.RepoTools",
        "Tevrin.Engine.Runtime.Llm",
        "Tevrin.Engine.Runtime.MarketData",
        "Tevrin.Packs",
    ];

    private static (IServiceCollection Services, IConfiguration Configuration) PersistenceOnly()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:" + DependencyInjection.ConnectionStringName] = ConnectionString,
                ["DataProtection:KeysPath"] = Path.Combine(Path.GetTempPath(), "tevrin-fr432-keys"),
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddTevrinPersistence(configuration);
        return (services, configuration);
    }

    [Fact]
    public void FR432_persistence_only_resolves_the_context_with_its_interceptors_and_the_secret_protector()
    {
        var (services, _) = PersistenceOnly();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();

        Assert.Equal(ConnectionString, db.Database.GetConnectionString());
        Assert.Same(db, scope.ServiceProvider.GetRequiredService<IEngineDbContext>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ProjectEventPublishingInterceptor>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<NotificationOutboxInterceptor>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ReleaseVersionStampingInterceptor>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<PipelineRunLinkInterceptor>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<StageExecutionTracingInterceptor>());
        Assert.NotNull(provider.GetRequiredService<ISecretProtector>());
    }

    [Fact]
    public void FR432_persistence_only_registers_no_git_llm_or_other_infrastructure_service()
    {
        var (services, _) = PersistenceOnly();

        var offending = services
            .SelectMany(d => new[] { d.ServiceType, d.ImplementationType })
            .OfType<Type>()
            .Select(t => t.FullName ?? t.Name)
            .Where(name => ForbiddenNamespaces.Any(ns => name.StartsWith(ns, StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.Empty(offending);
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(IGitProvider));
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(ILlmProvider));
        // No backfill or catalog start-up: the only hosted service is Data Protection's own key ring warm-up.
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(IHostedService)
            && (d.ImplementationType?.FullName ?? d.ImplementationFactory?.Method.DeclaringType?.FullName ?? string.Empty).StartsWith("Tevrin", StringComparison.Ordinal));
    }

    [Fact]
    public void FR432_the_full_infrastructure_registration_includes_persistence_and_the_rest()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:" + DependencyInjection.ConnectionStringName] = ConnectionString,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddTevrinInfrastructure(configuration);

        Assert.Contains(services, d => d.ServiceType == typeof(TevrinDbContext));
        Assert.Contains(services, d => d.ServiceType == typeof(ISecretProtector));
        Assert.Contains(services, d => d.ServiceType == typeof(IGitProvider));
        Assert.Contains(services, d => d.ServiceType == typeof(ILlmProvider));
    }
}
