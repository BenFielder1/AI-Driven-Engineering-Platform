using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Tests;

/// <summary>
/// FR-622 (1.1.0): the built-ins. Each official pack's registered guards and handlers are exactly its
/// <see cref="PackBuiltIns"/>, each with a title, a description and its inputs; and a user pack naming any of them gets
/// <c>DEF_USER_PACK_CODE</c>, as for any guard or handler.
/// </summary>
public class PackBuiltInTests
{
    private static readonly string[] Providers = ["Polymarket", "Alpaca"];

    public static TheoryData<string> Folders() => [.. PackFolders.IdsIn(typeof(OfficialPacks).Assembly)];

    public static TheoryData<string> Names() => [.. PackBuiltIns.All.Select(b => b.Name)];

    [Theory]
    [MemberData(nameof(Folders))]
    public void FR622_each_pack_registers_exactly_its_built_ins(string id)
    {
        var registry = new PipelineRegistry([OfficialPacks.Discover().Single(p => p.Id == id)], [], Array.Empty<JobHandlerRegistration>());
        var pack = Assert.Single(registry.Packs);
        var builtIns = PackBuiltIns.Of(id);

        Assert.Equal(pack.Guards.Order(StringComparer.Ordinal), builtIns.Where(b => b.Kind == PackBuiltInKind.Guard).Select(b => b.Name).Order(StringComparer.Ordinal));
        Assert.Equal(pack.Handlers.Order(StringComparer.Ordinal), builtIns.Where(b => b.Kind == PackBuiltInKind.Handler).Select(b => b.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FR622_every_built_in_has_a_unique_name_in_its_pack_a_title_a_description_and_inputs()
    {
        Assert.Equal(PackBuiltIns.All.Count, PackBuiltIns.All.Select(b => b.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(PackBuiltIns.All, b =>
        {
            Assert.StartsWith(b.PackId + ".", b.Name, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(b.Title));
            Assert.EndsWith(".", b.Description, StringComparison.Ordinal);
            Assert.NotEmpty(b.Inputs);
            Assert.All(b.Inputs, i => Assert.Matches("^[a-z][a-z0-9_]*$", i));
            Assert.All(b.Providers, p => Assert.Contains(p, Providers));
            Assert.DoesNotContain("Still in C#", b.Description, StringComparison.Ordinal);
        });
        Assert.Same(PackBuiltIns.All[0], PackBuiltIns.Find(PackBuiltIns.All[0].Name));
        Assert.Null(PackBuiltIns.Find("careers.cv-traceability"));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void FR622_a_user_pack_naming_a_built_in_gets_DEF_USER_PACK_CODE(string name)
    {
        var builtIn = PackBuiltIns.Find(name)!;
        var (stage, path) = builtIn.Kind == PackBuiltInKind.Handler
            ? ($"    handler: {name}\n", "stages[0].handler")
            : ($"    handler: acme.work\n    validate:\n      - {{ guard: {name} }}\n", "stages[0].validate[0].guard");
        var parsed = PipelineDefinitionLoader.Parse(UserPipeline.Replace("    output: note\n", stage + "    output: note\n", StringComparison.Ordinal));
        Assert.NotNull(parsed.Definition);

        var errors = UserPackDefinitionRules.Validate(parsed.Definition!, new UserPackScope { PipelineId = "blank" });

        Assert.Contains(errors, e => e.Code == DefinitionErrorCodes.UserPackCode && e.Path == path && e.Message.Contains(name, StringComparison.Ordinal));
    }

    private const string UserPipeline = """
        pipeline: blank
        version: 1
        title: Blank
        triggers: [{ kind: manual }]
        approval_modes: [strict]
        default_approval_mode: strict
        start: [work]
        artifacts:
          note: { title: Note, format: json, approval: auto_lock, cascade: downstream }
        statuses:
          work: { generic: active }
          done: { generic: completed }
        stages:
          - id: work
            title: Work
            status: work
            output: note
          - id: done
            title: Done
            status: done

        """;
}
