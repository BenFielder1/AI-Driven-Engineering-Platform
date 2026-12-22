using Tevrin.Engine.Domain.Jobs;

namespace Tevrin.Domain.Sdlc;

/// <summary>
/// FR-272, D-0.7.0-23: the SDLC's job types of the PostgreSQL work queue (§4.9, D1), the 0.6.1 job type strings unchanged.
/// Values are stored in <c>jobs.type</c>, so they never change once used. The host registers a handler for every one of
/// them; enqueuing a type with no registered handler fails at enqueue. The engine's own types are
/// <c>Tevrin.Engine.Domain.Jobs.EngineJobTypes</c>.
/// </summary>
public static class SdlcJobTypes
{
    /// <summary>FR-27: one idea refinement round.</summary>
    public const string IdeaRefinement = "idea_refinement";

    /// <summary>FR-28: generate the technical specification (also re-run after a rejected spec_approval gate, D16).</summary>
    public const string SpecGeneration = "spec_generation";

    /// <summary>FR-29: generate the implementation plan (also re-run after a rejected plan_approval gate).</summary>
    public const string PlanGeneration = "plan_generation";

    /// <summary>
    /// FR-31–FR-34: run the current plan's steps. At most one queued or running per project (§4.9): the host registers its
    /// handler as one per project, and a partial unique index enforces it.
    /// </summary>
    public const string Execution = "execution";

    /// <summary>
    /// FR-36: when every step of the current plan is completed, push the project branch, open (or reuse) the one project PR
    /// (GitHub) or record the branch comparison (Local), then advance execution → review.
    /// </summary>
    public const string PullRequest = "pull_request";

    /// <summary>FR-38: one review cycle.</summary>
    public const string Review = "review";

    /// <summary>FR-42: merge and tag the release.</summary>
    public const string Release = "release";

    /// <summary>
    /// FR-65, §4.14: polls the version's PR of an <c>awaiting_merge</c> release attempt (every 2 minutes for an hour, then
    /// every 10 minutes, up to 14 days) by deferring itself between polls; completes the release when it is merged.
    /// </summary>
    public const string MergePoll = "merge_poll";

    /// <summary>FR-84: checks merge readiness of the version's PR when the pre-release gate is created (stored for the gate).</summary>
    public const string MergeReadiness = "merge_readiness";

    /// <summary>
    /// FR-70: the Repository Analyst summarises the codebase at a version's base commit into a locked
    /// <c>codebase_summary</c>. Queued when a version with existing code starts: a new version (FR-60), an import's first
    /// version (FR-73) and a scratch project on a repository that already has code (FR-86).
    /// </summary>
    public const string RepositoryAnalysis = "repository_analysis";

    /// <summary>
    /// FR-180: the Stack Analyst writes a <c>stack_profile</c> draft for a version that infers its stack. Queued when that
    /// version's <see cref="RepositoryAnalysis"/> job ends (succeeded or not), by <c>POST /analysis/run</c>, and on a
    /// rejected or corrupted profile. FR-642: for a version that asks for a recommendation it runs the Stack Advisor instead,
    /// queued when the project is created.
    /// </summary>
    public const string StackAnalysis = "stack_analysis";

    /// <summary>
    /// FR-170: fetches one import's items once, stores them and writes a new locked <c>source_items</c> version. A rate limit defers
    /// it (<c>Retry-After</c>) without using an attempt.
    /// </summary>
    public const string TrackerImport = "tracker_import";

    /// <summary>
    /// FR-90, FR-91, §4.15, NFR-REL2: one deployment row: creates it at the provider (a production deployment first adopts the
    /// one Vercel made for the merge commit) and polls it — every 10 seconds for 2 minutes, then every 30, up to 30 minutes —
    /// by deferring itself between polls, so polling survives restarts.
    /// </summary>
    public const string Deployment = "deployment";

