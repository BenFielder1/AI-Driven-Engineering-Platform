using System.IO.Compression;
using System.Text;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Tests;

/// <summary>
/// FR-623 (1.1.0) acceptance: given an official pack folder, when its files are zipped, then the import reader
/// (<see cref="PackArchive.ReadZip"/>, <see cref="PackImportReader.Read"/>) parses them with no problems, and planning
/// and compiling them as a user pack (<see cref="PackImportPlanner"/>, <see cref="UserPackCompiler"/>) reports only the
/// pack's built-ins (<c>DEF_USER_PACK_CODE</c>: a user pack can't name compiled code, FR-622) and its reserved ids (its
/// official pipeline ids, and the <c>&lt;pack&gt;.&lt;agent&gt;</c> prompt templates its pipelines name, the registry names
/// of <c>agents/&lt;agent&gt;.md</c>), each listed exactly. One more kind is listed for forecasting: its Polymarket data
/// sources take their base from a secret and map their failures to their own error codes, which only an official pack's
/// data source may do. Anything else would be a difference between the official and the user pack format.
/// </summary>
public class PackFormatImportTests
{
    public static TheoryData<string> Packs() => [.. PackFolders.IdsIn(typeof(OfficialPacks).Assembly)];

    [Theory]
    [MemberData(nameof(Packs))]
    public void FR623_the_zipped_folder_reads_with_no_problems_and_plans_with_only_its_listed_ones(string id)
    {
        var (import, plan) = ImportZip(id);

        Assert.Empty(import.Problems.Select(p => $"{p.Path}: {p.Message}"));
        Assert.Equal(Expected[id].Plan.Order(StringComparer.Ordinal), plan.Problems.Select(p => $"{p.Path} {string.Join(' ', p.Message.Split(": ").Take(2))}").Order(StringComparer.Ordinal));
        Assert.Empty(plan.LimitErrors.Select(e => e.Message));
        Assert.Empty(plan.Replaced);
    }

