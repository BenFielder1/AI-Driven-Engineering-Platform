using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Apps;

namespace Tevrin.UnitTests.Apps;

/// <summary>FR-472, SPEC §9.2: the <c>developer_apps</c> column limits (Infrastructure, which doesn't reference
/// <c>Tevrin.Platform.Domain</c>) equal <see cref="DeveloperAppRules"/>'s. Built without a database.</summary>
public class DeveloperAppModelTests
{
    [Fact]
    public void FR472_the_developer_apps_column_limits_equal_the_rules()
    {
        using var db = new TevrinDbContext(new DbContextOptionsBuilder<TevrinDbContext>()
            .UseNpgsql("Host=model-only;Database=tevrin", o => o.MigrationsHistoryTable(DependencyInjection.MigrationsHistoryTable))
            .UseSnakeCaseNamingConvention()
            .Options);
        var app = db.Model.FindEntityType(typeof(DeveloperApp))!;

        Assert.Equal(DeveloperAppRules.MaxNameLength, app.FindProperty(nameof(DeveloperApp.Name))!.GetMaxLength());
        Assert.Equal(DeveloperAppRules.MaxDescriptionLength, app.FindProperty(nameof(DeveloperApp.Description))!.GetMaxLength());
        Assert.Equal(DeveloperAppRules.MaxWebsiteUrlLength, app.FindProperty(nameof(DeveloperApp.WebsiteUrl))!.GetMaxLength());
    }
}
