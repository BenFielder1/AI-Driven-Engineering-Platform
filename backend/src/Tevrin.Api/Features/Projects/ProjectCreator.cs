using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tevrin.Api.Features.GitHub;
using Tevrin.Api.Features.Stack;
using Tevrin.Api.Features.Versions;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.GitHosts;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Releases;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Security;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.GitHub;
using Tevrin.Infrastructure.Llm;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Projects;

/// <summary>
/// FR-5, FR-66, FR-73, FR-86: creates a project with everything it starts with, in one <c>SaveChanges</c> (one
/// transaction): the project (refinement / active / checkpoint 1) and its release versions, the Owner membership, Git
/// settings (token encrypted), LLM settings (FR-159: the request's <c>llm</c> choice, bound to the chosen connection, or the
/// §4.24 default for the creator; never a disabled provider), empty notification settings,
/// the creation state transition (none → refinement at checkpoint 1, the anchor for a rollback to checkpoint 1) and the
/// <c>PROJECT_CREATED</c> event.
/// <list type="bullet">
/// <item><b>Scratch</b> (FR-66): one <c>in_development</c> version, the initial version (default <c>0.1.0</c>). A picked
/// GitHub repository that already has code (FR-86) is treated as an import with "Never released": the version's base is
/// the default branch head and the Repository Analyst is queued.</item>
/// <item><b>Import</b> (FR-73): the repository's tags are read (GitHub App: through the user's connection; PAT: the
/// REST API with the token; Local: the repository copied under <c>Git:Local:ImportRoot</c>) and checked
/// (<c>TAG_NOT_FOUND</c>, <c>TAG_EXISTS</c>). An <c>imported</c> version for the released tag (its tag and commit, no
/// artifacts) unless "Never released", plus the <c>in_development</c> version based on that tag's commit (or the default
/// branch head); the idea is the version's request; the Repository Analyst is queued (FR-70).</item>
/// </list>
/// <b>GitLab</b> (FR-132, FR-136, FR-141) and <b>Bitbucket</b> (FR-135, FR-136, FR-141): the picked repository is checked
/// with the creator's own connection (GitLab Developer access or higher; Bitbucket write access) and the project is bound to
/// that connection; a repository with code is built on, as on GitHub.
/// Used by <c>POST /api/projects</c> and the dev seed.
/// </summary>
public sealed partial class ProjectCreator(
    TevrinDbContext db,
    ISecretProtector secrets,
    ILlmProviderCatalog llm,
    IGitHubAppStore apps,
    GitHubRepoService gitHubRepos,
    GitHubApi gitHubApi,
    GitLab.GitLabProjectRepos gitLabRepos,
    Bitbucket.BitbucketProjectRepos bitbucketRepos,
    IWorkingCopies workingCopies,
    IWorkspaceStore workspaces,
    JobEnqueuer jobs,
    ProjectStackService stacks,
    Trackers.SourceImportService imports,
    IOptions<LocalGitOptions> localGit,
    Pipelines.SdlcLifecycle lifecycle,
    TimeProvider time,
    ILogger<ProjectCreator> logger)
{
    /// <summary>The <c>request</c> recorded on an imported baseline version (it was never developed in Tevrin).</summary>
    public const string ImportedRequest = "Imported baseline.";

    public async Task<Result<Project>> CreateAsync(CreateProjectRequest request, Guid ownerId, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var git = request.Git;

        // FR-82: github_app is the default mode once an App exists (the wizard sends a mode; 0.1.0 clients a provider).
        GitProvider? sentMode = git.ModeSent ? git.Mode : null;
        GitProvider? sentProvider = git.ProviderSent ? git.Provider : null;
        if (sentMode is null && sentProvider is null && await apps.GetAsync(cancellationToken) is not null)
        {
            sentMode = GitProvider.GithubApp;
        }

        var mode = ProjectSettingsRules.ResolveGitMode(sentMode, sentProvider, prefix: "git.");
        var gitProvider = mode.IsSuccess ? mode.Value : GitProvider.Local;
        var validation = Validation.Combine(
            ProjectRules.ValidateNew(request.Name, request.Idea, request.ComplianceThreshold),
            mode.IsFailure ? Result.Failure(mode.Error!) : Result.Success(),
            ProjectSettingsRules.ValidateGit(gitProvider, git.RepoUrl, git.DefaultBranch?.Trim(), git.Token, clearToken: false, prefix: "git."),
            gitProvider == GitProvider.GithubApp
                ? ProjectSettingsRules.ValidateAppRepo(git.InstallationId, git.RepoFullName, git.RepoUrl, git.Token, prefix: "git.")
                : Result.Success(),
            // FR-132, FR-136: a GitLab repository from the picker, bound to the caller's own connection.
            gitProvider switch
            {
                GitProvider.Gitlab => GitLabProjectRules.ValidateCreate(git.InstanceId, git.ConnectionId, git.RepoId, git.RepoFullName, git.RepoUrl, git.Token, git.InstallationId, prefix: "git."),

                // FR-135, FR-136: a Bitbucket repository from the picker (UUID and workspace/slug), bound to the caller's own connection.
                GitProvider.Bitbucket => BitbucketProjectRules.ValidateCreate(git.InstanceId, git.ConnectionId, git.RepoId, git.RepoFullName, git.RepoUrl, git.Token, git.InstallationId, prefix: "git."),
                _ => BitbucketProjectRules.ValidateNotSent(gitProvider, git.InstanceId, git.ConnectionId, git.RepoId, prefix: "git."),
            },
            ImportRules.ValidateSource(request.Source, request.Import is not null, request.InitialVersion is not null, git.LocalSourcePath is not null, gitProvider),
            ProjectRules.ValidateStackSource(request.StackSource == StackSource.Infer, request.Stack is not null, request.Deployment is not null));
        if (validation.IsFailure)
        {
            return Result.Failure<Project>(validation.Error!);
        }

        // FR-157, FR-159: the LLM choice (or the default), checked before anything is read from a repository.
        var llmPlan = await PlanLlmAsync(request.Llm, ownerId, cancellationToken);
        if (llmPlan.IsFailure)
        {
            return Result.Failure<Project>(llmPlan.Error!);
        }

        // FR-114–FR-117: the wizard's Stack step, a stack composition validated with R5 for the repository's host and
        // pinned on the version to develop (none: "No stack (general)").
        StackComposition? stack = null;
        if (request.Stack is { } stackRequest)
        {
            // FR-136: a GitLab repo's VCS pick carries its instance (a self-managed instance limits the hosts, §4.17).
            var repoHost = await stacks.RepoHostAsync(gitProvider, gitProvider == GitProvider.Gitlab ? git.InstanceId : null, cancellationToken);
            var resolved = stacks.Resolve(stackRequest, repoHost, "stack.");
            if (resolved.IsFailure)
            {
                return Result.Failure<Project>(resolved.Error!);
            }

            stack = resolved.Value;
        }

        // FR-171: the imports are checked now and queued with the project; a failed import never blocks creation.
        var plannedImports = await imports.PlanAsync(ownerId, request.SourceImports, "sourceImports", connectionRequired: false, cancellationToken);
        if (plannedImports.IsFailure)
        {
            return Result.Failure<Project>(plannedImports.Error!);
        }

        var now = time.GetUtcNow();
        var project = new Project
        {
            Name = request.Name.Trim(),
            Idea = request.Idea.Trim(),
            CurrentPhase = LifecycleState.Initial.Phase,
            Status = LifecycleState.Initial.Status,
            Checkpoint = LifecycleState.Initial.Version,
            ApprovalMode = request.ApprovalMode,
            ComplianceThreshold = request.ComplianceThreshold,
            MaxFilesPerStep = request.MaxFilesPerStep,
            MaxReviewCycles = request.MaxReviewCycles,
            MaxBuildFixAttempts = request.MaxBuildFixAttempts,
            TokenBudget = request.TokenBudget,
            CreatedAt = now,
            UpdatedAt = now,
        };

        Result<RepositoryStart> start = request.Source == ProjectSource.Import
            ? await ImportStartAsync(request, project, gitProvider, ownerId, cancellationToken)
            : await ScratchStartAsync(request, gitProvider, ownerId, cancellationToken);
        if (start.IsFailure)
        {
            return Result.Failure<Project>(start.Error!);
        }

        // FR-178, §4.27: a version that infers its stack starts in analysis, and needs a base commit with code.
        var initial = lifecycle.Start(request.StackSource == StackSource.Infer, (start.Value.ReleasedCommit ?? start.Value.HeadCommit) is not null);
        if (initial.IsFailure)
        {
            if (start.Value.LocalCopy)
            {
                workspaces.TryDelete(project.Id);
            }

            return Result.Failure<Project>(initial.Error!);
        }

        project.CurrentPhase = initial.Value.Phase;
        project.Status = initial.Value.Status;

        try
        {
            return await SaveAsync(request, project, start.Value, stack, llmPlan.Value, gitProvider, plannedImports.Value, ownerId, actor, now, cancellationToken);
        }
        catch
        {
            if (start.Value.LocalCopy)
            {
                // The Local import's working copy belongs to a project that was never created.
                workspaces.TryDelete(project.Id);
            }

            throw;
        }
    }

    /// <summary>The new project's LLM settings (FR-159): provider, models, the bound connection, and whether it was the default.</summary>
    internal sealed record LlmPlan(
        LlmProvider Provider,
        string DefaultModel,
        IReadOnlyDictionary<string, string> ModelsByAgent,
        LlmConnectionRef? Binding,
        bool Defaulted);

    /// <summary>
    /// FR-157, FR-159, §4.24: the LLM settings of a project created by <paramref name="ownerId"/>.
    /// <list type="bullet">
    /// <item>No <paramref name="choice"/>: <see cref="ILlmProviderCatalog.DefaultForNewProject"/> for the creator's
    /// connections (<c>LLM_PROVIDER_UNAVAILABLE</c> when no enabled provider is usable), with the provider's configured models.</item>
    /// <item>A choice: the provider must be enabled (<c>LLM_PROVIDER_UNAVAILABLE</c>), the models non-blank (<c>VALIDATION</c>),
    /// a sent connection the creator's own for that provider (<see cref="LlmConnectionRules.CanBind"/>: <c>NOT_FOUND</c>,
    /// <c>CREDENTIAL_NOT_OWNER</c>, <c>VALIDATION</c>), and the provider usable by the creator (<c>LLM_PROVIDER_UNAVAILABLE</c>).</item>
    /// </list>
    /// A provider that needs a key and has no usable system key is bound to the sent connection, else to the creator's newest
    /// valid connection for it, so the first run has a key (FR-79 binding semantics). Connections whose last check failed
    /// (<c>invalid</c>) count for nothing here: not for availability, the default, or the fallback binding.
    /// </summary>
    internal async Task<Result<LlmPlan>> PlanLlmAsync(CreateProjectLlmRequest? choice, Guid ownerId, CancellationToken cancellationToken)
    {
        var connections = await db.LlmCredentials.AsNoTracking()
            .Where(c => c.UserId == ownerId)
            .OrderByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.Id)
            .Where(c => c.Status != LlmCredentialStatus.Invalid) // FR-159: an invalid connection doesn't make a provider usable
            .Select(c => new { c.Id, c.UserId, c.Provider })
            .ToListAsync(cancellationToken);
        LlmConnectionRef? NewestConnection(LlmProvider provider) =>
            connections
                .Where(c => c.Provider == provider)
                .Select(c => new LlmConnectionRef(c.Id, c.UserId, c.Provider))
                .FirstOrDefault();
        bool NeedsBinding(LlmProvider provider) => ProjectSettingsRules.RequiresApiKey(provider) && !llm.HasSystemKey(provider);

        if (choice is null)
        {
            var chosen = llm.DefaultForNewProject([.. connections.Select(c => c.Provider)]);
            if (chosen.IsFailure)
            {
                return Result.Failure<LlmPlan>(chosen.Error!);
            }

            var provider = chosen.Value;
            return Result.Success(new LlmPlan(
                provider,
                llm.DefaultModel(provider),
                llm.DefaultAgentModels(provider),
                NeedsBinding(provider) ? NewestConnection(provider) : null,
                Defaulted: true));
        }

        var enabled = LlmProviderRules.IsEnabled(choice.Provider, llm.IsEnabled(choice.Provider));
        if (enabled.IsFailure)
        {
            return Result.Failure<LlmPlan>(enabled.Error!);
        }

        var sentModels = choice.ModelsByAgent is { } dto ? ProjectMapping.FromAgentModels(dto) : null;
        var models = ProjectSettingsRules.ValidateLlm(
            choice.Provider,
            choice.DefaultModel,
            sentModels?.ToDictionary(m => m.FieldName, m => m.Model),
            hasSystemKey: true,
            hasBindingAfter: true,
            providerChanged: false,
            prefix: "llm.");
        if (models.IsFailure)
        {
            return Result.Failure<LlmPlan>(models.Error!);
        }

        LlmConnectionRef? binding = null;
        if (choice.CredentialId is { } credentialId)
        {
            var connection = await db.LlmCredentials.AsNoTracking()
                .Where(c => c.Id == credentialId)
                .Select(c => new LlmConnectionRef(c.Id, c.UserId, c.Provider))
                .FirstOrDefaultAsync(cancellationToken);
            var allowed = LlmConnectionRules.CanBind(ownerId, ProjectRole.Owner, connection, choice.Provider);
            if (allowed.IsFailure)
            {
                var error = allowed.Error!;
                return Result.Failure<LlmPlan>(error.Code == ErrorCodes.Validation
                    ? error with { Details = [.. error.Details.Select(d => "llm." + d)] }
                    : error with { Field = "llm.credentialId" });
            }

            binding = connection;
        }

        var usable = LlmProviderRules.CanChoose(choice.Provider, llm.Availability(choice.Provider, connections.Count(c => c.Provider == choice.Provider)));
        if (usable.IsFailure)
        {
            return Result.Failure<LlmPlan>(usable.Error!);
        }

        if (binding is null && NeedsBinding(choice.Provider))
        {
            binding = NewestConnection(choice.Provider);
        }

        var modelsByAgent = sentModels is not null
            ? sentModels.Where(m => m.Model is not null).ToDictionary(m => m.Agent, m => m.Model!.Trim(), StringComparer.Ordinal)
            : new Dictionary<string, string>(llm.DefaultAgentModels(choice.Provider), StringComparer.Ordinal);
        return Result.Success(new LlmPlan(choice.Provider, choice.DefaultModel.Trim(), modelsByAgent, binding, Defaulted: false));
    }

    /// <summary>What the repository gives the new project: its versions, base commit, default branch and the App repo.</summary>
    private sealed record RepositoryStart(
        SemVer DevelopmentVersion,
        string? ReleasedTag,
        SemVer? ReleasedVersion,
        string? ReleasedCommit,
        string? HeadCommit,
        string? DefaultBranch,
        VerifiedAppRepo? AppRepo,
        bool LocalCopy,
        bool Imported)
    {
        /// <summary>FR-136: the GitLab or Bitbucket repository bound to the project (gitlab, bitbucket mode).</summary>
        public HostRepo? GitLabRepo { get; init; }
    }

    /// <summary>
    /// FR-136: a GitLab or Bitbucket repository checked for binding: the host instance, the binding connection and its owner,
    /// the host's repo id and full path, default branch, web URL, head and whether it has code.
    /// </summary>
    private sealed record HostRepo(
        Guid InstanceId, Guid ConnectionId, Guid OwnerUserId, string RepoId, string FullName, string DefaultBranch, string WebUrl, string? HeadSha, bool HasCode)
    {
        public static HostRepo From(GitLab.VerifiedGitLabRepo r) =>
            new(r.InstanceId, r.ConnectionId, r.OwnerUserId, r.RepoId, r.FullName, r.DefaultBranch, r.WebUrl, r.HeadSha, r.HasCode);

        public static HostRepo From(Bitbucket.VerifiedBitbucketRepo r) =>
            new(r.InstanceId, r.ConnectionId, r.OwnerUserId, r.RepoId, r.FullName, r.DefaultBranch, r.WebUrl, r.HeadSha, r.HasCode);
    }

    /// <summary>FR-66, FR-82, FR-86: the initial version; a picked App repository is verified (and checked for code).</summary>
    private async Task<Result<RepositoryStart>> ScratchStartAsync(CreateProjectRequest request, GitProvider gitProvider, Guid ownerId, CancellationToken cancellationToken)
    {
        var git = request.Git;
        VerifiedAppRepo? appRepo = null;
        HostRepo? gitLabRepo = null;
        if (ProjectSettingsRules.IsGitHost(gitProvider))
        {
            var checkedRepo = await VerifyHostAsync(gitProvider, git, ownerId, cancellationToken);
            if (checkedRepo.IsFailure)
            {
                return Result.Failure<RepositoryStart>(checkedRepo.Error!);
            }

            gitLabRepo = checkedRepo.Value;
        }

        if (gitProvider == GitProvider.GithubApp)
        {
            var verified = await gitHubRepos.VerifyProjectRepoAsync(ownerId, git.InstallationId!.Value, git.RepoFullName!.Trim(), cancellationToken);
            if (verified.IsFailure)
            {
                return Result.Failure<RepositoryStart>(verified.Error!);
            }

            appRepo = verified.Value;
        }

        var initial = ReleaseVersionRules.Parse(request.InitialVersion ?? ReleaseVersionRules.DefaultInitialVersion, "initialVersion");
        if (initial.IsFailure)
        {
            return Result.Failure<RepositoryStart>(initial.Error!);
        }

        // FR-86: a repository that already has code is built on: "Never released", based on its default branch head.
        var head = appRepo is { HasCode: true } ? appRepo.HeadSha : gitLabRepo is { HasCode: true } ? gitLabRepo.HeadSha : null;
        return Result.Success(new RepositoryStart(initial.Value, null, null, null, head, appRepo?.DefaultBranch ?? gitLabRepo?.DefaultBranch, appRepo, LocalCopy: false, Imported: false)
        {
            GitLabRepo = gitLabRepo,
        });
    }

    /// <summary>FR-73: the import's versions, checked against the repository's tags.</summary>
    private async Task<Result<RepositoryStart>> ImportStartAsync(CreateProjectRequest request, Project project, GitProvider gitProvider, Guid ownerId, CancellationToken cancellationToken)
    {
        var git = request.Git;
        var parsed = ImportRules.ParseVersions(request.Import!.ReleasedTag, request.Import.DevelopmentVersion, project.TagPrefix);
        if (parsed.IsFailure)
        {
            return Result.Failure<RepositoryStart>(parsed.Error!);
        }

        var versions = parsed.Value;

        // The tags the checks are about: the released one and the development version's (exact lookups on GitHub).
        string[] wanted = [.. new[] { versions.ReleasedTag, ReleaseVersionRules.Tag(project.TagPrefix, versions.DevelopmentVersion) }.OfType<string>()];
        var repository = gitProvider switch
        {
            GitProvider.GithubApp => await AppRepositoryAsync(git, ownerId, wanted, cancellationToken),
            GitProvider.GithubPat => await PatRepositoryAsync(git, wanted, cancellationToken),
            GitProvider.Gitlab or GitProvider.Bitbucket => await HostRepositoryAsync(gitProvider, git, ownerId, wanted, cancellationToken),
            _ => await LocalRepositoryAsync(git, project.Id, cancellationToken),
        };
        if (repository.IsFailure)
        {
            return Result.Failure<RepositoryStart>(repository.Error!);
        }

        var found = repository.Value;
        var checkedTags = ImportRules.CheckAgainstRepository(versions, [.. found.Tags.Select(t => t.Tag)], project.TagPrefix);
        if (checkedTags.IsFailure)
        {
            if (found.LocalCopy)
            {
                workspaces.TryDelete(project.Id);
            }

            return Result.Failure<RepositoryStart>(checkedTags.Error!);
        }

        var releasedCommit = versions.ReleasedTag is { } tag ? found.Tags.First(t => t.Tag == tag).Commit : null;
        return Result.Success(new RepositoryStart(
            versions.DevelopmentVersion,
            versions.ReleasedTag,
            versions.ReleasedVersion,
            releasedCommit,
            found.HeadCommit,
            found.DefaultBranch,
            found.AppRepo,
            found.LocalCopy,
            Imported: true)
        {
            GitLabRepo = found.GitLabRepo,
        });
    }

    /// <summary>A repository to import: its tags (with their commits), default branch head and branch.</summary>
    private sealed record FoundRepository(IReadOnlyList<ReleaseTagRef> Tags, string? HeadCommit, string? DefaultBranch, VerifiedAppRepo? AppRepo, bool LocalCopy)
    {
        public HostRepo? GitLabRepo { get; init; }
    }

    /// <summary>
    /// FR-132, FR-135, FR-136: the picked GitLab or Bitbucket repository, checked for binding with the caller's own
    /// connection.
    /// </summary>
    private async Task<Result<HostRepo>> VerifyHostAsync(GitProvider provider, CreateProjectGitRequest git, Guid ownerId, CancellationToken cancellationToken)
    {
        if (provider == GitProvider.Bitbucket)
        {
            var bitbucket = await bitbucketRepos.VerifyAsync(ownerId, ProjectRole.Owner, git.ConnectionId!.Value, git.RepoId!.Trim(), git.RepoFullName!.Trim(), "git.", cancellationToken);
            return bitbucket.IsFailure ? Result.Failure<HostRepo>(bitbucket.Error!) : Result.Success(HostRepo.From(bitbucket.Value));
        }

        var gitLab = await gitLabRepos.VerifyAsync(ownerId, ProjectRole.Owner, git.InstanceId!.Value, git.ConnectionId!.Value, git.RepoId!.Trim(), "git.", cancellationToken);
        return gitLab.IsFailure ? Result.Failure<HostRepo>(gitLab.Error!) : Result.Success(HostRepo.From(gitLab.Value));
    }

    /// <summary>FR-141: the picked GitLab or Bitbucket repository (verified for binding) and which of <paramref name="wanted"/> exist.</summary>
    private async Task<Result<FoundRepository>> HostRepositoryAsync(
        GitProvider provider, CreateProjectGitRequest git, Guid ownerId, IReadOnlyList<string> wanted, CancellationToken cancellationToken)
    {
        var checkedRepo = await VerifyHostAsync(provider, git, ownerId, cancellationToken);
        if (checkedRepo.IsFailure)
        {
            return Result.Failure<FoundRepository>(checkedRepo.Error!);
        }

        var repo = checkedRepo.Value;
        var tags = repo.HeadSha is null
            ? Result.Success<IReadOnlyList<(string Tag, string Commit)>>([])
            : provider == GitProvider.Bitbucket
                ? await bitbucketRepos.FindTagsAsync(ownerId, repo.ConnectionId, repo.FullName, wanted, cancellationToken)
                : await gitLabRepos.FindTagsAsync(ownerId, repo.ConnectionId, repo.RepoId, wanted, cancellationToken);
        if (tags.IsFailure)
        {
            return Result.Failure<FoundRepository>(tags.Error!);
        }

        return Result.Success(new FoundRepository([.. tags.Value.Select(t => new ReleaseTagRef(t.Tag, t.Commit))], repo.HeadSha, repo.DefaultBranch, null, LocalCopy: false)
        {
            GitLabRepo = repo,
        });
    }

    /// <summary>FR-73 (GitHub App): the picked repository, verified for the caller (<c>GITHUB_APP_NOT_INSTALLED</c>), and which of <paramref name="wanted"/> exist.</summary>
    private async Task<Result<FoundRepository>> AppRepositoryAsync(CreateProjectGitRequest git, Guid ownerId, IReadOnlyList<string> wanted, CancellationToken cancellationToken)
    {
        var verified = await gitHubRepos.VerifyProjectRepoAsync(ownerId, git.InstallationId!.Value, git.RepoFullName!.Trim(), cancellationToken);
        if (verified.IsFailure)
        {
            return Result.Failure<FoundRepository>(verified.Error!);
        }

        var repo = verified.Value;
        var slash = repo.FullName.IndexOf('/', StringComparison.Ordinal);
        var tags = await gitHubRepos.FindTagsAsync(ownerId, repo.FullName[..slash], repo.FullName[(slash + 1)..], wanted, cancellationToken);
        if (tags.IsFailure)
        {
            return Result.Failure<FoundRepository>(tags.Error!);
        }

        return Result.Success(new FoundRepository(
            [.. tags.Value.Select(t => new ReleaseTagRef(t.Tag, t.Commit))],
            repo.HeadSha,
            repo.DefaultBranch,
            repo,
            LocalCopy: false));
    }

    /// <summary>FR-73 (PAT, FR-83): the repository's default branch, head and tags through the REST API with the token.</summary>
    private async Task<Result<FoundRepository>> PatRepositoryAsync(CreateProjectGitRequest git, IReadOnlyList<string> wanted, CancellationToken cancellationToken)
    {
        if (!ProjectSettingsRules.TryParseGitHubRepo(ProjectSettingsRules.NormalizeRepoUrl(GitProvider.GithubPat, git.RepoUrl), out var repo))
        {
            return Result.Failure<FoundRepository>(new DomainError(ErrorCodes.Validation, "The Git settings are invalid.") { Details = ["git.repoUrl: Use https://github.com/owner/repo."] });
        }

        var token = git.Token ?? string.Empty;
        try
        {
            var repository = await gitHubApi.FindRepositoryAsync(token, repo.Owner, repo.Name, cancellationToken);
            if (repository is null)
            {
                return Result.Failure<FoundRepository>(new DomainError(ErrorCodes.NotFound, "The repository was not found, or the token can't access it."));
            }

            var root = await gitHubApi.ReadBranchRootAsync(token, repository.Owner, repository.Name, repository.DefaultBranch, cancellationToken);
            var tags = new List<ReleaseTagRef>();
            foreach (var tag in root is null ? [] : wanted)
            {
                if (await gitHubApi.FindTagCommitAsync(token, repository.Owner, repository.Name, tag, cancellationToken) is { } sha)
                {
                    tags.Add(new ReleaseTagRef(tag, sha));
                }
            }

            return Result.Success(new FoundRepository(
                tags,
                root?.HeadSha,
                repository.DefaultBranch,
                null,
                LocalCopy: false));
        }
        catch (GitHubApiException ex)
        {
            LogImportLookupFailed(logger, ex.Status, ex.Kind);
            return Result.Failure<FoundRepository>(ex.Kind is GitHubFailureKind.Unauthorized or GitHubFailureKind.Forbidden
                ? new DomainError(ErrorCodes.Validation, "GitHub refused the token.") { Details = [$"git.token: {ex.Message}"] }
                : new DomainError(ErrorCodes.UpstreamError, $"GitHub failed or couldn't be reached. {ex.Message}"));
        }
    }

    /// <summary>
    /// FR-73, §8 Testing (Local): the directory under <c>Git:Local:ImportRoot</c> (not set → <c>VALIDATION</c>) is copied
    /// into the new project's working copy with its history and tags; its tags are then those of the copy.
    /// </summary>
    private async Task<Result<FoundRepository>> LocalRepositoryAsync(CreateProjectGitRequest git, Guid projectId, CancellationToken cancellationToken)
    {
        var source = ImportRules.ResolveLocalSource(localGit.Value.ImportRoot, git.LocalSourcePath);
        if (source.IsFailure)
        {
            return Result.Failure<FoundRepository>(source.Error!);
        }

        try
        {
            var imported = await workingCopies.ImportLocalAsync(projectId, source.Value, cancellationToken);
            return Result.Success(new FoundRepository(imported.Tags, imported.HeadSha, imported.DefaultBranch, null, LocalCopy: true));
        }
        catch (Exception ex) when (ex is WorkingCopyException or GitCommandException or IOException or UnauthorizedAccessException)
        {
            LogLocalImportFailed(logger, ex.GetType().Name);
            workspaces.TryDelete(projectId);
            const string message = "The directory isn't a Git repository with a commit on its default branch, or it couldn't be copied.";
            return Result.Failure<FoundRepository>(new DomainError(ErrorCodes.Validation, message) { Details = [$"git.localSourcePath: {message}"] });
        }
    }

    private async Task<Result<Project>> SaveAsync(
        CreateProjectRequest request,
        Project project,
        RepositoryStart start,
        StackComposition? stack,
        LlmPlan llmPlan,
        GitProvider gitProvider,
        IReadOnlyList<Trackers.PlannedImport> plannedImports,
        Guid ownerId,
        string actor,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var git = request.Git;
        var appRepo = start.AppRepo;
        var gitLabRepo = start.GitLabRepo;
        project.Slug = await UniqueSlugAsync(project.Name, project.Id, cancellationToken);

        var versions = new List<ReleaseVersion>();
        if (start.ReleasedVersion is { } released)
        {
            // FR-73: the baseline Tevrin never developed: its tag and commit, no artifacts.
            versions.Add(new ReleaseVersion
            {
                ProjectId = project.Id,
                Version = released.ToString(),
                Status = ReleaseVersionStatus.Imported,
                Tag = start.ReleasedTag,
                TagPrefix = project.TagPrefix,
                MergeCommitSha = start.ReleasedCommit,
                Request = ImportedRequest,
                StartedBy = ownerId,
                CreatedAt = now.AddTicks(-10),
                ReleasedAt = now.AddTicks(-10),
            });
        }

        var version = new ReleaseVersion
        {
            ProjectId = project.Id,
            Version = start.DevelopmentVersion.ToString(),
            Status = ReleaseVersionStatus.InDevelopment,
            TagPrefix = project.TagPrefix,
            Request = project.Idea,
            StartedBy = ownerId,
            CreatedAt = now,

            // FR-73: an import builds on the released tag's commit (or, "Never released", the default branch head); FR-86:
            // so does a scratch project on a repository with code. The Repository Analyst reads the repo at this commit.
            BaseTag = start.ReleasedTag,
            BaseCommitSha = start.ReleasedCommit ?? start.HeadCommit,

            // FR-178: the composition stays null until the stack_profile is approved in analysis.
            StackSource = request.StackSource ?? StackSource.Manual,
        };
        ProjectStackService.Pin(version, stack);
        stacks.SyncPacks(project, stack);
        versions.Add(version);
        project.CurrentReleaseVersionId = version.Id;
        ReleaseVersionScope.Refresh(project, versions);

        var provider = llmPlan.Provider;
        if (llmPlan.Defaulted && provider != llm.ConfiguredDefault)
        {
            LogDefaultFallback(logger, llm.ConfiguredDefault, provider);
        }

        db.Projects.Add(project);
        db.ReleaseVersions.AddRange(versions);
        db.ProjectMembers.Add(new ProjectMembership { ProjectId = project.Id, UserId = ownerId, Role = ProjectRole.Owner, CreatedAt = now });
        db.ProjectGitSettings.Add(new ProjectGitSettings
        {
            ProjectId = project.Id,
            Provider = gitProvider,
            RepoUrl = gitLabRepo?.WebUrl ?? ProjectSettingsRules.NormalizeRepoUrl(gitProvider, git.RepoUrl),
            DefaultBranch = DefaultBranchFor(git.DefaultBranch!.Trim(), start.DefaultBranch), // validated above
            TokenEncrypted = gitProvider == GitProvider.GithubApp || string.IsNullOrEmpty(git.Token) ? null : secrets.Protect(git.Token),
            InstallationId = appRepo?.InstallationId,
            RepoId = appRepo?.RepoId,
            RepoFullName = appRepo?.FullName ?? gitLabRepo?.FullName,

            // FR-136: a GitLab or Bitbucket project is bound to the creator's connection (the binding Owner).
            InstanceId = gitLabRepo?.InstanceId,
            GitConnectionId = gitLabRepo?.ConnectionId,
            BoundByUserId = gitLabRepo?.OwnerUserId,
            ExternalRepoId = gitLabRepo?.RepoId,
        });
        db.ProjectLlmSettings.Add(new ProjectLlmSettings
        {
            ProjectId = project.Id,
            Provider = provider,
            DefaultModel = llmPlan.DefaultModel,
            ModelsByAgent = new Dictionary<string, string>(llmPlan.ModelsByAgent, StringComparer.Ordinal),

            // FR-79, FR-159: the binding Owner is the connection's owner (the creator).
            CredentialId = llmPlan.Binding?.Id,
            BoundByUserId = llmPlan.Binding?.UserId,
        });
        db.ProjectNotificationSettings.Add(new ProjectNotificationSettings { ProjectId = project.Id, Channels = [] });
        db.StateTransitions.Add(new StateTransition
        {
            ProjectId = project.Id,
            ReleaseVersionId = version.Id,
            FromPhase = null,
            ToPhase = project.CurrentPhase,
            Actor = actor,
            Reason = ProjectRules.CreatedReason,
            Checkpoint = project.Checkpoint,
            Kind = PipelineTransitionKinds.Start,
            CreatedAt = now,
        });
        db.AddEvent(
            EventTypes.ProjectCreated,
            project.Id,
            new
            {
                projectId = project.Id,
                name = project.Name,
                actor,
                source = request.Source,
                repoFullName = appRepo?.FullName ?? gitLabRepo?.FullName,
                repoHasCode = appRepo?.HasCode ?? gitLabRepo?.HasCode,
                importedTag = start.Imported ? start.ReleasedTag : null,
                developmentVersion = version.Version,
                stackPacks = project.StackPacks,
                catalogVersion = version.CatalogVersion,
            },
            actor,
            now);

        // FR-70: a version with existing code starts with the Repository Analyst.
        if (version.BaseCommitSha is not null)
        {
            await jobs.EnqueueAsync(SdlcJobTypes.RepositoryAnalysis, new RepositoryAnalysisJobPayload(project.Id, version.Id), project.Id, cancellationToken, now);
        }

        foreach (var planned in plannedImports)
        {
            imports.Queue(project.Id, version.Id, planned, ownerId, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        LogCreated(logger, project.Id, provider, gitProvider, request.Source);
        return Result.Success(project);
    }

    /// <summary>
    /// The stored default branch: for a picked GitHub repository (or an imported one) the wizard's default (<c>main</c>)
    /// gives way to the repository's own default branch; an explicit other branch is kept.
    /// </summary>
    private static string DefaultBranchFor(string requested, string? repositoryDefault) =>
        repositoryDefault is not null && requested == ProjectSettingsRules.DefaultBranch ? repositoryDefault : requested;

    /// <summary>Slugs carry 6 hex characters of the (random part of the) id; on the rare collision, 12.</summary>
    private async Task<string> UniqueSlugAsync(string name, Guid id, CancellationToken cancellationToken)
    {
        var slug = ProjectRules.Slug(name, id);
        if (await db.Projects.AnyAsync(p => p.Slug == slug, cancellationToken))
        {
            slug = ProjectRules.Slug(name, id, ProjectRules.SlugLongSuffixLength);
        }

        return slug;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Project {ProjectId} created (LLM provider {LlmProvider}, Git provider {GitProvider}, source {Source})")]
    private static partial void LogCreated(ILogger logger, Guid projectId, LlmProvider llmProvider, GitProvider gitProvider, ProjectSource source);

    [LoggerMessage(Level = LogLevel.Information, Message = "Default LLM provider {ConfiguredProvider} has no API key configured or isn't usable by the creator; the new project uses {Provider}")]
    private static partial void LogDefaultFallback(ILogger logger, LlmProvider configuredProvider, LlmProvider provider);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the repository to import failed (HTTP {Status}, {Kind})")]
    private static partial void LogImportLookupFailed(ILogger logger, int? status, GitHubFailureKind kind);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The local repository could not be imported ({ExceptionType})")]
    private static partial void LogLocalImportFailed(ILogger logger, string exceptionType);
}
