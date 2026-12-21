namespace Tevrin.Domain.Common;

/// <summary>Categories of project events, used to filter the activity feed (FR-50) and to group live updates (FR-46).</summary>
public enum EventCategory
{
    Transition = 0,
    Gate = 1,
    Artifact = 2,
    Run = 3,
    Step = 4,
    Review = 5,
    Release = 6,
    Rollback = 7,

    /// <summary>Project, member and settings changes (FR-5–FR-9).</summary>
    Project = 8,

    /// <summary>Integrity alerts for admins (FR-20): an artifact's content no longer matches its hash.</summary>
    Integrity = 9,
}

/// <summary>
/// Whether an event records something going wrong (FR-51 admin event log "status" filter). Events are append-only facts
/// with no delivery status of their own, so the admin log filters on this outcome instead.
/// </summary>
public enum EventOutcome
{
    /// <summary>A normal state change or decision.</summary>
    Ok = 0,

    /// <summary>A failure or alert that may need attention: failed runs and jobs, rejected or blocked steps, integrity alerts.</summary>
    Failure = 1,
}

/// <summary>
/// Types of the append-only audit events (table <c>events</c>, FR-50, FR-51). Values are SCREAMING_SNAKE strings
/// and are part of the stored data and the live/activity feeds, so they never change once used.
/// </summary>
public static class EventTypes
{
    // Projects (FR-5, FR-7)
    public const string ProjectCreated = "PROJECT_CREATED";
    public const string ProjectUpdated = "PROJECT_UPDATED";

    /// <summary>Written with <c>project_id</c> null (the project's events cascade away); the id is in the payload.</summary>
    public const string ProjectDeleted = "PROJECT_DELETED";

    // Members (FR-8)
    public const string MemberAdded = "MEMBER_ADDED";
    public const string MemberRoleChanged = "MEMBER_ROLE_CHANGED";
    public const string MemberRemoved = "MEMBER_REMOVED";

    /// <summary>Git, LLM or notification settings changed (FR-9). The payload never contains secret values.</summary>
    public const string SettingsUpdated = "SETTINGS_UPDATED";

    /// <summary>FR-177, FR-193: an Owner turned commit credit on or off: <c>{enabled}</c>. Holds no emails.</summary>
    public const string CommitCreditChanged = "COMMIT_CREDIT_CHANGED";

    /// <summary>
    /// FR-79: the project's LLM binding was cleared because the binding Owner lost the Owner role, left or was removed, or
    /// deleted the connection: <c>{projectId, credentialId, boundByUserId, provider, reason}</c>
    /// (<see cref="Projects.LlmBindingClearedReason"/>). Runs then fail with <c>PROVIDER_NOT_CONFIGURED</c>.
    /// </summary>
    public const string LlmBindingCleared = "LLM_BINDING_CLEARED";

    /// <summary>
    /// FR-136: the project's Git binding (a GitLab or Bitbucket connection) was cleared because the binding Owner lost the
    /// Owner role, left or was removed, or deleted the connection, or the host rejected it (marked <c>invalid</c>):
    /// <c>{projectId, gitConnectionId, boundByUserId, provider, reason}</c> (<see cref="GitHosts.GitBindingClearedReason"/>).
    /// Git jobs then fail with <c>GIT_NOT_CONNECTED</c> until an Owner re-binds; Owners are notified (<c>git_binding_cleared</c>).
    /// </summary>
    public const string GitBindingCleared = "GIT_BINDING_CLEARED";

    /// <summary>DEP-2 seed marker: the dev seed created its demo project. Written with <c>project_id</c> null (so it
    /// survives deleting the project) and the project id in the payload; the seed never creates the demo again.</summary>
    public const string DemoProjectSeeded = "DEMO_PROJECT_SEEDED";

    /// <summary>§9 seed marker: the dev seed created its preset demo project (<c>{projectId, presetId}</c>, project_id null).</summary>
    public const string DemoPresetProjectSeeded = "DEMO_PRESET_PROJECT_SEEDED";

    /// <summary>§9 (0.4.0) seed marker: the dev seed created its BaaS stack demo project (<c>{projectId, packs}</c>, project_id null).</summary>
    public const string DemoStackProjectSeeded = "DEMO_STACK_PROJECT_SEEDED";

    /// <summary>
    /// §9 (0.5.0) seed marker: the dev seed created its stack inference demo project, in <c>analysis</c> with a draft profile and a
    /// Fake tracker import (<c>{projectId, importId}</c>, project_id null).
    /// </summary>
    public const string DemoAnalysisProjectSeeded = "DEMO_ANALYSIS_PROJECT_SEEDED";

    /// <summary>
    /// DEP-V2 (§9) seed marker: the one-off upgrade of a 0.1.0-seeded demo project to released 0.1.0 ran
    /// (<c>{projectId, outcome}</c>, project_id null; <c>outcome</c> <c>released</c>, or why it was skipped).
    /// </summary>
    public const string DemoProjectReleaseUpgraded = "DEMO_PROJECT_RELEASE_UPGRADED";

