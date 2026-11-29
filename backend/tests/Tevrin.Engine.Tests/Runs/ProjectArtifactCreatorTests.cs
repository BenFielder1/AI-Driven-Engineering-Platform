using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Tests.Runs;

/// <summary>FR-372 (M75): a project-artifact version shows who added it: <c>createdBy: { id, name }</c>, or <c>null</c> for
/// a version an agent or the system created, or whose user no longer exists.</summary>
public class ProjectArtifactCreatorTests
{
    private static readonly ArtifactDefinition MasterCv = new("master_cv", "Master CV", ArtifactFormat.Json, null, ArtifactApproval.Required, CascadeMode.None);

    private static Artifact Version(Guid? createdBy) => new()
    {
        ProjectId = Guid.CreateVersion7(),
        Type = "master_cv",
        Version = 1,
        Content = "{}",
        ContentHash = ContentHash.Compute("{}"),
        CreatedByUserId = createdBy,
    };

    [Fact]
    public void FR372_a_version_added_by_a_person_carries_their_id_and_name()
    {
        var ben = Guid.CreateVersion7();

        var dto = PipelineRunEndpoints.ToVersionDto(MasterCv, Version(ben), new Dictionary<Guid, string> { [ben] = "Ben" });

        Assert.Equal(new PipelineArtifactUserDto(ben, "Ben"), dto.CreatedBy);
        Assert.Equal(("master_cv", "Master CV", 1), (dto.Key, dto.Title, dto.Version));
    }

    [Fact]
    public void FR372_a_system_version_or_an_unknown_user_has_no_creator()
    {
        var names = new Dictionary<Guid, string>();

        Assert.Null(PipelineRunEndpoints.ToVersionDto(MasterCv, Version(null), names).CreatedBy);
        Assert.Null(PipelineRunEndpoints.ToVersionDto(MasterCv, Version(Guid.CreateVersion7()), names).CreatedBy);
    }
}
