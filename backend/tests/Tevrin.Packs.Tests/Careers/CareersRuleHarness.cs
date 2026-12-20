using System.Text.Json;
using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;

namespace Tevrin.Packs.Careers.Tests;

/// <summary>
/// FR-518 (1.0.0) and FR-621 (1.1.0, §4.130's relaxed parity): how the careers tests invoke the units that became rules.
/// Only the invocation changed: a test that built a guard or handler over a fake <see cref="ICareersInputsSource"/> (and
/// <see cref="IPostingHistorySource"/>) builds the rule's guard or handler here over the same fakes (<see cref="Guard"/>,
/// <see cref="Handler"/>), and a test that called a pure function calls its rule here with the same values. The rules are
/// the pack's embedded rule files, loaded as the registry loads them (their examples run); they run as the engine runs them
/// (<see cref="CheckRuleGuard"/>, <see cref="ComputeStageHandler"/>, <see cref="RenderStageHandler"/>) over the inputs they
/// declare, built as the engine builds them (<see cref="DeclaredInputValues.Build"/>): an artifact input is the fake's
/// content for the key, a <c>parse_error</c> input <see cref="DeclaredInputValues.ParseProblem"/> of it, <c>output</c> the
/// stage output fact's content, <c>run</c> the context's run id and the history's start, <c>now</c> the clock the handler is given, a
/// <c>validator_warnings</c> input the fake's fact-checker warnings of that artifact's stage, and a <c>from_runs</c> input
/// the history's runs selected as the engine selects them (<see cref="RunsInputRules.Select"/>). A missing required input
/// fails a handler with <c>SOURCE_ARTIFACT_MISSING</c>, as the engine fails the stage.
/// </summary>
internal static class CareersRuleHarness
{
    /// <summary>The <c>run.startedAt</c> a rule reads when no history is given.</summary>
    public static readonly DateTimeOffset RunStartedAt = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    private static readonly PackRuleSet Rules = Load();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The pack's rule <paramref name="key"/>.</summary>
    public static RuleDefinition Rule(string key) =>
        Rules.Find(key) ?? throw new InvalidOperationException($"The careers pack has no valid rule '{key}': {Rules.Invalid.GetValueOrDefault(key)}");

    /// <summary>The check rule <paramref name="key"/> as a guard reading <paramref name="inputs"/> and
    /// <paramref name="history"/> (the run's start and the project's other runs, for <c>from_runs</c>).</summary>
    public static IGuard Guard(string key, ICareersInputsSource inputs, IPostingHistorySource? history = null) =>
        new RuleGuard((CheckRule)Rule(key), inputs, history);

    /// <summary>The computation or template <paramref name="key"/> as a stage handler reading <paramref name="inputs"/>;
    /// <paramref name="now"/> is the engine's clock, and <paramref name="records"/> a <c>from_runs</c> input's list.</summary>
    public static IStageHandler Handler(string key, ICareersInputsSource inputs, DateTimeOffset? now = null, IReadOnlyList<AggregateItem>? records = null) =>
        new RuleHandler(Rule(key), inputs, now ?? RunStartedAt, records);

    /// <summary>The check rule <paramref name="key"/>'s full result (findings, error and the steps it took) for the run's
    /// <paramref name="inputs"/> and <paramref name="history"/>, with <paramref name="output"/> as the stage output.</summary>
    public static CheckRuleResult Evaluate(string key, ICareersInputsSource inputs, IPostingHistorySource? history = null, string? output = null)
    {
        var rule = (CheckRule)Rule(key);
        var facts = output is null ? FactBag.Empty : FactBag.Empty.With(new StageOutputFact("out", ArtifactFormat.Json, output));
        var context = new GuardContext(Guid.Parse("01900000-0000-7000-8000-0000000000ff"), Guid.Empty, "stage", Engine.Domain.Gates.ApprovalMode.Advisory, facts);
        var resolved = InputsAsync(rule, inputs, history, context, context.RunId, facts.Get<StageOutputFact>(), RunStartedAt, null, Ct).GetAwaiter().GetResult();
        return CheckRuleEvaluator.Evaluate(rule, resolved.IsSuccess ? resolved.Value : throw new InvalidOperationException(resolved.Error!.Message), Ct);
    }

    /// <summary><c>master-cv-valid</c>'s findings for a master CV (JSON) and contact details.</summary>
    public static IReadOnlyList<string> MasterCvValid(string masterCv, CandidateContact contact) =>
        Findings(CareersRules.MasterCvValid, new JsonObject { ["cv"] = JsonNode.Parse(masterCv), ["contact"] = Json(contact) });