    // Lifecycle (FR-11)
    public const string PhaseChanged = "PHASE_CHANGED";

    // Gates (FR-12–FR-15)
    public const string GateCreated = "GATE_CREATED";
    public const string GateApproved = "GATE_APPROVED";
    public const string GateRejected = "GATE_REJECTED";
    public const string GateCancelled = "GATE_CANCELLED";
    public const string GateOverdue = "GATE_OVERDUE";

    // Artifacts (FR-16–FR-21)
    public const string ArtifactCreated = "ARTIFACT_CREATED";
    public const string ArtifactApproved = "ARTIFACT_APPROVED";
    public const string ArtifactRejected = "ARTIFACT_REJECTED";
    public const string ArtifactSuperseded = "ARTIFACT_SUPERSEDED";
    public const string ArtifactInvalidated = "ARTIFACT_INVALIDATED";
    public const string ArtifactCorrupted = "ARTIFACT_CORRUPTED";

    /// <summary>
    /// FR-58: a writer restored an older version as a new draft: <c>{artifactId, type, version, parentVersion,
    /// restoredFromVersion, restoredFromArtifactId}</c>. Like <see cref="ArtifactCreated"/>, it tells Owners a draft awaits approval.
    /// </summary>
    public const string ArtifactRestored = "ARTIFACT_RESTORED";

    /// <summary>
    /// FR-20 "integrity admin alert": raised with <see cref="ArtifactCorrupted"/> when a read finds a hash mismatch.
    /// There is no alerts table (§5), so the alert is this event (category <see cref="EventCategory.Integrity"/>),
    /// visible in the project feed and the admin event list.
    /// </summary>
    public const string IntegrityAlert = "INTEGRITY_ALERT";

    // Agent runs (FR-22–FR-26)
    public const string RunStarted = "RUN_STARTED";
    public const string RunCompleted = "RUN_COMPLETED";
    public const string RunFailed = "RUN_FAILED";

    /// <summary>
    /// FR-78: the provider rejected a bound connection's key during a run (HTTP 401), so the connection was marked
    /// <c>invalid</c>: <c>{credentialId, userId, provider, runId}</c> (no secret). Also written when Vercel rejects a
    /// connection's token (FR-87): <c>{connectionId, userId, provider: "vercel"}</c>, and when GitHub rejects a user connection
    /// (§4.14, project_id null): <c>{userId, provider: "github", login, reason}</c>. FR-92: the connection's owner
    /// (<c>userId</c>) gets the personal <c>connection_invalid</c> notification (in-app and email).
    /// </summary>
    public const string ConnectionInvalid = "CONNECTION_INVALID";

    /// <summary>
    /// FR-165, FR-193: a Jira or Linear connection's user-entered expiry is 14 days away or less: <c>{connectionId, userId, provider,
    /// expiresAt}</c> (project_id null; no token, label or email). Recorded once per connection and expiry date by the expiry sweep.
    /// The connection's owner gets the personal <c>connection_invalid</c> notification, worded as a warning.
    /// </summary>
    public const string ConnectionExpiring = "CONNECTION_EXPIRING";

    /// <summary>FR-26: a run was refused because the project's token budget is used up (Owners are notified, phase 12).</summary>
    public const string BudgetExceeded = "BUDGET_EXCEEDED";

    // Execution steps (FR-30–FR-34)
    public const string StepStarted = "STEP_STARTED";
    public const string StepCompleted = "STEP_COMPLETED";
    public const string StepRejected = "STEP_REJECTED";
    public const string StepBlocked = "STEP_BLOCKED";

    /// <summary>An escalation <c>continue</c> put a blocked step back to pending with fresh attempts (FR-14, FR-33).</summary>
    public const string StepUnblocked = "STEP_UNBLOCKED";

    // Execution runner (FR-31, FR-36, FR-37): category step, like the step events.
    public const string ExecutionStarted = "EXECUTION_STARTED";
    public const string ExecutionPaused = "EXECUTION_PAUSED";
    public const string ExecutionResumed = "EXECUTION_RESUMED";

    /// <summary>Every step of the current plan is completed (the PR and the advance to review follow, FR-36).</summary>
    public const string ExecutionCompleted = "EXECUTION_COMPLETED";

    /// <summary>
    /// FR-34: pushing the project branch after a step commit failed. The step stays completed; the next step's push or the
    /// pull request job pushes the branch again. The payload carries a reason that never contains a token.
    /// </summary>
    public const string GitPushFailed = "GIT_PUSH_FAILED";

    /// <summary>FR-254, §4.47: a build check started (payload: <c>check</c>, the build check item).</summary>
    public const string BuildCheckStarted = "BUILD_CHECK_STARTED";