    /// <summary>
    /// FR-144: sets up one deployment target: creates or links the platform resource (with branch control and the preview
    /// resource where the platform has one), then recomputes and syncs the derived env vars. Progress is on the target.
    /// </summary>
    public const string DeploymentSetup = "deployment_setup";

    /// <summary>
    /// FR-152, §4.21: provisions or links one managed database (or follows a Supabase restore): the platform call, then a
    /// poll every 10 seconds (deferring itself) until available, within 10 minutes; then the derived env vars are
    /// recomputed and synced. Progress is on the database.
    /// </summary>
    public const string DatabaseProvisioning = "database_provisioning";

    /// <summary>
    /// FR-147: deploys the PR head to the project's persistent preview environment in dependency order — Supabase BaaS
    /// preview migrations, then the backend (its pre-deploy migrates its preview database), then the frontend — each step
    /// waiting for <c>ready</c> (the job defers itself). Its deployment rows carry <c>rollout_id</c> = this job's id.
    /// </summary>
    public const string PreviewRollout = "preview_rollout";

    /// <summary>
    /// FR-149: after the release merge, deploys every target in order (Supabase BaaS migrations, backend, frontend),
    /// adopting the platform's own deployment of the merge commit within 60 s or creating one; idempotent per
    /// <c>(release_id, component)</c>.
    /// </summary>
    public const string ProductionRollout = "production_rollout";

    /// <summary>FR-148: resets the preview database (schema reset; Supabase BaaS re-applies the base commit's migrations).</summary>
    public const string PreviewDatabaseReset = "preview_database_reset";

    /// <summary>
    /// FR-155: looks for databases about to go away (a Render free database within 7 days of its expiry, a paused Supabase
    /// project), writing <c>DATABASE_EXPIRING</c> once per expiry. Queued periodically, with no project.
    /// </summary>
    public const string DatabaseExpirySweep = "database_expiry_sweep";

    /// <summary>
    /// FR-254, FR-255, §4.47: one build check of a version's head commit after execution: waits (deferring itself, never
    /// sleeping) for the preview rollout and the required CI checks, then passes, skips, fails (a fix is planned) or ends
    /// exhausted; passed, skipped and exhausted advance to Review.
    /// </summary>
    public const string BuildCheck = "build_check";

    /// <summary>FR-256, §4.48: the build-fix agent plans 1–5 fix steps from a failed build check.</summary>
    public const string BuildFix = "build_fix";

    /// <summary>Every job type the SDLC registers; the host registers a handler for each (FR-272). FR-581 (1.1.0): it
    /// includes the generic <see cref="EngineJobTypes.Notification"/>, which the engine names and the SDLC host handles.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        IdeaRefinement, SpecGeneration, PlanGeneration, Execution, PullRequest, Review, Release, MergePoll, MergeReadiness,
        RepositoryAnalysis, StackAnalysis, TrackerImport, Deployment, DeploymentSetup, DatabaseProvisioning, PreviewRollout,
        ProductionRollout, PreviewDatabaseReset, DatabaseExpirySweep, EngineJobTypes.Notification, BuildCheck, BuildFix,
    ];

    /// <summary>The job that runs <paramref name="agent"/>.</summary>
    public static string ForAgent(string agent) => agent switch
    {
        SdlcAgents.IdeaRefinement => IdeaRefinement,
        SdlcAgents.SpecGenerator => SpecGeneration,
        SdlcAgents.PlanGenerator => PlanGeneration,
        SdlcAgents.CodeGenerator => Execution,
        SdlcAgents.CodeReview => Review,
        SdlcAgents.RepositoryAnalyst => RepositoryAnalysis,
        SdlcAgents.StackAnalyst or SdlcAgents.StackAdvisor => StackAnalysis,
        SdlcAgents.BuildFix => BuildFix,
        _ => throw new ArgumentOutOfRangeException(nameof(agent), agent, null),
    };
}
