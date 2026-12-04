using Tevrin.Domain.Common;
using Tevrin.Domain.Projects;

namespace Tevrin.UnitTests.Projects;

/// <summary>FR-441, FR-444, §4.102 (1.0.0): engine project creation and the moved project's name.</summary>
public sealed class EngineProjectRulesTests
{
    [Fact]
    public void FR441_an_official_source_with_a_pack_id_is_valid() =>
        Assert.True(EngineProjectRules.ValidateNew("Coach", null, EngineProjectSource.Official, "coach").IsSuccess);

    [Theory]
    [InlineData(null)]
    [InlineData("coach")]
    public void FR441_a_blank_source_needs_no_pack_id(string? packId) =>
        Assert.True(EngineProjectRules.ValidateNew("Triage", null, EngineProjectSource.Blank, packId).IsSuccess);

    [Fact]
    public void FR441_import_is_validation_until_pack_uploads_land() =>
        AssertProblem(EngineProjectRules.ValidateNew("Coach", null, EngineProjectSource.Import, null), "source.type");

    [Fact]
    public void FR441_a_missing_source_is_validation() =>
        AssertProblem(EngineProjectRules.ValidateNew("Coach", null, null, null), "source.type");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void FR441_an_official_source_needs_a_pack_id(string? packId) =>
        AssertProblem(EngineProjectRules.ValidateNew("Coach", null, EngineProjectSource.Official, packId), "source.packId");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FR441_a_name_is_required(string? name) =>
        AssertProblem(EngineProjectRules.ValidateNew(name, null, EngineProjectSource.Official, "coach"), "name");

    [Fact]
    public void FR441_name_and_description_have_limits()
    {
        AssertProblem(EngineProjectRules.ValidateNew(new string('n', 101), null, EngineProjectSource.Official, "coach"), "name");
        AssertProblem(EngineProjectRules.ValidateNew("Coach", new string('d', 2001), EngineProjectSource.Official, "coach"), "description");
        Assert.True(EngineProjectRules.ValidateNew(new string('n', 100), new string('d', 2000), EngineProjectSource.Official, "coach").IsSuccess);
    }

    [Fact]
    public void FR441_FR442_the_engine_project_name_limit_is_the_SDLC_create_and_edit_limit() =>
        Assert.Equal(100, EngineProjectRules.NameMaxLength);

    [Theory]
    [InlineData(100)]
    [InlineData(97)]
    [InlineData(77)]
    public void FR444_a_moved_name_always_fits_the_edit_limit_so_it_can_be_saved_unchanged(int sourceLength)
    {
        var name = EngineProjectRules.MovedProjectName(new string('p', sourceLength), "Market research desk");

        Assert.True(name.Length <= EngineProjectRules.NameMaxLength);
        Assert.EndsWith(" · Market research desk", name, StringComparison.Ordinal);
        Assert.Equal(name, EngineProjectRules.MovedProjectName(new string('p', sourceLength), "Market research desk"));
    }

    [Fact]
    public void FR444_4_102_a_moved_project_is_named_after_the_project_and_the_pack()
    {
        Assert.Equal("Impulse · Impulse coaching", EngineProjectRules.MovedProjectName("Impulse", "Impulse coaching"));
        Assert.Equal("Impulse · Job applications", EngineProjectRules.MovedProjectName(" Impulse ", "Job applications"));
    }

    [Fact]
    public void FR444_a_long_project_name_is_shortened_so_the_pack_title_stays_whole()
    {
        var name = EngineProjectRules.MovedProjectName(new string('p', 200), "Impulse coaching");

        Assert.Equal(EngineProjectRules.NameMaxLength, name.Length);
        Assert.EndsWith("… · Impulse coaching", name, StringComparison.Ordinal);
    }

    private static void AssertProblem(Engine.Domain.Common.Result result, string field)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.Validation, result.Error!.Code);
        Assert.Contains(result.Error.Details, d => d.StartsWith(field + ":", StringComparison.Ordinal));
    }
}
