using System.Text.Json;
using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;

namespace Tevrin.Pack.Careers.Tests;

/// <summary>
/// FR-518 (1.0.0, §4.121's parity rule): how the careers tests invoke the units that became rules. Only the invocation
/// changed: a test that built a guard or handler over a fake <see cref="ICareersInputsSource"/> builds the rule's guard or
/// handler here over the same fake (<see cref="Guard"/>, <see cref="Handler"/>), and a test that called the pure function
/// calls its form here with the same values (<see cref="MasterCvValid"/>, <see cref="FitEvidence"/>, <see cref="FitScore"/>,
/// <see cref="FitBand"/>, <see cref="FitThreshold"/>, <see cref="Track"/>). The rules are the pack's embedded rule files,
/// loaded as the registry loads them (their examples run); they run as the engine runs them (<see cref="CheckRuleGuard"/>,
/// <see cref="ComputeStageHandler"/>) over the inputs they declare, built as the engine builds them
/// (<see cref="DeclaredInputValues.Build"/>): an artifact input is the fake's content for the key (parsed as JSON), the
/// <c>output</c> input the stage output fact's content, and <c>run</c> the context's run id. A missing required input fails
/// a handler with <c>SOURCE_ARTIFACT_MISSING</c>, as the engine fails the stage.
/// </summary>
internal static class CareersRuleHarness
{
    /// <summary>The <c>run.startedAt</c> a rule reads.</summary>
    public static readonly DateTimeOffset RunStartedAt = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    private static readonly PackRuleSet Rules = Load();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The pack's rule <paramref name="key"/>.</summary>
    public static RuleDefinition Rule(string key) =>
        Rules.Find(key) ?? throw new InvalidOperationException($"The careers pack has no valid rule '{key}': {Rules.Invalid.GetValueOrDefault(key)}");

    /// <summary>The check rule <paramref name="key"/> as a guard reading <paramref name="inputs"/>.</summary>
    public static IGuard Guard(string key, ICareersInputsSource inputs) => new RuleGuard((CheckRule)Rule(key), inputs);

    /// <summary>The computation <paramref name="key"/> as a stage handler reading <paramref name="inputs"/>.</summary>
    public static IStageHandler Handler(string key, ICareersInputsSource inputs) => new RuleHandler((ComputeRule)Rule(key), inputs);

    /// <summary><c>master-cv-valid</c>'s findings for a master CV (JSON) and contact details.</summary>
    public static IReadOnlyList<string> MasterCvValid(string masterCv, CandidateContact contact) =>
        Findings(CareersRules.MasterCvValid, new JsonObject { ["cv"] = JsonNode.Parse(masterCv), ["contact"] = Json(contact) });

    /// <summary><c>fit-evidence</c>'s findings for a job, an assessment (the output) and a master CV (JSON).</summary>
    public static IReadOnlyList<string> FitEvidence(Job job, FitAssessment assessment, string masterCv) =>
        Findings(CareersRules.FitEvidence, new JsonObject { ["fa"] = Json(assessment), ["job"] = Json(job), ["cv"] = JsonNode.Parse(masterCv) });

    /// <summary><c>fit-score</c>'s <c>fit</c> for a job and an assessment.</summary>
    public static FitResult FitScore(Job job, FitAssessment assessment) =>
        FitResult.Read(Compute(CareersRules.FitScore, new JsonObject { ["job"] = Json(job), ["assessment"] = Json(assessment) }));

    /// <summary>The band <c>fit-score</c> gives a score with no must missing: <paramref name="score"/> of 100 nices met.</summary>
    public static string FitBand(int score)
    {
        var job = new Job("Initech", "Engineer", [.. Enumerable.Range(1, 100).Select(i => new JobRequirement($"n{i}", "text", false))], null);
        var assessment = new FitAssessment([.. Enumerable.Range(1, 100).Select(i => new FitMatch($"n{i}", i <= score ? MatchLevel.Met : MatchLevel.Missing, []))], []);
        var fit = FitScore(job, assessment);
        return fit.Score == score ? fit.Band : throw new InvalidOperationException($"{score} of 100 nices met scored {fit.Score}.");
    }

    /// <summary><c>fit-threshold</c>'s findings for a fit, a search profile and the posting's <c>ignoreFitThreshold</c>.</summary>
    public static IReadOnlyList<string> FitThreshold(FitResult fit, SearchProfile profile, bool ignoreFitThreshold)
    {
        ArgumentNullException.ThrowIfNull(fit);
        ArgumentNullException.ThrowIfNull(profile);
        return Findings(CareersRules.FitThreshold, new JsonObject
        {
            ["fit"] = JsonNode.Parse(fit.ToJson()),
            ["profile"] = new JsonObject { ["minFitScore"] = profile.MinFitScore },
            ["posting"] = new JsonObject { ["text"] = "x", ["ignoreFitThreshold"] = ignoreFitThreshold },
        });
    }

    /// <summary><c>track</c>'s <c>application_record</c> for run <paramref name="runId"/>.</summary>
    public static string Track(Guid runId, Job job, FitResult fit, string? posting, string submission)
    {
        ArgumentNullException.ThrowIfNull(fit);
        return Compute(CareersRules.Track, new JsonObject
        {
            ["job"] = Json(job),
            ["fit"] = JsonNode.Parse(fit.ToJson()),
            ["posting"] = posting is null ? null : JsonNode.Parse(posting),
            ["submission"] = JsonNode.Parse(submission),
            ["run"] = new JsonObject { ["id"] = runId.ToString(), ["startedAt"] = DeclaredInputValues.Time(RunStartedAt) },
        });
    }

