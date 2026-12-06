using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using static Tevrin.Engine.Tests.Pipelines.DefinitionYaml;

namespace Tevrin.Engine.Tests.Pipelines;

/// <summary>
/// FR-509 (1.0.0, §4.120): <c>inputs:</c> on guard and handler references. The loader reads every source form, the
/// canonical JSON writes them in the YAML's shape (and reads back), and the validator reports bad names, sources and
/// references (<c>DEF_PARSE</c>, <c>DEF_UNKNOWN_ARTIFACT</c>) and inputs a place can't supply (<c>DEF_RULE_INPUT</c>).
/// </summary>
public class DeclaredInputsDefinitionTests
{
    private static string Yaml => Fixtures.Read(FixtureInputsPack.DefinitionName);

    private static string EditFixture(string find, string replace)
    {
        Assert.Contains(find, Yaml, StringComparison.Ordinal);
        return Yaml.Replace(find, replace, StringComparison.Ordinal);
    }

    private static List<(string Code, string Path)> FixtureErrors(string yaml) => Errors(yaml, FixtureInputsPack.Catalog);

    /// <summary>Canonical JSON written with <c>'</c> for <c>"</c>.</summary>
    private static string Json(string quoted) => quoted.Replace('\'', '"');

    [Fact]
    public void FR509_the_fixture_is_valid_and_reads_every_input_kind()
    {
        Assert.Empty(FixtureErrors(Yaml));
        var definition = Fixtures.Load(FixtureInputsPack.DefinitionName);
        var (screen, summarise) = (definition.Stages[0], definition.Stages[1]);

        Assert.Equal(FixtureInputsPack.ScreenHandler, screen.Handler);
        Assert.Equal(StageKind.Code, screen.Kind);
        var handler = screen.HandlerInputs!.Entries;
        Assert.Equal(["posting", "profile", "earlier", "scores", "run", "now"], handler.Select(i => i.Name));
        Assert.Equal(new DeclaredInput("posting", DeclaredInputKind.Artifact) { Artifact = "posting" }, handler[0]);
        Assert.Equal(
            new DeclaredInput("profile", DeclaredInputKind.Artifact) { Artifact = "fixture_profile", Version = InputVersion.Pinned, Optional = true },
            handler[1]);
        Assert.Equal(DeclaredInputKind.FromRuns, handler[2].Kind);
        Assert.Equal(
            new RunsInputDefinition("fixture-inputs", "screening", "30d"),
            handler[2].FromRuns);
        Assert.Equal(
            [DeclaredInputKind.Outcomes, DeclaredInputKind.Run, DeclaredInputKind.Now],
            handler.Skip(3).Select(i => i.Kind));

        var guard = Assert.IsType<GuardRequirement>(screen.Requires[1]);
        Assert.Equal((FixtureInputsPack.PostingTitledGuard, "posting"), (guard.Guard, Assert.Single(guard.Inputs!.Entries).Name));
        var veto = Assert.Single(screen.Veto);
        Assert.Equal(["profile", "screening"], veto.Inputs!.Entries.Select(i => i.Name));
        Assert.Equal(DeclaredInputKind.Output, veto.Inputs.Entries[1].Kind);

        Assert.Equal(
            [
                new DeclaredInput("screenings", DeclaredInputKind.Artifact) { Artifact = "screening", Version = InputVersion.All },
                new DeclaredInput("warnings", DeclaredInputKind.ValidatorWarnings) { Artifact = "screening" },
            ],
            summarise.HandlerInputs!.Entries);
    }

    [Fact]
    public void FR509_the_registry_loads_the_fixture_pack()
    {
        var registry = new PipelineRegistry([new FixtureInputsPack()], [], []);

        Assert.True(registry.IsValid, string.Join(" | ", registry.Errors.Select(e => e.Error.ToString())));
        Assert.True(registry.TryGet(FixtureInputsPack.PipelineId, out _));
    }

    [Fact]
    public void FR509_the_canonical_json_writes_inputs_in_the_yaml_shape_and_reads_back()
    {
        var definition = Fixtures.Load(FixtureInputsPack.DefinitionName);
        var json = DefinitionHash.CanonicalJson(definition);

        Assert.Contains(
            Json("'handler':{'inputs':{'earlier':{'from_runs':{'artifact':'screening','pipeline':'fixture-inputs','status':'completed','window':'30d'}},'now':'now','posting':{'artifact':'posting','version':'current'},'profile':{'artifact':'fixture_profile','optional':true,'version':'pinned'},'run':'run','scores':'outcomes'},'name':'fixture-inputs.screen'}"),
            json,
            StringComparison.Ordinal);
        Assert.Contains(Json("'guard':'fixture-inputs.posting-titled','inputs':{'posting':{'artifact':'posting','version':'current'}}"), json, StringComparison.Ordinal);
        Assert.Contains(Json("'warnings':{'validator_warnings':'screening'}"), json, StringComparison.Ordinal);

        var reread = PipelineDefinitionLoader.Parse(json);
        Assert.Empty(reread.Errors);
        Assert.Equal(json, DefinitionHash.CanonicalJson(reread.Definition!));
    }

