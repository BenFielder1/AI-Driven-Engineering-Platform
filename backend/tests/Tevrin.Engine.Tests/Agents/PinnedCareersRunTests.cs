using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.Engine.Tests.Pipelines;
using Tevrin.Engine.Tests.Runs;
using Tevrin.Packs.Careers;

namespace Tevrin.Engine.Tests.Agents;

/// <summary>
/// FR-621, FR-627 (1.1.0 M130): a run pinned to the 1.0.0 job-application definition (version 2, stored by its hash)
/// still runs on the engine once the careers guards are rules: its assess stage's <c>careers.fit-evidence</c> resolves
/// through the alias to the <c>fit-evidence</c> rule, which rejects an assessment citing an unknown master CV item (its E3
/// finding goes back to the agent) and passes the corrected one.
/// </summary>
public class PinnedCareersRunTests
{
    /// <summary>The 1.0.0 definition's hash (as <c>Tevrin.Packs.Tests</c>' careers alias tests pin it).</summary>
    private const string Hash100 = "91ccd9a80dfc3ba6548d19b70fc0ea96e6997a10e84bb5806b3b51d637c840f1";

    private const string MasterCv = """
        {
          "person": { "name": "Alex Morgan", "headline": "Senior Engineer" },
          "summary": [ { "id": "sum-1", "text": "Backend engineer with 8 years of experience." } ],
          "roles": [
            { "id": "acme", "employer": "Acme Ltd", "title": "Senior Engineer", "start": "2021-03", "end": "2024-06",
              "achievements": [ { "id": "acme-a1", "text": "Built the payments API", "skills": ["C#"] } ] }
          ],
          "education": [], "certifications": [], "projects": [],
          "skills": [ { "id": "skill-csharp", "name": "C#", "years": 8 } ]
        }
        """;

    private const string Job = """
        {
          "company": "Initech", "title": "Platform Engineer", "summary": "Run the platform.",
          "requirements": [ { "id": "r1", "text": "C#", "kind": "must" }, { "id": "r2", "text": "Go", "kind": "nice" } ],
          "responsibilities": [], "keywords": []
        }
        """;

    private const string SearchProfile = """
        { "minFitScore": 60, "targetRoles": ["Platform Engineer"], "locations": ["Leeds"], "workMode": "any",
          "mustHaves": [], "dealBreakers": [], "locale": "en-GB", "tone": "warm and direct" }
        """;

    private static string Assessment(string evidence) => $$"""
        {
          "matches": [
            { "requirementId": "r1", "match": "met", "evidence": ["{{evidence}}"] },
            { "requirementId": "r2", "match": "missing", "evidence": [] }
          ],
          "strengths": [], "gaps": ["No Go"], "dealBreakersHit": [],
          "interviewProbability": 0.4, "offerProbability": 0.1, "reason": "The must is met."
        }
        """;

    [Fact]
    public async Task FR621_FR627_a_run_pinned_to_the_1_0_0_definition_validates_its_assess_stage_with_the_converted_rule()
    {
        var scorer = new ScriptedResponder("fit-scorer", Assessment("ghost-a9"), Assessment("acme-a1"));
        using var harness = new AgentStageHarness([scorer], configure: services =>
        {
            services.AddPipelinePack(new CareersPack());
            services.AddScoped<IDeclaredInputsStore>(sp => new InMemoryDeclaredInputsStore((InMemoryAgentStageStore)sp.GetRequiredService<IAgentStageStore>()));
        });
        var loaded = PipelineDefinitionLoader.Parse(Fixtures.Read("careers-job-application.1.0.0.pipeline.yaml"));
        Assert.True(loaded.Definition is not null, string.Join(" | ", loaded.Errors));
        Assert.Equal(Hash100, DefinitionHash.Compute(loaded.Definition));
        Assert.Null(harness.Registry.GetByHash(Hash100));

        // Stored as a pinned run's definition is: its canonical JSON, checked against the hash.
        var stored = PipelineDefinitionResolver.ParseStored(Hash100, DefinitionHash.CanonicalJson(loaded.Definition));
        Assert.NotNull(stored);
        harness.Services.GetRequiredService<PipelineDefinitionCache>().Add(Hash100, new StoredPipelineDefinition(CareersPack.PackId, stored));
        // The master CV is project-scoped, so the run reads the version it pinned; the job and search profile are its own.
        var runId = Guid.CreateVersion7();
        var masterCv = Locked(harness, runId, CareersArtifacts.MasterCv, MasterCv, ArtifactScope.Project);
        Locked(harness, runId, CareersArtifacts.Job, Job, ArtifactScope.Run);
        Locked(harness, runId, CareersArtifacts.SearchProfile, SearchProfile, ArtifactScope.Run);
        var run = new PipelineRun
        {
            Id = runId,
            ProjectId = harness.Run.ProjectId,
            PipelineId = CareersPack.ApplicationPipelineId,
            DefinitionHash = Hash100,
            CurrentStage = "assess",
            PackStatus = "assessing",
            ApprovalMode = ApprovalMode.Advisory,
            PinnedArtifacts = new Dictionary<string, PinnedArtifact> { [CareersArtifacts.MasterCv] = new(masterCv.Id, masterCv.Version) },
        };
        harness.Store.Runs.Add(run);

        var result = await harness.Coordinator.RunAsync(
            new AgentStageRequest(run.Id, "assess", JobTriggers.StageEntered, null), TestContext.Current.CancellationToken);

        Assert.Equal(AgentStageEnd.Stored, result.End);
        Assert.Equal(2, result.Attempts.Count);
        Assert.StartsWith("E3: matches[0].evidence[0] \"ghost-a9\"", result.Attempts[0].Findings, StringComparison.Ordinal);
        Assert.Contains("ghost-a9", scorer.Prompts[1], StringComparison.Ordinal);
        var assessment = Assert.Single(harness.Store.Artifacts, a => a.Type == CareersArtifacts.FitAssessment);
        Assert.Equal(Assessment("acme-a1"), assessment.Content);
    }

    private static Artifact Locked(AgentStageHarness harness, Guid runId, string type, string content, ArtifactScope scope)
    {
        var artifact = new Artifact
        {
            ProjectId = harness.Run.ProjectId,
            PipelineRunId = runId,
            Type = type,
            Version = 1,
            Content = content,
            ContentHash = ContentHash.Compute(content),
            Status = ArtifactStatus.Locked,
            Scope = scope,
        };
        harness.Store.Artifacts.Add(artifact);
        return artifact;
    }
}