    private static PackRuleSet Load()
    {
        var registration = new PackRegistration(CareersPack.PackId);
        new CareersPack().Register(registration);
        var rules = PackRuleSet.Load(registration.Rules);
        return rules.FileErrors.Count == 0
            ? rules
            : throw new InvalidOperationException(string.Join(" | ", rules.FileErrors.Select(e => $"{e.File}: {e.Error}")));
    }

    private static IReadOnlyList<string> Findings(string key, JsonObject inputs) =>
        CheckRuleEvaluator.Evaluate((CheckRule)Rule(key), Element(inputs), Ct).Findings;

    private static string Compute(string key, JsonObject inputs)
    {
        var result = ComputeRuleEvaluator.Evaluate((ComputeRule)Rule(key), Element(inputs), null, null, Ct);
        return result.Output ?? throw new InvalidOperationException($"{key} ended {result.State}: {result.Message}");
    }

    private static JsonElement Element(JsonNode node) => JsonSerializer.SerializeToElement(node);

    private static JsonObject Json(CandidateContact contact) => new()
    {
        ["name"] = contact.Name,
        ["email"] = contact.Email,
        ["phone"] = contact.Phone,
        ["location"] = contact.Location,
        ["links"] = new JsonArray([.. contact.Links.Select(l => (JsonNode)JsonValue.Create(l))]),
    };

    private static JsonObject Json(Job job) => new()
    {
        ["company"] = job.Company,
        ["title"] = job.Title,
        ["requirements"] = new JsonArray([.. job.Requirements.Select(r => (JsonNode)new JsonObject
        {
            ["id"] = r.Id,
            ["text"] = r.Text,
            ["kind"] = r.Must ? "must" : "nice",
        })]),
        ["applyUrl"] = job.ApplyUrl,
    };

    private static JsonObject Json(FitAssessment assessment) => new()
    {
        ["matches"] = new JsonArray([.. assessment.Matches.Select(m => (JsonNode)new JsonObject
        {
            ["requirementId"] = m.RequirementId,
            ["match"] = m.Level switch
            {
                MatchLevel.Met => "met",
                MatchLevel.Partial => "partial",
                MatchLevel.Missing => "missing",
                _ => null,
            },
            ["evidence"] = new JsonArray([.. m.Evidence.Select(e => (JsonNode)JsonValue.Create(e))]),
        })]),
        ["dealBreakersHit"] = new JsonArray([.. assessment.DealBreakersHit.Select(d => (JsonNode)new JsonObject { ["rule"] = d.Rule, ["reason"] = d.Reason })]),
    };

    /// <summary>The rule's declared inputs as the engine builds them, from <paramref name="inputs"/> and the context.</summary>
    private static async Task<Result<JsonElement>> InputsAsync(
        RuleDefinition rule, ICareersInputsSource inputs, Guid runId, StageOutputFact? output, CancellationToken cancellationToken)
    {
        var data = new Dictionary<string, InputData>(StringComparer.Ordinal);
        foreach (var input in rule.Inputs?.Entries ?? [])
        {
            data[input.Name] = input.Kind switch
            {
                DeclaredInputKind.Output => new InputData.Text(output?.Content, ArtifactFormat.Json),
                DeclaredInputKind.Artifact => new InputData.Text(await inputs.ReadArtifactAsync(runId, input.Artifact!, cancellationToken), ArtifactFormat.Json),
                DeclaredInputKind.Run => new InputData.RunInfo(runId, RunStartedAt),
                _ => throw new NotSupportedException($"The careers harness doesn't supply {input.Kind} inputs."),
            };
        }

        return DeclaredInputValues.Build(rule.Inputs ?? new DeclaredInputs([]), data);
    }

    /// <summary>A check rule as the engine evaluates it where a guard is named.</summary>
    private sealed class RuleGuard(CheckRule rule, ICareersInputsSource inputs) : IGuard
    {
        public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
        {
            var resolved = await InputsAsync(rule, inputs, context.RunId, context.Facts.Get<StageOutputFact>(), cancellationToken);
            if (!resolved.IsSuccess)
            {
                throw new InvalidOperationException($"{rule.Key}: {resolved.Error!.Message}");
            }

            return await new CheckRuleGuard(rule, CareersPack.PackId).EvaluateAsync(context with { Facts = context.Facts.With(new DeclaredInputsFact(resolved.Value)) }, cancellationToken);
        }
    }

    /// <summary>A computation as the engine runs it where a handler is named.</summary>
    private sealed class RuleHandler(ComputeRule rule, ICareersInputsSource inputs) : IStageHandler
    {
        public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
        {
            var resolved = await InputsAsync(rule, inputs, context.RunId, null, cancellationToken);
            if (!resolved.IsSuccess)
            {
                return new StageHandlerResult(StageHandlerOutcome.Failed, resolved.Error!.Message) { ErrorCode = resolved.Error.Code };
            }

            return await new ComputeStageHandler(rule, CareersPack.PackId).ExecuteAsync(context with { Facts = context.Facts.With(new DeclaredInputsFact(resolved.Value)) }, cancellationToken);
        }
    }
}