    [Fact]
    public void FR509_a_handler_mapping_without_inputs_hashes_as_the_plain_name()
    {
        var plain = Fixtures.Load(FixtureInputsPack.DefinitionName);
        var mapped = PipelineDefinitionLoader.Parse(EditFixture(
            "    handler:\n      name: fixture-inputs.summarise\n      inputs:\n        screenings: { artifact: screening, version: all }\n        warnings: { validator_warnings: screening }\n",
            "    handler: { name: fixture-inputs.summarise }\n")).Definition!;
        var named = PipelineDefinitionLoader.Parse(EditFixture(
            "    handler:\n      name: fixture-inputs.summarise\n      inputs:\n        screenings: { artifact: screening, version: all }\n        warnings: { validator_warnings: screening }\n",
            "    handler: fixture-inputs.summarise\n")).Definition!;

        Assert.Null(mapped.Stages[1].HandlerInputs);
        Assert.Equal(DefinitionHash.Compute(named), DefinitionHash.Compute(mapped));
        Assert.NotEqual(DefinitionHash.Compute(plain), DefinitionHash.Compute(named));
    }

    [Fact]
    public void FR509_inputs_on_validate_stop_disagreement_map_and_reduce_are_read()
    {
        var validate = PipelineDefinitionLoader.Parse(Edit(
            "      - { guard: fixture.report-consistent }",
            "      - { guard: fixture.report-consistent, inputs: { draft: { artifact: draft }, checked: output } }")).Definition!;
        Assert.Equal(["draft", "checked"], validate.Stages[1].Validate[0].Inputs!.Entries.Select(i => i.Name));

        var stop = new ConversationStop("p.done", null) { Inputs = new DeclaredInputs([new DeclaredInput("t", DeclaredInputKind.Output)]) };
        var parsed = PipelineDefinitionLoader.Parse("""
            pipeline: p
            version: 1
            title: P
            stages:
              - id: s
                title: S
                status: active
                conversation:
                  participants: [{ agent: a, role: x }, { agent: b, role: y }]
                  opener: x
                  stop: { guard: p.done, inputs: { t: output } }
                map: { over: list.items, handler: { name: p.item, inputs: { at: now } } }
                reduce: { handler: { name: p.reduce, inputs: { scores: outcomes } } }
                aggregate: { from: s, disagreement: { guard: p.spread, inputs: { branches: aggregate } } }
            """);
        Assert.Empty(parsed.Errors);
        var stage = parsed.Definition!.Stages[0];
        Assert.Equal(stop.Inputs.Entries, stage.Conversation!.Stop!.Inputs!.Entries);
        Assert.Equal(("p.item", DeclaredInputKind.Now), (stage.Map!.Handler, stage.Map.HandlerInputs!.Entries[0].Kind));
        Assert.Equal(("p.reduce", DeclaredInputKind.Outcomes), (stage.Reduce!.Handler, stage.Reduce.HandlerInputs!.Entries[0].Kind));
        Assert.Equal(("p.spread", DeclaredInputKind.Aggregate), (stage.Aggregate!.DisagreementGuard, stage.Aggregate.DisagreementInputs!.Entries[0].Kind));
    }

    public static TheoryData<string, string, string, string> Diagnostics => new()
    {
        // An artifact input must name a declared artifact.
        { "          posting: { artifact: posting }\n    handler:", "          posting: { artifact: nope }\n    handler:", "DEF_UNKNOWN_ARTIFACT", "stages[0].requires[1].inputs.posting.artifact" },
        { "warnings: { validator_warnings: screening }", "warnings: { validator_warnings: nope }", "DEF_UNKNOWN_ARTIFACT", "stages[1].handler.inputs.warnings.validator_warnings" },

        // Version modes, names and sources.
        { "version: pinned, optional: true }\n        earlier", "version: latest, optional: true }\n        earlier", "DEF_PARSE", "stages[0].handler.inputs.profile.version" },
        { "scores: outcomes", "Scores: outcomes", "DEF_PARSE", "stages[0].handler.inputs.Scores" },
        { "now: now", "now: later", "DEF_PARSE", "stages[0].handler.inputs.now" },
        { "        posting: { artifact: posting }\n        profile", "        posting: { artifact: posting, validator_warnings: posting }\n        profile", "DEF_PARSE", "stages[0].handler.inputs.posting" },
        { "window: 30d } }", "window: 30d }, version: all }", "DEF_PARSE", "stages[0].handler.inputs.earlier.version" },
        { "window: 30d", "window: soon", "DEF_PARSE", "stages[0].handler.inputs.earlier.from_runs.window" },
        { "      name: fixture-inputs.summarise\n", string.Empty, "DEF_PARSE", "stages[1].handler.name" },

        // Inputs a place can't supply.
        { "          posting: { artifact: posting }\n    handler:", "          posting: output\n    handler:", "DEF_RULE_INPUT", "stages[0].requires[1].inputs.posting" },
        { "warnings: { validator_warnings: screening }", "warnings: output", "DEF_RULE_INPUT", "stages[1].handler.inputs.warnings" },
        { "scores: outcomes", "scores: aggregate", "DEF_RULE_INPUT", "stages[0].handler.inputs.scores" },
        { "screenings: { artifact: screening, version: all }", "screenings: { artifact: screening, version: pinned }", "DEF_RULE_INPUT", "stages[1].handler.inputs.screenings" },
        { "screenings: { artifact: screening, version: all }", "screenings: { artifact: screening, version: all, optional: true }", "DEF_RULE_INPUT", "stages[1].handler.inputs.screenings" },
    };