    /// <summary>FR-255, FR-258, §4.47: a build check ended (payload: <c>status</c>, <c>failureIds</c> and <c>check</c>).</summary>
    public const string BuildCheckCompleted = "BUILD_CHECK_COMPLETED";

    /// <summary>FR-256, §4.48: fix steps were planned from a failed build check (payload: <c>stepNumbers</c> and <c>check</c>).</summary>
    public const string BuildFixPlanned = "BUILD_FIX_PLANNED";

    /// <summary>
    /// D-0.6.1-23: a waiting build check's sources changed (e.g. the preview went from queued to building), or its fix
    /// planning started (payload: <c>check</c>, the build check item). Uncategorised: it only carries the live
    /// <c>buildCheckUpdated</c> message, not an activity entry.
    /// </summary>
    public const string BuildCheckUpdated = "BUILD_CHECK_UPDATED";

    /// <summary>FR-36: the project PR was opened or reused (GitHub), or the branch comparison was recorded (Local).</summary>
    public const string PullRequestOpened = "PULL_REQUEST_OPENED";

    /// <summary>FR-36: opening the project PR failed for good (a permanent error, or its retries ran out).</summary>
    public const string PullRequestFailed = "PULL_REQUEST_FAILED";

    /// <summary>
    /// FR-36: the project's Git provider or repository changed, so the recorded PR belongs to the old repository and is
    /// forgotten: earlier <see cref="PullRequestOpened"/> events no longer count, and the next pull request job opens a new one.
    /// </summary>
    public const string PullRequestForgotten = "PULL_REQUEST_FORGOTTEN";

    // Review (FR-38–FR-41)

    /// <summary>A review cycle started: <c>{jobId, cycle, trigger, checkpoint, releaseVersionId}</c>.</summary>
    public const string ReviewStarted = "REVIEW_STARTED";

    /// <summary>A review cycle recorded its report: <c>{jobId, reportId, cycle, checkpoint, releaseVersionId, overallScore, threshold, driftLevel, decision, decisionReason, optimizationPlanArtifactId}</c>.</summary>
    public const string ReviewCompleted = "REVIEW_COMPLETED";

    /// <summary>A review job ended without a report (failed for good or dead-lettered): <c>{jobId, cycle, reason, deadLettered}</c>; the reason is redacted.</summary>
    public const string ReviewFailed = "REVIEW_FAILED";

    // Release (FR-42, FR-43)
    public const string ReleaseStarted = "RELEASE_STARTED";
    public const string ReleaseCompleted = "RELEASE_COMPLETED";
    public const string ReleaseFailed = "RELEASE_FAILED";

    /// <summary>
    /// FR-65: the release merge was refused (branch protection, required reviews or checks, missing permission) or the merge
    /// strategy is <c>manual</c>: <c>{releaseId, releaseVersionId, version, checkpoint, tag, attempt, pullRequestUrl,
    /// mergeStrategy, awaitingMerge: true, reasons[{code, message}]}</c>. Owners are notified with the PR link and the reasons; the merge poll waits (§4.14).
    /// </summary>
    public const string ReleaseAwaitingMerge = "RELEASE_AWAITING_MERGE";

    /// <summary>
    /// FR-65, §4.14: the merge poll saw the PR merged on GitHub (or the Local branch merged by someone else):
    /// <c>{releaseId, releaseVersionId, version, checkpoint, tag, mergeCommitSha, githubReleaseUrl, pullRequestUrl}</c>. Followed by
    /// <see cref="ReleaseCompleted"/> once tagged.
    /// </summary>
    public const string ReleaseMergedExternally = "RELEASE_MERGED_EXTERNALLY";

    /// <summary>
    /// FR-60: an Owner started a new release version: <c>{releaseVersionId, version, baseTag, baseCommitSha, branchName,
    /// stackPacks, catalogVersion, request}</c> (<c>presetId</c> in events before FR-129) (the request is truncated). The project is then in refinement at checkpoint 1.
    /// </summary>
    public const string VersionStarted = "VERSION_STARTED";

    /// <summary>
    /// FR-74, FR-92 (history only): an Owner changed the preset of the version in development: <c>{releaseVersionId, version,
    /// fromPresetId, fromPresetVersion, presetId, presetVersion, presetHash}</c> (ids <c>null</c> = no preset). FR-129: no
    /// longer written (presets were retired); events recorded before the upgrade stay readable.
    /// </summary>
    public const string PresetChanged = "PRESET_CHANGED";

    /// <summary>
    /// FR-117, FR-155: an Owner changed the stack composition of the version in development: <c>{releaseVersionId, version,
    /// from, to, layersChanged, catalogVersion, catalogHash, fromPresetId}</c>. <c>from</c>/<c>to</c> are the normalised
    /// compositions (§4.18; <c>from</c> <c>null</c>: no stack before, or the legacy preset <c>fromPresetId</c>);
    /// <c>layersChanged</c> lists the catalog layers that differ. Replaces <see cref="PresetChanged"/>.
    /// </summary>
    public const string StackChanged = "STACK_CHANGED";