    /// <summary><c>fit-evidence</c>'s findings for a fit assessment, job and master CV (JSON).</summary>
    public static IReadOnlyList<string> FitEvidence(string assessment, string job, string masterCv) =>
        Findings(CareersRules.FitEvidence, new JsonObject
        {
            ["assessment"] = JsonNode.Parse(assessment),
            ["job"] = JsonNode.Parse(job),
            ["master"] = JsonNode.Parse(masterCv),
            ["job_error"] = null,
            ["master_error"] = null,
        });

    /// <summary><c>fit-evidence</c>'s findings for a job, an assessment and a master CV.</summary>
    public static IReadOnlyList<string> FitEvidence(Job job, FitAssessment assessment, string masterCv) =>
        FitEvidence(Json(assessment).ToJsonString(), Json(job).ToJsonString(), masterCv);

    /// <summary><c>cv-traceability</c>'s findings for a tailored CV and a master CV (JSON).</summary>
    public static IReadOnlyList<string> CvTraceability(string tailoredCv, string masterCv) =>
        Findings(CareersRules.CvTraceability, new JsonObject { ["cv"] = JsonNode.Parse(tailoredCv), ["m"] = JsonNode.Parse(masterCv), ["m_error"] = null });

    /// <summary><c>letter-traceability</c>'s findings for a cover letter, a job and a master CV (JSON).</summary>
    public static IReadOnlyList<string> LetterTraceability(string letter, string job, string masterCv) =>
        Findings(CareersRules.LetterTraceability, new JsonObject
        {
            ["letter"] = JsonNode.Parse(letter),
            ["job"] = JsonNode.Parse(job),
            ["m"] = JsonNode.Parse(masterCv),
            ["job_error"] = null,
            ["m_error"] = null,
        });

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

    /// <summary><c>digest-stats</c>' <c>digest_stats</c> for a <c>from_runs</c> list at <paramref name="now"/>.</summary>
    public static string DigestStats(IReadOnlyList<AggregateItem> records, DateTimeOffset now) =>
        Compute(CareersRules.DigestStats, new JsonObject
        {
            ["records"] = JsonNode.Parse(Built(new DeclaredInputs([new DeclaredInput("records", DeclaredInputKind.FromRuns)]),
                new Dictionary<string, InputData> { ["records"] = new InputData.Entries(records, ArtifactFormat.Json) }).GetProperty("records").GetRawText()),
            ["now"] = DeclaredInputValues.Time(now),
        });

    /// <summary>The <c>digest_stats</c> status of one record (the first application's), at <paramref name="now"/>.</summary>
    public static string DigestStatus(AggregateItem record, DateTimeOffset now) =>
        (string)JsonNode.Parse(DigestStats([record], now))!["applications"]![0]!["status"]!;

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

    private static JsonElement Built(DeclaredInputs declared, Dictionary<string, InputData> data)
    {
        var built = DeclaredInputValues.Build(declared, data);
        return built.IsSuccess ? built.Value : throw new InvalidOperationException(built.Error!.Message);
    }

    internal static JsonObject Json(CandidateContact contact) => new()
    {
        ["name"] = contact.Name,
        ["email"] = contact.Email,
        ["phone"] = contact.Phone,
        ["location"] = contact.Location,
        ["links"] = new JsonArray([.. contact.Links.Select(l => (JsonNode)JsonValue.Create(l))]),
    };

    internal static JsonObject Json(Job job) => new()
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

    internal static JsonObject Json(FitAssessment assessment) => new()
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

    /// <summary>The stage whose output a <c>validator_warnings</c> input reads (0.9.0's warning order: tailor, then letter).</summary>
    private static string StageOf(string artifact) => artifact == CareersArtifacts.TailoredCv ? "tailor" : "letter";