    [Theory]
    [MemberData(nameof(Diagnostics))]
    public void FR509_validator_reports_bad_declarations(string find, string replace, string code, string path) =>
        Assert.Contains((code, path), FixtureErrors(EditFixture(find, replace)));

    [Fact]
    public void FR509_only_a_guard_or_handler_declares_inputs()
    {
        var errors = FixtureErrors(EditFixture(
            "      - guard: fixture-inputs.profile-veto\n",
            "      - agent: screener\n"));

        Assert.Contains(("DEF_PARSE", "stages[0].veto[0].inputs"), errors);
    }

    [Fact]
    public void FR509_a_loop_requires_guard_cant_declare_inputs_yet()
    {
        var yaml = Edit(
            "    on_invalid: { retry_with_feedback: true, max_attempts: 3, then: escalate }\n",
            "    on_invalid: { retry_with_feedback: true, max_attempts: 3, then: escalate }\n"
            + "    loop: { to: draft, max_iterations: { setting: redraft_cycles }, requires: [{ guard: fixture.report-consistent, inputs: { r: run } }] }\n");

        Assert.Contains(("DEF_RULE_INPUT", "stages[1].loop.requires[0].inputs"), Errors(yaml));
    }

    [Fact]
    public void FR509_an_empty_inputs_mapping_declares_none_and_keeps_the_hash()
    {
        var named = PipelineDefinitionLoader.Parse(EditFixture(
            "    handler:\n      name: fixture-inputs.summarise\n      inputs:\n        screenings: { artifact: screening, version: all }\n        warnings: { validator_warnings: screening }\n",
            "    handler: fixture-inputs.summarise\n")).Definition!;
        var empty = PipelineDefinitionLoader.Parse(EditFixture(
            "    handler:\n      name: fixture-inputs.summarise\n      inputs:\n        screenings: { artifact: screening, version: all }\n        warnings: { validator_warnings: screening }\n",
            "    handler: { name: fixture-inputs.summarise, inputs: {} }\n"));
        var guard = PipelineDefinitionLoader.Parse(EditFixture(
            "      - guard: fixture-inputs.posting-titled\n        inputs:\n          posting: { artifact: posting }\n",
            "      - { guard: fixture-inputs.posting-titled, inputs: {} }\n")).Definition!;

        Assert.Empty(empty.Errors);
        Assert.Null(empty.Definition!.Stages[1].HandlerInputs);
        Assert.Equal(DefinitionHash.Compute(named), DefinitionHash.Compute(empty.Definition));
        Assert.Null(Assert.IsType<GuardRequirement>(guard.Stages[0].Requires[1]).Inputs);
        Assert.DoesNotContain("\"inputs\":{}", DefinitionHash.CanonicalJson(guard), StringComparison.Ordinal);
    }

    [Fact]
    public void FR509_DEF_RULE_INPUT_is_a_definition_code()
    {
        Assert.Equal("DEF_RULE_INPUT", DefinitionErrorCodes.RuleInput);
        Assert.Contains(DefinitionErrorCodes.RuleInput, DefinitionErrorCodes.All);
    }

    [Fact]
    public void FR509_DEF_RULE_INPUT_rules_by_place()
    {
        var definition = Fixtures.Load(FixtureInputsPack.DefinitionName);
        var stage = definition.Stages[0];
        var output = new DeclaredInput("o", DeclaredInputKind.Output);

        Assert.NotNull(DeclaredInputRules.Problem(InputPlace.Requires, output, stage, definition));
        Assert.NotNull(DeclaredInputRules.Problem(InputPlace.Handler, output, stage, definition));
        Assert.NotNull(DeclaredInputRules.Problem(InputPlace.MapHandler, output, stage, definition));
        Assert.NotNull(DeclaredInputRules.Problem(InputPlace.ReduceHandler, output, stage, definition));
        foreach (var place in new[] { InputPlace.Validate, InputPlace.Veto, InputPlace.Stop, InputPlace.Disagreement })
        {
            Assert.Null(DeclaredInputRules.Problem(place, output, stage, definition));
        }

        var pinned = new DeclaredInput("p", DeclaredInputKind.Artifact) { Artifact = "fixture_profile", Version = InputVersion.Pinned };
        Assert.Null(DeclaredInputRules.Problem(InputPlace.Veto, pinned, stage, definition));
        Assert.NotNull(DeclaredInputRules.Problem(InputPlace.Veto, pinned with { Artifact = "posting" }, stage, definition));
        Assert.NotNull(DeclaredInputRules.Problem(InputPlace.Handler, new DeclaredInput("a", DeclaredInputKind.Aggregate), stage, definition));
    }
}