    /// <summary>
    /// FR-118, FR-128, FR-155: the stack detector's report of a version's base commit was used by the Repository Analyst (the
    /// first point where detection has a project: <c>POST /api/stack/detect</c> runs before one exists):
    /// <c>{releaseVersionId, version, baseCommitSha, suggestions[{choice, option, path, mode}], conflicts[choice], mismatches}</c>.
    /// </summary>
    public const string StackDetected = "STACK_DETECTED";

    /// <summary>
    /// FR-130, FR-133, FR-155: an Admin changed a Git host instance: <c>{instanceId, kind, change, name, baseUrl, enabled}</c>
    /// (<c>change</c>: <c>created</c>, <c>updated</c> or <c>removed</c>; never a secret). Written with <c>project_id</c> null.
    /// </summary>
    public const string GitHostInstanceChanged = "GIT_HOST_INSTANCE_CHANGED";

    /// <summary>
    /// FR-70: the Repository Analyst stored a locked <c>codebase_summary</c>: <c>{artifactId, type, version,
    /// releaseVersionId, agentRunId}</c>. No gate: the summary is auto-locked.
    /// </summary>
    public const string CodebaseSummaryCreated = "CODEBASE_SUMMARY_CREATED";

    /// <summary>
    /// FR-170, FR-193: an import finished and wrote a <c>source_items</c> version: <c>{importId, provider, itemCount, renderedBytes,
    /// releaseVersionId, artifactId, version, contentHash}</c>. Never a token, email or item body.
    /// </summary>
    public const string TrackerImportCompleted = "TRACKER_IMPORT_COMPLETED";

    /// <summary>
    /// FR-170, FR-193: an import ended without a snapshot: <c>{importId, provider, errorCode, releaseVersionId, importedBy}</c>
    /// (<c>importedBy</c>: the importer's user id, who gets <c>tracker_import_failed</c> with the Owners).
    /// </summary>
    public const string TrackerImportFailed = "TRACKER_IMPORT_FAILED";

    /// <summary>FR-173, FR-193: a person removed an import: <c>{importId, provider, itemCount, releaseVersionId, artifactId, version}</c>; the last two are null when no snapshot changed.</summary>
    public const string SourceItemsRemoved = "SOURCE_ITEMS_REMOVED";

    /// <summary>
    /// FR-180, FR-193: the Stack Analyst wrote a <c>stack_profile</c> draft: <c>{artifactId, version, releaseVersionId, agentRunId,
    /// unresolvedLayers}</c>. No repository content.
    /// </summary>
    public const string StackProfileCreated = "STACK_PROFILE_CREATED";

    /// <summary>
    /// FR-183, FR-193: an Owner approved a <c>stack_profile</c>, locking it and pinning its composition (or none, with
    /// <c>generalist</c>): <c>{artifactId, version, releaseVersionId, generalist, catalogVersion, catalogHash, stackPacks, layersChanged}</c>.
    /// </summary>
    public const string StackProfileApproved = "STACK_PROFILE_APPROVED";

    /// <summary>FR-183, FR-193: an Owner rejected a <c>stack_profile</c> draft: <c>{artifactId, version, releaseVersionId, rerun, jobId}</c> (no comment text).</summary>
    public const string StackProfileRejected = "STACK_PROFILE_REJECTED";

    // Deployments (FR-90, FR-91, §4.15): category release.

    /// <summary>
    /// FR-90, FR-91: a deployment row was recorded: <c>{deploymentId, target, provider, trigger, gitRef, gitSha,
    /// releaseVersionId, releaseId, promotedFromDeploymentId}</c>.
    /// </summary>
    public const string DeploymentCreated = "DEPLOYMENT_CREATED";

    /// <summary>
    /// §4.15: a deployment changed state: <c>{deploymentId, target, status, url, errorCode}</c> (never env values or the
    /// build log).
    /// </summary>
    public const string DeploymentUpdated = "DEPLOYMENT_UPDATED";

    /// <summary>
    /// FR-91: a deployment failed in a way Owners act on — a production deployment (the release stands; "Redeploy"), or any
    /// deployment whose Vercel token was rejected: <c>{deploymentId, target, status, errorCode, releaseVersion, gitSha,
    /// url}</c>. Owners get the <c>deployment_failed</c> notification (FR-92).
    /// </summary>
    public const string DeploymentFailed = "DEPLOYMENT_FAILED";

    /// <summary>
    /// FR-90: a preview deployment became ready: <c>{deploymentId, target, status, url, releaseVersion, gitSha}</c>. Every
    /// member gets the <c>preview_ready</c> notification, linking to the Review page (FR-92).
    /// </summary>
    public const string DeploymentPreviewReady = "DEPLOYMENT_PREVIEW_READY";