    [Theory]
    [MemberData(nameof(Packs))]
    public void FR623_compiled_as_a_user_pack_only_its_built_ins_and_reserved_ids_are_problems(string id)
    {
        var (_, plan) = ImportZip(id);

        var compilation = UserPackCompiler.Compile(plan.Merged, slug: null, OfficialNames(), TestContext.Current.CancellationToken);

        Assert.Equal(Expected[id].Compile.Order(StringComparer.Ordinal), compilation.Diagnostics.Select(Describe).Order(StringComparer.Ordinal));
        Assert.Equal(
            Expected[id].Plan.Select(p => "rules." + p.Split(' ')[0]["rules/".Length..^".rule.yaml".Length]).Distinct().Order(StringComparer.Ordinal),
            compilation.RuleDiagnostics.Select(d => "rules." + d.Rule).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FR623_the_careers_folder_has_its_agents_with_titles_and_descriptions_schemas_rules_and_pipelines()
    {
        var (import, plan) = ImportZip("careers");

        Assert.Equal(
            ["cover-letter-writer", "cv-tailor", "digest-writer", "fact-checker", "fit-scorer", "job-scout"],
            import.Agents.Select(a => a.Key).Order(StringComparer.Ordinal));
        Assert.All(import.Agents, a => Assert.False(string.IsNullOrWhiteSpace(a.Title) || string.IsNullOrWhiteSpace(a.Description), a.Key));
        Assert.Equal(["job-application", "job-digest"], import.Pipelines.Select(p => p.Key));
        Assert.Equal(["Job application", "Job applications digest"], import.Pipelines.Select(p => p.Title));
        Assert.Equal(10, import.Rules.Count);
        Assert.Equal(14, plan.Merged.Artifacts.Count);
        Assert.Equal(
            ["application_pack", "digest"],
            plan.Merged.Artifacts.Where(a => a.Format == UserPackArtifactFormat.Markdown).Select(a => a.Key));
    }

    [Fact]
    public void FR623_a_user_pack_naming_an_official_built_in_still_gets_DEF_USER_PACK_CODE()
    {
        var (_, plan) = ImportZip("markets");
        var official = OfficialNames();
        Assert.Contains("markets.case-grounding", official.Guards);

        var compilation = UserPackCompiler.Compile(plan.Merged, slug: null, official, TestContext.Current.CancellationToken);


        var codes = compilation.Diagnostics.Where(d => d.Message.Contains("'markets.case-grounding'", StringComparison.Ordinal)).ToList();
        Assert.Equal(5, codes.Count);
        Assert.All(codes, d => Assert.Equal(DefinitionErrorCodes.UserPackCode, d.Code));
        Assert.All(codes, d => Assert.Contains("an official pack's guard", d.Message, StringComparison.Ordinal));
    }

    /// <summary>A compile diagnostic as <c>pipeline code path name</c>, the name being the id its message quotes.</summary>
    private static string Describe(UserPackDiagnostic d) =>
        $"{d.Pipeline} {d.Code} {d.Path} {System.Text.RegularExpressions.Regex.Match(d.Message, "'([a-z][a-z0-9_.-]*)'").Groups[1].Value}";

    /// <summary>
    /// Each official pack's problems, listed exactly. <c>Compile</c>: compiled as a user pack, as <c>pipeline code path
    /// name</c>: its reserved ids (each official pipeline id, and each <c>&lt;pack&gt;.&lt;agent&gt;</c> prompt its pipelines
    /// name, reported as an unknown prompt and as an agent the pack doesn't own) and its built-ins (FR-622,
    /// <c>DEF_USER_PACK_CODE</c>). <c>Plan</c>: the import plan's, as <c>file field code</c>.
    /// </summary>
    private static readonly Dictionary<string, (string[] Compile, string[] Plan)> Expected = new(StringComparer.Ordinal)
    {
        ["careers"] = (
        [
            // Reserved ids: the official pipeline ids and the <pack>.<agent> prompts.
            "job-application DEF_UNKNOWN_PROMPT stages[0].agent.prompt careers.job-scout",
            "job-application DEF_UNKNOWN_PROMPT stages[1].agent.prompt careers.fit-scorer",
            "job-application DEF_UNKNOWN_PROMPT stages[3].agent.prompt careers.cv-tailor",
            "job-application DEF_UNKNOWN_PROMPT stages[3].agents[0].prompt careers.fact-checker",
            "job-application DEF_UNKNOWN_PROMPT stages[4].agent.prompt careers.cover-letter-writer",
            "job-application DEF_UNKNOWN_PROMPT stages[4].agents[0].prompt careers.fact-checker",
            "job-application DEF_USER_PACK_REFERENCE pipeline job-application",
            "job-application DEF_USER_PACK_REFERENCE stages[0].agent.prompt careers.job-scout",
            "job-application DEF_USER_PACK_REFERENCE stages[1].agent.prompt careers.fit-scorer",
            "job-application DEF_USER_PACK_REFERENCE stages[3].agent.prompt careers.cv-tailor",
            "job-application DEF_USER_PACK_REFERENCE stages[3].agents[0].prompt careers.fact-checker",
            "job-application DEF_USER_PACK_REFERENCE stages[4].agent.prompt careers.cover-letter-writer",
            "job-application DEF_USER_PACK_REFERENCE stages[4].agents[0].prompt careers.fact-checker",
            "job-digest DEF_UNKNOWN_PROMPT stages[1].agent.prompt careers.digest-writer",
            "job-digest DEF_USER_PACK_REFERENCE pipeline job-digest",
            "job-digest DEF_USER_PACK_REFERENCE stages[1].agent.prompt careers.digest-writer",
        ],
        []),
        ["coach"] = (
        [
            // Reserved ids: the official pipeline ids and the <pack>.<agent> prompts.
            "impulse-coach DEF_UNKNOWN_PROMPT stages[0].agent.prompt coach.performance-analyst",
            "impulse-coach DEF_UNKNOWN_PROMPT stages[1].agent.prompt coach.programme-planner",
            "impulse-coach DEF_UNKNOWN_PROMPT stages[3].agent.prompt coach.coach-voice",
            "impulse-coach DEF_USER_PACK_REFERENCE pipeline impulse-coach",
            "impulse-coach DEF_USER_PACK_REFERENCE stages[0].agent.prompt coach.performance-analyst",
            "impulse-coach DEF_USER_PACK_REFERENCE stages[1].agent.prompt coach.programme-planner",
            "impulse-coach DEF_USER_PACK_REFERENCE stages[3].agent.prompt coach.coach-voice",
            // Built-ins (FR-622).
            "impulse-coach DEF_USER_PACK_CODE stages[1].validate[0].guard coach.velocity-load-rules",
        ],
        []),
        ["forecasting"] = (
        [
            // Reserved ids: the official pipeline ids and the <pack>.<agent> prompts.
            "forecast DEF_UNKNOWN_PROMPT stages[2].agent.prompt forecasting.news-analyst",
            "forecast DEF_UNKNOWN_PROMPT stages[3].agent.prompt forecasting.forecaster",
            "forecast DEF_UNKNOWN_PROMPT stages[3].agents[0].prompt forecasting.forecaster-base-rate",
            "forecast DEF_UNKNOWN_PROMPT stages[3].agents[1].prompt forecasting.forecaster-news",
            "forecast DEF_UNKNOWN_PROMPT stages[3].agents[2].prompt forecasting.forecaster-skeptic",
            "forecast DEF_UNKNOWN_PROMPT stages[5].agent.prompt forecasting.desk-writer",
            "forecast DEF_USER_PACK_REFERENCE pipeline forecast",
            "forecast DEF_USER_PACK_REFERENCE stages[2].agent.prompt forecasting.news-analyst",
            "forecast DEF_USER_PACK_REFERENCE stages[3].agent.prompt forecasting.forecaster",
            "forecast DEF_USER_PACK_REFERENCE stages[3].agents[0].prompt forecasting.forecaster-base-rate",
            "forecast DEF_USER_PACK_REFERENCE stages[3].agents[1].prompt forecasting.forecaster-news",
            "forecast DEF_USER_PACK_REFERENCE stages[3].agents[2].prompt forecasting.forecaster-skeptic",
            "forecast DEF_USER_PACK_REFERENCE stages[5].agent.prompt forecasting.desk-writer",
            "forecast-calibration DEF_UNKNOWN_PROMPT stages[1].agent.prompt forecasting.calibration-writer",
            "forecast-calibration DEF_USER_PACK_REFERENCE pipeline forecast-calibration",
            "forecast-calibration DEF_USER_PACK_REFERENCE stages[1].agent.prompt forecasting.calibration-writer",
            // Built-ins (FR-622).
            "forecast DEF_USER_PACK_CODE stages[6].handler forecasting.resolve",
            // The official data sources below, as inputs.
            "forecast DEF_RULE_INPUT stages[0].compute.inputs.source market-snapshot",
            "forecast DEF_RULE_INPUT stages[1].compute.inputs.source market-price",
        ],
        [
            // The Polymarket data sources' official-only fields: a base from secret("BASE_URL") and error_codes.
            "rules/polymarket-market.rule.yaml definition.base DEF_USER_PACK_FIELD",
            "rules/polymarket-market.rule.yaml definition.error_codes DEF_USER_PACK_FIELD",
            "rules/polymarket-price.rule.yaml definition.base DEF_USER_PACK_FIELD",
            "rules/polymarket-price.rule.yaml definition.error_codes DEF_USER_PACK_FIELD",
        ]),
        ["markets"] = (
        [
            // Reserved ids: the official pipeline ids and the <pack>.<agent> prompts.
            "market-research DEF_UNKNOWN_PROMPT stages[1].agent.prompt markets.scanner",
            "market-research DEF_UNKNOWN_PROMPT stages[2].parallel.branches[0][0].agent.prompt markets.bull-analyst",
            "market-research DEF_UNKNOWN_PROMPT stages[2].parallel.branches[1][0].agent.prompt markets.bear-analyst",
            "market-research DEF_UNKNOWN_PROMPT stages[3].parallel.branches[0][0].agent.prompt markets.rebuttal",
            "market-research DEF_UNKNOWN_PROMPT stages[3].parallel.branches[1][0].agent.prompt markets.rebuttal",
            "market-research DEF_UNKNOWN_PROMPT stages[4].agent.prompt markets.portfolio-manager",
            "market-research DEF_UNKNOWN_PROMPT stages[4].agents[0].prompt markets.risk-manager",
            "market-research DEF_UNKNOWN_PROMPT stages[8].agent.prompt markets.post-mortem",
            "market-research DEF_USER_PACK_REFERENCE pipeline market-research",
            "market-research DEF_USER_PACK_REFERENCE stages[1].agent.prompt markets.scanner",
            "market-research DEF_USER_PACK_REFERENCE stages[2].parallel.branches[0][0].agent.prompt markets.bull-analyst",
            "market-research DEF_USER_PACK_REFERENCE stages[2].parallel.branches[1][0].agent.prompt markets.bear-analyst",
            "market-research DEF_USER_PACK_REFERENCE stages[3].parallel.branches[0][0].agent.prompt markets.rebuttal",
            "market-research DEF_USER_PACK_REFERENCE stages[3].parallel.branches[1][0].agent.prompt markets.rebuttal",
            "market-research DEF_USER_PACK_REFERENCE stages[4].agent.prompt markets.portfolio-manager",
            "market-research DEF_USER_PACK_REFERENCE stages[4].agents[0].prompt markets.risk-manager",
            "market-research DEF_USER_PACK_REFERENCE stages[8].agent.prompt markets.post-mortem",
            // Built-ins (FR-622).
            "market-research DEF_USER_PACK_CODE stages[0].handler markets.price-snapshot",
            "market-research DEF_USER_PACK_CODE stages[1].validate[0].guard markets.case-grounding",
            "market-research DEF_USER_PACK_CODE stages[2].parallel.branches[0][0].validate[0].guard markets.case-grounding",
            "market-research DEF_USER_PACK_CODE stages[2].parallel.branches[1][0].validate[0].guard markets.case-grounding",
            "market-research DEF_USER_PACK_CODE stages[3].parallel.branches[0][0].validate[0].guard markets.case-grounding",
            "market-research DEF_USER_PACK_CODE stages[3].parallel.branches[1][0].validate[0].guard markets.case-grounding",
            "market-research DEF_USER_PACK_CODE stages[7].handler markets.grade",
        ],
        []),
        ["studio"] = (
        [
            // Reserved ids: the official pipeline ids and the <pack>.<agent> prompts.
            "content-studio DEF_UNKNOWN_PROMPT stages[0].agent.prompt studio.topic-scout",
            "content-studio DEF_UNKNOWN_PROMPT stages[1].agent.prompt studio.researcher",
            "content-studio DEF_UNKNOWN_PROMPT stages[2].agent.prompt studio.script-writer",
            "content-studio DEF_UNKNOWN_PROMPT stages[2].agents[0].prompt studio.script-fact-checker",
            "content-studio DEF_UNKNOWN_PROMPT stages[3].agent.prompt studio.editor",
            "content-studio DEF_UNKNOWN_PROMPT stages[4].agent.prompt studio.packager",
            "content-studio DEF_USER_PACK_REFERENCE pipeline content-studio",
            "content-studio DEF_USER_PACK_REFERENCE stages[0].agent.prompt studio.topic-scout",
            "content-studio DEF_USER_PACK_REFERENCE stages[1].agent.prompt studio.researcher",
            "content-studio DEF_USER_PACK_REFERENCE stages[2].agent.prompt studio.script-writer",
            "content-studio DEF_USER_PACK_REFERENCE stages[2].agents[0].prompt studio.script-fact-checker",
            "content-studio DEF_USER_PACK_REFERENCE stages[3].agent.prompt studio.editor",
            "content-studio DEF_USER_PACK_REFERENCE stages[4].agent.prompt studio.packager",
        ],
        []),
    };

    /// <summary>Pack <paramref name="id"/>'s folder zipped in memory, read back by the import reader and planned into an
    /// empty pack.</summary>
    internal static (PackImport Import, PackImportPlan Plan) ImportZip(string id)
    {
        var pack = OfficialPacks.Discover().Single(p => p.Id == id);
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in pack.PackFiles())
            {
                using var entry = archive.CreateEntry(file.Path).Open();
                entry.Write(Encoding.UTF8.GetBytes(file.Text));
            }
        }

        var import = PackImportReader.Read(PackArchive.ReadZip(id + ".zip", zip.ToArray()));
        return (import, PackImportPlanner.Plan(UserPackContent.Empty, import, TestContext.Current.CancellationToken));
    }

    /// <summary>The names every official pack registers, as the host gives a user pack's compiler.</summary>
    private static OfficialPackNames OfficialNames()
    {
        var registry = new PipelineRegistry(OfficialPacks.Discover(), [], Array.Empty<JobHandlerRegistration>());
        return new OfficialPackNames
        {
            PipelineIds = [.. registry.Definitions.Where(d => d.Definition is not null).Select(d => d.Definition!.Pipeline)],
            Guards = [.. registry.Packs.SelectMany(p => p.Guards)],
            Handlers = [.. registry.Packs.SelectMany(p => p.Handlers)],
            Tools = [.. registry.Packs.SelectMany(p => p.Tools)],
        };
    }
}
