using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using static Tevrin.Engine.Tests.Packs.UserPackFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-465, §4.105 (1.0.0): the user-pack rules over a parsed definition, every row of §4.105's table.</summary>
public sealed class UserPackDefinitionRulesTests
{
    private const string Code = DefinitionErrorCodes.UserPackCode;
    private const string Reference = DefinitionErrorCodes.UserPackReference;
    private const string Field = DefinitionErrorCodes.UserPackField;
    private const string Limit = DefinitionErrorCodes.UserPackLimit;

    /// <summary>The review stage, to which the edits below add lines.</summary>
    private const string ReviewStage = "  - id: review\n    title: Review\n    status: review\n";

    /// <summary>§4.105: a map's <c>max_items</c> defaults to 1,000, over a user pack's 200, so a compiled map sets it.</summary>
    private const int MaxMapItemsAllowed = UserPackDefinitionRules.MaxMapItems;

    private static string OnReview(string lines) => Edit(ReviewStage, ReviewStage + lines);

    [Fact]
    public void FR465_the_fixture_pipeline_breaks_no_user_pack_rule() => Assert.Empty(Diagnostics(PipelineYaml));

    [Fact]
    public void FR465_the_fixture_pipeline_is_also_valid_for_the_definition_validator()
    {
        var catalog = new PackCatalog { Tools = ["lookup"], JobTypes = ["triage.editor"] };

        Assert.Empty(PipelineDefinitionValidator.Validate(Parse(PipelineYaml), catalog).Select(e => e.ToString()));
    }

