using Tevrin.Domain.Execution;
using Tevrin.Domain.Stack;
using static Tevrin.UnitTests.Stack.StackTestCatalog;

namespace Tevrin.UnitTests.Stack;

/// <summary>FR-635, FR-636, §4.137: the resources a step shares by its stack, on the shipped catalog.</summary>
public class StackSharedResourcesTests
{
    private static readonly StackResolution Stack = StackResolverTests.Resolve(StackResolverTests.AspnetSpa());

    [Theory]
    [InlineData("frontend/package-lock.json", "lockfile (frontend/package-lock.json)")]
    [InlineData("frontend/package.json", "lockfile (frontend/package-lock.json)")]
    [InlineData("backend/src/Shop.Infrastructure/Migrations/20260101000000_Orders.cs", "migrations")]
    [InlineData("backend/openapi/api.json", "generated code (backend/openapi/api.json)")]
    [InlineData("frontend/src/api/generated/schema.ts", "generated code (frontend/src/api/generated)")]
    [InlineData("backend/src/Shop.Api/Program.cs", "registration (be-aspnet)")]
    [InlineData("backend/src/Shop.Infrastructure/Persistence/ShopDbContext.cs", "registration (data-efcore-postgres)")]
    [InlineData("frontend/src/App.tsx", "registration (fe-react-vite)")]
    public void FR636_A_changed_file_makes_its_stack_resource_shared(string path, string resource)
    {
        Assert.Equal([resource], StackSharedResources.Effective(Stack, null, [path]));
        Assert.Equal([resource], StackSharedResources.Effective(Stack, [path], []));
    }

    [Fact]
    public void FR636_An_ordinary_file_shares_nothing() =>
        Assert.Empty(StackSharedResources.Effective(Stack, [], ["frontend/src/features/orders/list.tsx", "package.json"]));

    [Fact]
    public void FR636_Without_a_stack_only_lockfiles_and_declared_names_are_shared() =>
        Assert.Equal(
            ["migrations", "The theme", "lockfile (yarn.lock)"],
            StackSharedResources.Effective(null, ["Migration", " The theme ", "migrations"], ["yarn.lock", "src/api/generated/x.ts"]));

    [Theory]
    [InlineData("npm lockfile", "lockfile")]
    [InlineData("lock-file", "lockfile")]
    [InlineData("package-lock", "lockfile")]
    [InlineData("Lock files (frontend)", "lockfile")]
    [InlineData("lockfile (frontend/package-lock.json)", "lockfile (frontend/package-lock.json)")]
    [InlineData("EF migrations", "migrations")]
    [InlineData("generated API client", "generated code")]
    [InlineData("shared route registration", "registration")]
    [InlineData("theme tokens", "theme tokens")]
    [InlineData("user registration form", "user registration form")]
    [InlineData("migration banner", "migration banner")]
    public void FR635_A_free_name_is_kept_unless_it_plainly_means_a_known_resource(string declared, string resource) =>
        Assert.Equal([resource], StackSharedResources.Effective(Stack, [declared], []));

    [Fact]
    public void FR636_A_kind_without_a_place_covers_every_place()
    {
        const string web = "lockfile (web/package-lock.json)";

        Assert.Equal(web, StackSharedResources.Common(["lockfile"], ["other", web]));
        Assert.Equal(web, StackSharedResources.Common([web], ["Lockfile"]));
        Assert.Null(StackSharedResources.Common([web], ["lockfile (api/package-lock.json)", "migrations"]));
        Assert.Equal("the theme", StackSharedResources.Common(["the theme"], ["The theme"]));
    }

    [Fact]
    public void FR636_Two_migrations_clash_though_neither_step_says_so()
    {
        StepState Migration(int number, string name) =>
            new StepState(number, StepStatus.Pending, [], [$"backend/src/Shop.Infrastructure/Migrations/{name}.cs"]).WithPlanFields([], null, null, Stack);

        var step = Migration(4, "20260102000000_Items");

        Assert.True(step.UsesPlanFields);
        Assert.Equal("shares migrations with step 3", ParallelSteps.Clash(step, Migration(3, "20260101000000_Orders")));
    }

    [Fact]
    public void FR636_Every_pack_with_registration_files_exists_and_its_globs_are_valid()
    {
        var packs = Catalog.Packs.Keys.Where(id => StackRegistrationFiles.Globs(id).Count > 0).ToList();

        Assert.Equal(11, packs.Count);
        Assert.All(packs.SelectMany(StackRegistrationFiles.Globs), g =>
            Assert.True(StackGlobSet.IsValid(StackPlaceholders.ExpandGlob(g, new StackLayerPaths("frontend", "backend"))!)));
    }
}