    /// <summary>
    /// FR-147, FR-155: a preview rollout finished: <c>{rolloutId, releaseVersionId, gitSha, state, components[{component,
    /// status, url}], migrationRunId}</c>.
    /// </summary>
    public const string PreviewRolloutCompleted = "PREVIEW_ROLLOUT_COMPLETED";

    /// <summary>
    /// FR-144, FR-155: a deployment target's setup finished: <c>{targetId, component, provider, resourceId, status}</c>.
    /// </summary>
    public const string DeploymentTargetConfigured = "DEPLOYMENT_TARGET_CONFIGURED";

    /// <summary>
    /// FR-144, FR-155: a deployment target failed or needs attention: <c>{targetId, component, provider, reason, errorCode}</c>
    /// (<see cref="Deployments.DeploymentTargetFailureReasons"/>). Owners get <c>deployment_target_attention</c> only when
    /// the platform lost Git access or the token is invalid (<see cref="Notifications.NotificationRules.Notifies"/>).
    /// </summary>
    public const string DeploymentTargetFailed = "DEPLOYMENT_TARGET_FAILED";

    /// <summary>FR-190, FR-193: every part of a deployment group is ready: <c>{groupId, provider, status, sharedResourceId}</c>.</summary>
    public const string DeploymentGroupConfigured = "DEPLOYMENT_GROUP_CONFIGURED";

    /// <summary>FR-190, FR-193: a deployment group's setup ended with a failure: <c>{groupId, provider, status, errorCode}</c>.</summary>
    public const string DeploymentGroupFailed = "DEPLOYMENT_GROUP_FAILED";

    /// <summary>
    /// FR-152, FR-155: a database became available through its provisioning job (created, linked, External or restored):
    /// <c>{databaseId, environment, provider, mode, status, expiresAt}</c>.
    /// </summary>
    public const string DatabaseProvisioned = "DATABASE_PROVISIONED";

    /// <summary>
    /// FR-152, FR-155: provisioning a database failed: <c>{databaseId, environment, provider, errorCode}</c>. Owners get
    /// <c>database_provisioning_failed</c>.
    /// </summary>
    public const string DatabaseProvisioningFailed = "DATABASE_PROVISIONING_FAILED";

    /// <summary>
    /// §4.21, FR-155: a database is about to go away: a Render free database within 7 days of its expiry, or a paused
    /// Supabase project: <c>{databaseId, environment, provider, reason, expiresAt}</c> (<c>reason</c>:
    /// <see cref="Databases.ManagedDatabaseRules.ExpiringReasonExpiry"/> or <see cref="Databases.ManagedDatabaseRules.ExpiringReasonPaused"/>).
    /// Owners get <c>database_expiring</c>.
    /// </summary>
    public const string DatabaseExpiring = "DATABASE_EXPIRING";

    /// <summary>FR-148, FR-155: an Owner reset the preview database: <c>{databaseId, provider, method, migrationRunId}</c>.</summary>
    public const string DatabaseReset = "DATABASE_RESET";

    /// <summary>FR-153, FR-155: a Supabase BaaS migration run started: <c>{runId, environment, releaseId, gitSha}</c>.</summary>
    public const string MigrationRunStarted = "MIGRATION_RUN_STARTED";

    /// <summary>FR-153, FR-155: a Supabase BaaS migration run succeeded: <c>{runId, environment, releaseId, gitSha, applied}</c> (<c>applied</c>: how many files).</summary>
    public const string MigrationRunCompleted = "MIGRATION_RUN_COMPLETED";

    /// <summary>
    /// FR-153, FR-154, FR-155: a migration failed: a Supabase BaaS run (<c>{runId, environment, releaseId, gitSha, errorCode}</c>)
    /// or a host-mode platform pre-deploy (<c>runId</c> null, with <c>deploymentId</c>); never SQL or row data. Owners get
    /// <c>migration_failed</c>.
    /// </summary>
    public const string MigrationRunFailed = "MIGRATION_RUN_FAILED";

    /// <summary>
    /// FR-153, §4.21: a pull request head was merged other than the commit the pre-merge production migrations ran on
    /// (Bitbucket can't pin its merge; a person merged on the host before Tevrin migrated that head):
    /// <c>{releaseId, expectedHeadSha, mergedHeadSha, mergeCommitSha}</c>, <c>expectedHeadSha</c> <c>null</c> when no pre-merge
    /// run succeeded. The production rollout's post-merge run on the merge commit applies whatever the merged head added.
    /// </summary>
    public const string MergedHeadMismatch = "MERGED_HEAD_MISMATCH";

    // Rollback (FR-44, FR-45)
    public const string RollbackCompleted = "ROLLBACK_COMPLETED";