    [Fact]
    public void FR465_acceptance_a_stage_naming_careers_cv_traceability_is_DEF_USER_PACK_CODE_at_that_stage()
    {
        var errors = UserPackDefinitionRules.Validate(
            Parse(OnReview("    validate:\n      - { guard: careers.cv-traceability }\n")), Scope);

        var error = Assert.Single(errors);
        Assert.Equal((Code, "stages[1].validate[0].guard"), (error.Code, error.Path));
        Assert.Contains("careers.cv-traceability", error.Message, StringComparison.Ordinal);
        Assert.Contains("official", error.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, string> CodeRows => new()
    {
        { "    handler: acme.render\n", "stages[1].handler" },
        { "    handlers: [acme.extra]\n", "stages[1].handlers[0]" },
        { "    requires:\n      - { guard: acme.ready }\n", "stages[1].requires[0].guard" },
        { "    validate:\n      - { guard: acme.check }\n", "stages[1].validate[0].guard" },
    };

    [Theory]
    [MemberData(nameof(CodeRows))]
    public void FR465_4_105_a_handler_or_guard_on_a_stage_is_DEF_USER_PACK_CODE(string lines, string path) =>
        Assert.Equal([(Code, path)], Diagnostics(OnReview(lines)));

    [Fact]
    public void FR465_4_105_a_veto_guard_is_DEF_USER_PACK_CODE()
    {
        var yaml = Edit("    on_invalid: { retry_with_feedback: true, max_attempts: 3, then: escalate }\n",
            "    on_invalid: { retry_with_feedback: true, max_attempts: 3, then: escalate }\n    veto:\n      - { guard: acme.veto }\n    on_veto: { end: vetoed }\n");

        Assert.Equal([(Code, "stages[0].veto[0].guard")], Diagnostics(yaml));
    }

    [Fact]
    public void FR465_4_105_a_binding_validate_guard_is_DEF_USER_PACK_CODE()
    {
        var yaml = Edit("{ key: editor, job_type: triage.editor, inputs: [post_draft] }",
            "{ key: editor, job_type: triage.editor, inputs: [post_draft], validate: [{ guard: acme.binding-check }] }");

        Assert.Equal([(Code, "stages[0].agents[0].validate[0].guard")], Diagnostics(yaml));
    }

    [Fact]
    public void FR465_4_105_map_and_reduce_handlers_and_the_conversation_stop_guard_are_DEF_USER_PACK_CODE()
    {
        var definition = Parse(PipelineYaml);
        var stage = definition.Stages[0] with
        {
            Map = new MapDefinition("brief.items", null, "acme.map") { MaxItems = MaxMapItemsAllowed },
            Reduce = new ReduceDefinition(null, "acme.reduce"),
            Conversation = new ConversationDefinition([], "a") { Stop = new ConversationStop("acme.stop", null) },
            Aggregate = new AggregateDefinition("x", "acme.disagree"),
        };

        var errors = UserPackDefinitionRules.Validate(definition with { Stages = [stage, .. definition.Stages.Skip(1)] }, Scope);

        Assert.Equal(
            [
                (Code, "stages[0].conversation.stop.guard"), (Code, "stages[0].aggregate.disagreement.guard"),
                (Code, "stages[0].map.handler"), (Code, "stages[0].reduce.handler"),
            ],
            errors.Select(e => (e.Code, e.Path)));
    }

    [Fact]
    public void FR465_4_105_a_guard_in_a_parallel_branch_is_reported_at_the_branch_stage_path()
    {
        var definition = Parse(PipelineYaml);
        var branch = new StageDefinition { Id = "side", Status = "draft", Requires = [new GuardRequirement("acme.ready")] };
        var group = definition.Stages[1] with { Parallel = new ParallelDefinition([[branch], [branch with { Id = "other", Requires = [] }]]) };

        var errors = UserPackDefinitionRules.Validate(definition with { Stages = [definition.Stages[0], group, definition.Stages[2]] }, Scope);

        Assert.Equal([(Code, "stages[1].parallel.branches[0][0].requires[0].guard")], errors.Select(e => (e.Code, e.Path)));
    }

    [Fact]
    public void FR465_4_105_a_tool_the_pack_doesnt_own_is_DEF_USER_PACK_REFERENCE() =>
        Assert.Equal(
            [(Reference, "stages[0].agent.tools[1]"), (Reference, "stages[0].agent.tools[2]")],
            Diagnostics(Edit("tools: [lookup]", "tools: [lookup, sdlc.read-file, other]")));

    [Fact]
    public void FR453_a_stage_offering_an_agent_a_pack_tool_its_component_doesnt_list_is_DEF_USER_PACK_REFERENCE()
    {
        var scope = UserPackScope.For(Content with { Agents = [Writer with { Tools = [] }, Editor] }, "triage", null, Official);

        var error = Assert.Single(UserPackDefinitionRules.Validate(Parse(PipelineYaml), scope));

        Assert.Equal((Reference, "stages[0].agent.tools[0]"), (error.Code, error.Path));
        Assert.Contains("'writer' doesn't list the tool 'lookup'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR465_4_105_an_official_tool_says_so()
    {
        var error = Assert.Single(UserPackDefinitionRules.Validate(Parse(Edit("tools: [lookup]", "tools: [sdlc.read-file]")), Scope));

        Assert.Contains("official", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR465_4_105_a_prompt_or_agent_key_the_pack_doesnt_own_is_DEF_USER_PACK_REFERENCE()
    {
        Assert.Equal([(Reference, "stages[0].agent.prompt")], Diagnostics(Edit("prompt: writer", "prompt: ghost")));
        Assert.Equal([(Reference, "stages[0].agent.key")], Diagnostics(Edit("key: writer, prompt: writer,", "key: ghost,")));
        Assert.Equal([(Reference, "stages[0].agents[0].key")], Diagnostics(Edit("{ key: editor, job_type", "{ key: critic, job_type")
            .Replace("{ agent: editor }", "{ agent: critic }", StringComparison.Ordinal)));
    }

    [Fact]
    public void FR465_4_105_an_artifact_that_isnt_a_pack_template_is_DEF_USER_PACK_REFERENCE()
    {
        var yaml = Edit("  post_draft: { title: Post draft",
            "  extra: { title: Extra, format: markdown, input: true }\n  post_draft: { title: Post draft");

        Assert.Equal([(Reference, "artifacts.extra")], Diagnostics(yaml));
    }

    [Fact]
    public void FR465_4_105_the_pipeline_id_is_the_key_in_the_builder_and_slug_dot_key_once_published()
    {
        Assert.Equal([(Reference, "pipeline")], Diagnostics(PipelineYaml, Scope with { PipelineId = "acme-triage.triage" }));
        Assert.Empty(Diagnostics(Edit("pipeline: triage", "pipeline: acme-triage.triage"), UserPackScope.For(Content, "triage", "acme-triage", Official)));
    }

    [Fact]
    public void FR465_4_105_FR464_an_official_pipeline_id_is_DEF_USER_PACK_REFERENCE()
    {
        var errors = UserPackDefinitionRules.Validate(Parse(Edit("pipeline: triage", "pipeline: job-application")), Scope with { PipelineId = "job-application" });

        var error = Assert.Single(errors);
        Assert.Equal((Reference, "pipeline"), (error.Code, error.Path));
        Assert.Contains("official", error.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, string, string> FieldRows => new()
    {
        { "start: [draft]\n", "start: [draft]\nsettings: [cycles]\n", "settings" },
        { "start: [draft]\n", "start: [draft]\nconcurrency: { exclusive: [{ job_type: agent.run, scope: run }] }\n", "concurrency.exclusive" },
        { "start: [draft]\n", "start: [draft]\nstatus_changes:\n  finish: { stage: done, from: [review], to: done, completes_run: true, error_code: NOT_REVIEW }\n", "status_changes" },
        { "tools: [lookup] }", "tools: [lookup], job_type: acme.write }", "stages[0].agent.job_type" },
        { ReviewStage, ReviewStage + "    enqueue_on_enter: acme.job\n", "stages[1].enqueue_on_enter" },
    };

    [Theory]
    [MemberData(nameof(FieldRows))]
    public void FR465_4_105_a_field_a_user_pack_cant_use_is_DEF_USER_PACK_FIELD(string find, string replace, string path) =>
        Assert.Equal([(Field, path)], Diagnostics(Edit(find, replace)));

    [Fact]
    public void FR465_4_105_job_type_agent_run_written_out_is_allowed() =>
        Assert.Empty(Diagnostics(Edit("tools: [lookup] }", "tools: [lookup], job_type: agent.run }")));

    /// <summary>The definition validator requires each binding's own unique job type (D-0.7.0-42), so a binding's job type
    /// isn't a user-pack field; the pack source decides its values (FR-464).</summary>
    [Fact]
    public void FR465_4_105_an_agents_binding_job_type_is_left_to_the_definition_validator() =>
        Assert.Empty(Diagnostics(Edit("job_type: triage.editor", "job_type: triage.critic")));

    [Fact]
    public void FR465_4_105_on_invalid_max_attempts_over_5_is_DEF_USER_PACK_LIMIT()
    {
        Assert.Empty(Diagnostics(Edit("max_attempts: 3", "max_attempts: 5")));
        Assert.Equal([(Limit, "stages[0].on_invalid.max_attempts")], Diagnostics(Edit("max_attempts: 3", "max_attempts: 6")));
    }

    [Fact]
    public void FR465_4_105_limits_revisions_over_20_is_DEF_USER_PACK_LIMIT()
    {
        Assert.Empty(Diagnostics(Edit("start: [draft]\n", "start: [draft]\nlimits: { revisions: 20, then: fail }\n")));
        Assert.Equal([(Limit, "limits.revisions")], Diagnostics(Edit("start: [draft]\n", "start: [draft]\nlimits: { revisions: 21, then: fail }\n")));
    }

    [Fact]
    public void FR465_4_105_map_conversation_and_binding_limits_are_DEF_USER_PACK_LIMIT()
    {
        var definition = Parse(PipelineYaml);
        var ok = definition.Stages[0] with
        {
            Map = new MapDefinition("brief.items", "writer", null) { MaxItems = 200, MaxParallel = 8 },
            Conversation = new ConversationDefinition([], "a") { TurnLimit = 40 },
        };
        var over = ok with
        {
            Map = ok.Map! with { MaxItems = 201, MaxParallel = 9 },
            Conversation = ok.Conversation! with { TurnLimit = 41 },
            Agents = [ok.Agents[0] with { OnInvalid = new OnInvalidPolicy(true, 6, InvalidOutcome.Fail) }],
        };

        Assert.Empty(UserPackDefinitionRules.Validate(definition with { Stages = [ok, .. definition.Stages.Skip(1)] }, Scope));
        Assert.Equal(
            [
                (Limit, "stages[0].map.max_items"), (Limit, "stages[0].map.max_parallel"),
                (Limit, "stages[0].conversation.max_turns"), (Limit, "stages[0].agents[0].on_invalid.max_attempts"),
            ],
            UserPackDefinitionRules.Validate(definition with { Stages = [over, .. definition.Stages.Skip(1)] }, Scope).Select(e => (e.Code, e.Path)));
    }

    [Fact]
    public void FR465_4_105_a_map_left_at_the_engine_default_of_1000_items_is_over_the_user_pack_limit()
    {
        var definition = Parse(PipelineYaml);
        var stage = definition.Stages[0] with { Map = new MapDefinition("brief.items", "writer", null) };

        Assert.Equal([(Limit, "stages[0].map.max_items")],
            UserPackDefinitionRules.Validate(definition with { Stages = [stage, .. definition.Stages.Skip(1)] }, Scope).Select(e => (e.Code, e.Path)));
    }

    [Fact]
    public void FR465_4_105_more_than_60_stages_counting_branch_stages_is_DEF_USER_PACK_LIMIT()
    {
        var definition = Parse(PipelineYaml);
        var branchStages = Enumerable.Range(0, 29).Select(i => new StageDefinition { Id = $"b{i}", Status = "draft" }).ToList();

        // 3 top-level stages + the group + 2 × 28 branch stages = 60; 2 × 29 = 62.
        StageDefinition Group(int perBranch) => new()
        {
            Id = "group",
            Status = "draft",
            Parallel = new ParallelDefinition([branchStages.Take(perBranch).ToList(), branchStages.Take(perBranch).Select(s => s with { Id = s.Id + "x" }).ToList()]),
        };

        Assert.Empty(UserPackDefinitionRules.Validate(definition with { Stages = [.. definition.Stages, Group(28)] }, Scope));
        Assert.Equal([(Limit, "stages")], UserPackDefinitionRules.Validate(definition with { Stages = [.. definition.Stages, Group(29)] }, Scope).Select(e => (e.Code, e.Path)));
    }

    [Fact]
    public void FR465_the_four_codes_are_in_the_definition_code_table()
    {
        Assert.Contains("DEF_USER_PACK_CODE", DefinitionErrorCodes.All);
        Assert.Contains("DEF_USER_PACK_REFERENCE", DefinitionErrorCodes.All);
        Assert.Contains("DEF_USER_PACK_FIELD", DefinitionErrorCodes.All);
        Assert.Contains("DEF_USER_PACK_LIMIT", DefinitionErrorCodes.All);
    }

    [Fact]
    public void FR465_FR464_official_names_come_from_the_merged_catalog()
    {
        var names = OfficialPackNames.From(new PackCatalog { Guards = ["g.a"], Handlers = ["h.a"], Tools = ["t.a"] }, ["coach"]);

        Assert.Equal(["g.a"], names.Guards);
        Assert.Equal(["h.a"], names.Handlers);
        Assert.Equal(["t.a"], names.Tools);
        Assert.Equal(["coach"], names.PipelineIds);
    }
}
