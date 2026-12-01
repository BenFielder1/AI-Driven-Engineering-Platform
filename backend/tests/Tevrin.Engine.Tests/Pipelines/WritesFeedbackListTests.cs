using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using static Tevrin.Engine.Tests.Pipelines.DefinitionYaml;

namespace Tevrin.Engine.Tests.Pipelines;

/// <summary>
/// FR-397 (0.9.0, M78): <c>writes_feedback</c> takes a list <c>[{ agent, from }…]</c>. The single-object form still loads
/// and hashes as before; an agent key may appear once (<c>DEF_DUPLICATE_ID</c>); it is allowed on agent follow-up stages.
/// </summary>
public class WritesFeedbackListTests
{
    private static string Yaml => FlowFixturePack.Yaml(FlowFixturePack.Postmortem);

    private const string Single = "    writes_feedback: { agent: worker, from: lessons }";

    private static PipelineDefinition Load(string yaml) => PipelineDefinitionLoader.Parse(yaml).Definition!;

    private static string WithWrites(string writes) => Edit(Single, writes, Yaml);

    private static List<(string Code, string Path)> WritesErrors(string writes) => Errors(WithWrites(writes), FlowFixturePack.Catalog);

    [Fact]
    public void FR397_a_list_loads_each_entry_in_order_and_is_valid()
    {
        var yaml = WithWrites("    writes_feedback: [{ agent: worker, from: lessons }, { agent: reviewer, from: notes }]");

        Assert.Equal(
            [new WritesFeedbackDefinition("worker", "lessons"), new WritesFeedbackDefinition("reviewer", "notes")],
            Load(yaml).FindStage("review")!.WritesFeedback);
        Assert.Empty(Errors(yaml, FlowFixturePack.Catalog));
    }

    [Fact]
    public void FR397_the_single_object_form_still_loads_and_hashes_as_before()
    {
        var definition = Load(Yaml);

        Assert.Equal([new WritesFeedbackDefinition("worker", "lessons")], definition.FindStage("review")!.WritesFeedback);
        Assert.Equal(EngineAdditionsHashTests.PostmortemHash, DefinitionHash.Compute(definition));
        Assert.Contains("\"writes_feedback\":{\"agent\":\"worker\",\"from\":\"lessons\"}", DefinitionHash.CanonicalJson(definition), StringComparison.Ordinal);
    }

    [Fact]
    public void FR397_a_list_of_one_means_the_same_as_the_single_object() =>
        Assert.Equal(EngineAdditionsHashTests.PostmortemHash, DefinitionHash.Compute(Load(WithWrites("    writes_feedback: [{ agent: worker, from: lessons }]"))));

    [Fact]
    public void FR397_a_list_is_hashed_in_order_and_reads_back_to_the_same_hash()
    {
        var definition = Load(WithWrites("    writes_feedback: [{ agent: worker, from: lessons }, { agent: reviewer, from: notes }]"));
        var json = DefinitionHash.CanonicalJson(definition);

        Assert.Contains(
            "\"writes_feedback\":[{\"agent\":\"worker\",\"from\":\"lessons\"},{\"agent\":\"reviewer\",\"from\":\"notes\"}]", json, StringComparison.Ordinal);
        Assert.Equal(DefinitionHash.Compute(definition), DefinitionHash.Compute(PipelineDefinitionLoader.Parse(json).Definition!));
        Assert.NotEqual(
            DefinitionHash.Compute(definition),
            DefinitionHash.Compute(Load(WithWrites("    writes_feedback: [{ agent: reviewer, from: notes }, { agent: worker, from: lessons }]"))));
    }

    [Fact]
    public void FR397_an_agent_key_listed_twice_is_DEF_DUPLICATE_ID() =>
        Assert.Equal(
            [(DefinitionErrorCodes.DuplicateId, "stages[1].writes_feedback[1].agent")],
            WritesErrors("    writes_feedback: [{ agent: worker, from: lessons }, { agent: worker, from: notes }]"));

    [Fact]
    public void FR397_each_list_entry_is_checked_at_its_own_path()
    {
        var errors = WritesErrors("    writes_feedback: [{ agent: worker, from: lessons }, { agent: ghost, from: notes }]");

        Assert.Equal([(DefinitionErrorCodes.FanOutAgent, "stages[1].writes_feedback[1].agent")], errors);
    }

    [Fact]
    public void FR397_a_list_entry_that_is_not_a_mapping_is_a_parse_error() =>
        Assert.Contains((DefinitionErrorCodes.Parse, "stages[1].writes_feedback[0]"), WritesErrors("    writes_feedback: [worker]"));

    [Fact]
    public void FR397_writes_feedback_is_allowed_on_an_agent_followup_stage()
    {
        var yaml = Edit("    output: grade\n", "    output: grade\n    writes_feedback: [{ agent: worker, from: lessons }, { agent: reviewer, from: lessons }]\n", Yaml);

        Assert.Empty(Errors(yaml, FlowFixturePack.Catalog));
        Assert.Equal(2, Load(yaml).FindStage("grade")!.WritesFeedback.Count);
    }
}