    /// <summary>
    /// FR-51: an Admin retried a dead-lettered job: <c>{deadJobId, jobId, jobType}</c> (<c>jobId</c> is the new queued job).
    /// Written with the job's <c>project_id</c> (null for jobs without a project). Uncategorised: it is an operations
    /// record, not a lifecycle change, so it has no activity-feed category.
    /// </summary>
    public const string DeadLetterRetried = "DEAD_LETTER_RETRIED";

    /// <summary>
    /// FR-84: merge readiness of the version's PR was checked (when the pre-release gate was created, or on demand):
    /// <c>{releaseVersionId, readiness}</c> with the readiness as the API returns it. The latest one is what
    /// <c>GET /git/merge-readiness</c> returns while it is fresh. Uncategorised: an operations record, not an activity entry.
    /// </summary>
    public const string MergeReadinessChecked = "MERGE_READINESS_CHECKED";

    /// <summary>
    /// FR-457 (1.0.0): a Contributor tested a pack's HTTP tool: <c>{tool, method, host, status, durationMs, errorCode}</c>
    /// (no arguments, headers, body or secret). Written for a blocked call too. Uncategorised: an operations record.
    /// </summary>
    public const string PackToolTested = "PACK_TOOL_TESTED";

    /// <summary>FR-516, §4.120 (1.0.0): a Contributor tested a data source with real requests: <c>{rule, host, outcome,
    /// errorCode}</c> (no inputs, headers, responses or secret). Uncategorised: an operations record.</summary>
    public const string PackRuleTested = "PACK_RULE_TESTED";

    /// <summary>
    /// FR-455 (1.0.0): an Owner set, described or removed a pack secret: <c>{name, change}</c> with <c>change</c>
    /// <c>value_set</c>, <c>updated</c> or <c>removed</c>. Never the value. Uncategorised: an operations record.
    /// </summary>
    public const string PackSecretChanged = "PACK_SECRET_CHANGED";

    /// <summary>
    /// FR-624, FR-626 (1.1.0): a saved change to an engine project's pack: <c>{component, key, change, copied}</c> with
    /// <c>component</c> <c>pack</c>, <c>agent</c>, <c>artifact</c>, <c>tool</c>, <c>rule</c>, <c>flow</c>, <c>pipeline</c> or
    /// <c>secret</c>; <c>change</c> <c>created</c>, <c>updated</c>, <c>deleted</c>, <c>imported</c> or <c>discarded</c>; and
    /// <c>copied</c> true when the save made the project copy of an official pack. Never a prompt, a value or a secret.
    /// Uncategorised (not an activity entry): after commit it goes out to the project's viewers as <c>packUpdated</c>, so
    /// the Pack page and the builder refetch.
    /// </summary>
    public const string PackChanged = "PACK_CHANGED";

    /// <summary>
    /// FR-477 (1.0.0): the auth host refused a token request with <c>invalid_client</c> (unknown client, wrong secret,
    /// disabled app): <c>{clientId, ipAddress}</c>, no project. Never the secret or the request body. Uncategorised: a
    /// security record.
    /// </summary>
    public const string AppClientAuthFailed = "APP_CLIENT_AUTH_FAILED";

    /// <summary>
    /// FR-472, FR-474, FR-477 (1.0.0): a developer app was created: <c>{appId, clientId, name, via}</c> with <c>via</c>
    /// <c>api</c> (<c>POST /api/apps</c>) or <c>registration</c> (RFC 7591, <c>POST /connect/register</c>), no project.
    /// The actor is the owner. Never the secret. Uncategorised: a security record.
    /// </summary>
    public const string AppRegistered = "APP_REGISTERED";

    /// <summary>FR-472 (1.0.0): an app's owner deleted it (its client went with it): <c>{appId, clientId}</c>, no
    /// project. Uncategorised: a security record.</summary>
    public const string AppDeleted = "APP_DELETED";

    /// <summary>FR-473, FR-477 (1.0.0): an app's client secret was replaced (the old one stopped working):
    /// <c>{appId, clientId}</c>, no project. Never a secret. Uncategorised: a security record.</summary>
    public const string AppSecretRotated = "APP_SECRET_ROTATED";

    /// <summary>FR-473, FR-477 (1.0.0): an app was disabled by its owner or an admin: <c>{appId, clientId}</c>, no
    /// project. Uncategorised: a security record.</summary>
    public const string AppDisabled = "APP_DISABLED";

    /// <summary>FR-473 (1.0.0): a disabled app was enabled again: <c>{appId, clientId}</c>, no project. Uncategorised: a
    /// security record.</summary>
    public const string AppEnabled = "APP_ENABLED";

    /// <summary>FR-475 (1.0.0): a user created an initial access token: <c>{tokenId, expiresAt}</c>, no project. Never
    /// the token or its hash. Uncategorised: a security record.</summary>
    public const string AppInitialAccessTokenCreated = "APP_INITIAL_ACCESS_TOKEN_CREATED";