    /// <summary>The rule's declared inputs as the engine builds them, from the fakes and the context.</summary>
    private static async Task<Result<JsonElement>> InputsAsync(
        RuleDefinition rule, ICareersInputsSource inputs, IPostingHistorySource? history, GuardContext? guard, Guid runId,
        StageOutputFact? output, DateTimeOffset now, IReadOnlyList<AggregateItem>? records, CancellationToken cancellationToken)
    {
        var read = guard is not null && history is not null ? await history.ReadAsync(guard, cancellationToken) : null;
        if (history is not null && read is null)
        {
            // The engine can't resolve a run it can't find.
            return Result.Failure<JsonElement>(new DomainError(EngineErrorCodes.NotFound, "The run's history couldn't be read."));
        }

        var started = read?.StartedAt ?? RunStartedAt;
        var data = new Dictionary<string, InputData>(StringComparer.Ordinal);
        foreach (var input in rule.Inputs?.Entries ?? [])
        {
            InputData? value = input.Kind switch
            {
                DeclaredInputKind.Output => new InputData.Text(output?.Content, ArtifactFormat.Json),
                DeclaredInputKind.Artifact => new InputData.Text(await inputs.ReadArtifactAsync(runId, input.Artifact!, cancellationToken), ArtifactFormat.Json),
                DeclaredInputKind.ParseError => new InputData.ParseFailure(
                    DeclaredInputValues.ParseProblem(input.Artifact!, await inputs.ReadArtifactAsync(runId, input.Artifact!, cancellationToken))),
                DeclaredInputKind.Run => new InputData.RunInfo(runId, started),
                DeclaredInputKind.Now => new InputData.Clock(now),
                DeclaredInputKind.ValidatorWarnings => new InputData.Warnings([.. (await inputs.ReadFactCheckWarningsAsync(runId, cancellationToken))
                    .Where(w => w.StageId == StageOf(input.Artifact!))
                    .Select(w => new ValidatorWarning(null, w.Path, w.Claim, w.Reason))]),
                DeclaredInputKind.FromRuns when records is not null => new InputData.Entries(records, ArtifactFormat.Json),
                DeclaredInputKind.FromRuns when read is not null => new InputData.Entries(
                    RunsInputRules.Select(input.FromRuns!, Candidates(read, input.FromRuns!.Artifact), runId, started.AddDays(1), started), ArtifactFormat.Json),
                // No list given: the input isn't resolved, so the build fails as the engine's would.
                DeclaredInputKind.FromRuns => null,
                _ => throw new NotSupportedException($"The careers harness doesn't supply {input.Kind} inputs."),
            };
            if (value is not null)
            {
                data[input.Name] = value;
            }
        }

        return DeclaredInputValues.Build(rule.Inputs ?? new DeclaredInputs([]), data);
    }

    /// <summary>The history's runs as <c>from_runs</c> candidates of <paramref name="artifact"/>: an ended run completed a
    /// minute after its start; a run that hasn't ended has no completion.</summary>
    private static IEnumerable<RunsInputCandidate> Candidates(PostingHistory history, string artifact) =>
        history.Others
            .Select(o => (Run: o, Content: artifact == CareersArtifacts.JobPosting ? o.JobPosting : o.Job))
            .Where(c => c.Content is not null)
            .Select(c => new RunsInputCandidate(
                c.Run.RunId,
                CareersPack.ApplicationPipelineId,
                c.Run.Status,
                c.Run.StartedAt,
                c.Run.Status is GenericRunStatus.Completed or GenericRunStatus.Failed or GenericRunStatus.Cancelled ? c.Run.StartedAt.AddMinutes(1) : null,
                c.Content!)
            {
                Outcome = c.Run.Vetoed ? OnVetoDefinition.Vetoed : null,
            });

    /// <summary>A check rule as the engine evaluates it where a guard is named.</summary>
    private sealed class RuleGuard(CheckRule rule, ICareersInputsSource inputs, IPostingHistorySource? history) : IGuard
    {
        public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
        {
            var resolved = await InputsAsync(rule, inputs, history, context, context.RunId, context.Facts.Get<StageOutputFact>(), RunStartedAt, null, cancellationToken);
            if (!resolved.IsSuccess)
            {
                return GuardResult.Fail($"{rule.Key}: {resolved.Error!.Message}");
            }

            return await new CheckRuleGuard(rule, CareersPack.PackId).EvaluateAsync(context with { Facts = context.Facts.With(new DeclaredInputsFact(resolved.Value)) }, cancellationToken);
        }
    }

    /// <summary>A computation or template as the engine runs it where a handler is named.</summary>
    private sealed class RuleHandler(RuleDefinition rule, ICareersInputsSource inputs, DateTimeOffset now, IReadOnlyList<AggregateItem>? records) : IStageHandler
    {
        public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
        {
            var resolved = await InputsAsync(rule, inputs, null, null, context.RunId, null, now, records, cancellationToken);
            if (!resolved.IsSuccess)
            {
                return new StageHandlerResult(StageHandlerOutcome.Failed, resolved.Error!.Message) { ErrorCode = resolved.Error.Code };
            }

            var facts = context.Facts.With(new DeclaredInputsFact(resolved.Value));
            if (rule is RenderRule render)
            {
                return await new RenderStageHandler(render, CareersPack.PackId).ExecuteAsync(context with { Facts = facts }, cancellationToken);
            }

            return await new ComputeStageHandler((ComputeRule)rule, CareersPack.PackId).ExecuteAsync(context with { Facts = facts }, cancellationToken);
        }
    }
}