    /// <summary>FR-479 (1.0.0): an Owner published a pack version: <c>{packId, slug, version, contentHash, firstPublish}</c>.
    /// Uncategorised: a publishing record.</summary>
    public const string PackVersionPublished = "PACK_VERSION_PUBLISHED";

    /// <summary>FR-481 (1.0.0): an Owner or admin withdrew a pack version: <c>{packId, slug, version}</c>. Uncategorised.</summary>
    public const string PackVersionWithdrawn = "PACK_VERSION_WITHDRAWN";

    /// <summary>FR-481 (1.0.0): an Owner or admin withdrew the whole pack, or its Owner restored it: <c>{packId, slug,
    /// change}</c> with <c>change</c> <c>withdrawn</c> or <c>restored</c>. Uncategorised.</summary>
    public const string PackWithdrawn = "PACK_WITHDRAWN";

    /// <summary>FR-480, FR-484 (1.0.0): a listing changed: <c>{packId, slug, visibility, status, tags}</c> (an Owner's
    /// edit, an admin's unlist or list of an official pack, or a pack's restore). Uncategorised.</summary>
    public const string PackListingChanged = "PACK_LISTING_CHANGED";

    /// <summary>FR-482 (1.0.0): an Owner invited addresses to a pack: <c>{projectId, packId, slug, emails}</c> (only the
    /// new ones). No project, so the project's members don't see the addresses (only Owners do). Uncategorised.</summary>
    public const string PackInviteAdded = "PACK_INVITE_ADDED";

    /// <summary>FR-482 (1.0.0): an Owner removed an invited address: <c>{projectId, packId, slug, email}</c>. No project.
    /// Uncategorised.</summary>
    public const string PackInviteRemoved = "PACK_INVITE_REMOVED";

    /// <summary>FR-483 (1.0.0): an account's email was verified: <c>{userId, method}</c> with <c>method</c> <c>link</c> or
    /// <c>admin</c>. No project. Uncategorised: a security record.</summary>
    public const string EmailVerified = "EMAIL_VERIFIED";

    /// <summary>FR-486, FR-487, §4.109 (1.0.0): an app's grant for a pack changed: <c>{appId, clientId, packId, slug, change,
    /// reason?}</c> with <c>change</c> <c>granted</c>, <c>removed</c>, <c>blocked</c>, <c>unblocked</c> or <c>revoked</c>
    /// (<c>reason</c> <c>withdrawn</c> or <c>uninvited</c>). No project, so the publisher's members don't see consumers'
    /// apps in their feed. Uncategorised: a security record.</summary>
    public const string AppAccessChanged = "APP_ACCESS_CHANGED";

    /// <summary>FR-523 (1.0.0): an app's owner set, confirmed or removed the app's value for a pack secret: <c>{appId,
    /// packId, slug, name, change, confirmedHosts?}</c> with <c>change</c> <c>value_set</c>, <c>hosts_confirmed</c> or
    /// <c>removed</c>. Never the value. No project. Uncategorised: a security record.</summary>
    public const string AppPackSecretChanged = "APP_PACK_SECRET_CHANGED";

    /// <summary>FR-498 (1.0.0, M104): an app webhook was created, changed, deleted, rotated or paused after 20 failed
    /// deliveries: <c>{appId, webhookId, change, host?, events?}</c> with <c>change</c> <c>created</c>, <c>updated</c>,
    /// <c>deleted</c>, <c>secret_rotated</c> or <c>paused</c>. Never a secret or the URL's path. No project. Uncategorised: a
    /// security record.</summary>
    public const string AppWebhookChanged = "APP_WEBHOOK_CHANGED";

    /// <summary>FR-492 (1.0.0, M103): a developer app started a run in one of its workspaces: <c>{runId, pipelineId,
    /// version, subject, appId, clientId}</c>, actor <c>app:&lt;clientId&gt;</c>. A gate an app decides is
    /// <c>GATE_APPROVED</c>/<c>GATE_REJECTED</c> with <c>{gateId, type, comment, decidedBy, runId}</c> and the same actor.</summary>
    public const string AppRunStarted = "APP_RUN_STARTED";

    /// <summary>FR-588 (1.1.0): an account's password was changed on <c>auth</c> (or a Git-host account set its first one):
    /// <c>{userId, method, tokensRevoked}</c> with <c>method</c> <c>changed</c> or <c>set</c>; actor the user. Never a
    /// password. No project. Uncategorised: a security record.</summary>
    public const string PasswordChanged = "PASSWORD_CHANGED";

    /// <summary>FR-592 (1.1.0): a personal notification channel was created, changed or deleted:
    /// <c>{userId, channelId, type, change}</c> with <c>change</c> <c>created</c>, <c>updated</c> or <c>deleted</c>; actor the
    /// user. Never the address of a Slack or Teams channel, or a secret. No project. Uncategorised: a security record.</summary>
    public const string NotificationChannelChanged = "NOTIFICATION_CHANNEL_CHANGED";

    private static readonly Dictionary<EventCategory, IReadOnlyList<string>> ByCategory = new()
    {
        [EventCategory.Transition] = [PhaseChanged],
        [EventCategory.Gate] = [GateCreated, GateApproved, GateRejected, GateCancelled, GateOverdue],
        [EventCategory.Artifact] = [ArtifactCreated, ArtifactApproved, ArtifactRejected, ArtifactSuperseded, ArtifactInvalidated, ArtifactCorrupted, ArtifactRestored, CodebaseSummaryCreated, TrackerImportCompleted, TrackerImportFailed, SourceItemsRemoved, StackProfileCreated, StackProfileApproved, StackProfileRejected],
        [EventCategory.Run] = [RunStarted, RunCompleted, RunFailed, BudgetExceeded, ConnectionInvalid, ConnectionExpiring, AppRunStarted],
        [EventCategory.Step] = [StepStarted, StepCompleted, StepRejected, StepBlocked, StepUnblocked, ExecutionStarted, ExecutionPaused, ExecutionResumed, ExecutionCompleted, GitPushFailed, PullRequestOpened, PullRequestFailed, PullRequestForgotten, BuildCheckStarted, BuildCheckCompleted, BuildFixPlanned],
        [EventCategory.Review] = [ReviewStarted, ReviewCompleted, ReviewFailed],
        [EventCategory.Release] = [ReleaseStarted, ReleaseCompleted, ReleaseFailed, ReleaseAwaitingMerge, ReleaseMergedExternally, VersionStarted, DeploymentCreated, DeploymentUpdated, DeploymentFailed, DeploymentPreviewReady, PreviewRolloutCompleted, DatabaseReset, MigrationRunStarted, MigrationRunCompleted, MigrationRunFailed, MergedHeadMismatch, DeploymentTargetConfigured, DeploymentTargetFailed, DeploymentGroupConfigured, DeploymentGroupFailed, DatabaseProvisioned, DatabaseProvisioningFailed, DatabaseExpiring],
        [EventCategory.Rollback] = [RollbackCompleted],
        [EventCategory.Project] = [ProjectCreated, ProjectUpdated, ProjectDeleted, MemberAdded, MemberRoleChanged, MemberRemoved, SettingsUpdated, CommitCreditChanged, LlmBindingCleared, GitBindingCleared, GitHostInstanceChanged, PresetChanged, StackChanged, StackDetected],
        [EventCategory.Integrity] = [IntegrityAlert],
    };

    private static readonly HashSet<string> FailureTypes = new(StringComparer.Ordinal)
    {
        RunFailed,
        BudgetExceeded,
        ConnectionInvalid,
        ConnectionExpiring,
        LlmBindingCleared,
        GitBindingCleared,
        StepRejected,
        StepBlocked,
        GitPushFailed,
        PullRequestFailed,
        ReviewFailed,
        ReleaseFailed,
        DeploymentFailed,
        MigrationRunFailed,
        DeploymentTargetFailed,
        DeploymentGroupFailed,
        DatabaseProvisioningFailed,
        DatabaseExpiring,
        ArtifactCorrupted,
        IntegrityAlert,
        TrackerImportFailed,
    };

    private static readonly Dictionary<string, EventCategory> CategoryByType = ByCategory
        .SelectMany(kv => kv.Value.Select(type => (type, kv.Key)))
        .ToDictionary(x => x.type, x => x.Key, StringComparer.Ordinal);

    /// <summary>The event types in a category (FR-50 activity filter).</summary>
    public static IReadOnlyList<string> InCategory(EventCategory category) =>
        ByCategory.TryGetValue(category, out var types) ? types : [];

    /// <summary>The category of an event type; <c>null</c> for internal markers such as <see cref="DemoProjectSeeded"/> and <see cref="DemoProjectReleaseUpgraded"/>.</summary>
    public static EventCategory? CategoryOf(string type) =>
        CategoryByType.TryGetValue(type, out var category) ? category : null;

    /// <summary>FR-51: the outcome of an event type; unknown and uncategorised types are <see cref="EventOutcome.Ok"/>.</summary>
    public static EventOutcome OutcomeOf(string type) =>
        FailureTypes.Contains(type) ? EventOutcome.Failure : EventOutcome.Ok;

    /// <summary>FR-51: the event types whose outcome is <see cref="EventOutcome.Failure"/>.</summary>
    public static IReadOnlyCollection<string> Failures => FailureTypes;

    /// <summary>Every categorised event type.</summary>
    public static IReadOnlyCollection<string> AllCategorised => CategoryByType.Keys;
}
