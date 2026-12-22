import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../../api/client'
import { checkTagPrefix } from '../../../features/projects/settings/release-settings-rules'
import { antiforgeryFailure, authDb, currentUser, unauthenticated } from '../auth'
import { bitbucketRefsOf, findBitbucketRepo } from '../bitbucket'
import { applyVercelSetup, seedHostsFromComposition } from '../deployments'
import { findGitLabRepo, gitlabRefsOf } from '../gitlab'
import { checkCreateLlm } from '../llm'
import { problem } from '../problem'
import { packsOf, validateComposition } from '../stack-catalog'
import { access, forbidden, importVersions, isOwnerLevel, listFiltered, ownerMutation, record, scratchVersions, touch, validation } from './access'
import { applyCreateLlm, channelDto, developmentVersionOf, llmDto, outOfBuildFixRange, outOfParallelStepRange, outOfStepToolCallRange, planChannels, projectDto, roleOf, seedProject, slugify, stateDto, toMember, toSummary } from './model'
import { bindingOf, bitbucketGitSettings, checkBitbucketBinding, checkGitLabBinding, gitDto, gitlabGitSettings, type GitSettings, gitSettings, instanceRef, type Member, type Project, projectsDb, repoVcsOfMode, type State, type StoredMember } from './store'

/** FR-436: the project, member and settings handlers (FR-8, FR-9, FR-10). */

export const projectHandlers = [
  // ---- Projects ----
  // §7.2: the KPI row over the projects matching the list's filters (mirrors GetProjectKpis).
  http.get('*/api/projects/kpis', ({ request }) => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const items = listFiltered(user, new URL(request.url).searchParams)
    return HttpResponse.json<Schemas['ProjectKpisDto']>({
      total: items.length,
      active: items.filter((p) => p.status !== 'released').length,
      inReview: items.filter((p) => p.status === 'reviewing').length,
      awaitingGates: items.reduce((n, p) => n + p.gates.filter((g) => g.status === 'pending').length, 0),
      released: items.filter((p) => p.status === 'released').length,
    })
  }),

  http.get('*/api/projects', ({ request }) => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const q = new URL(request.url).searchParams
    const page = Number(q.get('page') ?? 1)
    const limit = Number(q.get('limit') ?? 20)
    const sortBy = q.get('sortBy') ?? 'updated'
    const dir = q.get('sortOrder') === 'asc' ? 1 : -1
    const items = listFiltered(user, q)
      .sort((a, b) => {
        const key = sortBy === 'name' ? 'name' : sortBy === 'created' ? 'createdAt' : 'updatedAt'
        return a[key].localeCompare(b[key]) * dir
      })
    return HttpResponse.json<Schemas['PagedResultOfProjectSummaryDto']>({
      items: items.slice((page - 1) * limit, page * limit).map((p) => toSummary(p, user.id)),
      page,
      limit,
      total: items.length,
    })
  }),

  http.post('*/api/projects', async ({ request }) => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const body = (await record(request)) as Schemas['CreateProjectRequest']
    const errors: Record<string, string[]> = {}
    if (!body.name.trim()) {
      errors.name = ['The name is required.']
    }
    if (outOfBuildFixRange(body.maxBuildFixAttempts)) {
      errors.maxBuildFixAttempts = ['Max build fix attempts must be between 0 and 10.']
    }
    const mode = body.git.mode ?? body.git.provider
    if (!mode) {
      errors['git.mode'] = ['Choose github_app, github_pat or local.']
    }
    if (mode === 'github_pat' && !body.git.repoUrl) {
      errors['git.repoUrl'] = ['A repository URL is required for GitHub.']
    }
    if (mode === 'github_app' && (!body.git.installationId || !body.git.repoFullName)) {
      errors['git.repoFullName'] = ['Pick a repository the Tevrin GitHub App is installed on.']
    }
    if (mode === 'gitlab') {
      if (!body.git.instanceId) {
        errors['git.instanceId'] = ['The GitLab instance is required.']
      }
      if (!body.git.connectionId) {
        errors['git.connectionId'] = ['Pick one of your GitLab connections.']
      }
      if (!body.git.repoId) {
        errors['git.repoId'] = ['Pick a GitLab project.']
      }
      if ((body.git.repoFullName ?? '').length > 255) {
        errors['git.repoFullName'] = ['The project path is at most 255 characters.']
      }
    }
    if (mode === 'bitbucket') {
      if (!body.git.connectionId) {
        errors['git.connectionId'] = ['Pick one of your Bitbucket connections.']
      }
      if (!body.git.repoId) {
        errors['git.repoId'] = ['Pick a Bitbucket repository.']
      }
    }
    const importing = body.source === 'import'
    if (importing && !body.import) {
      errors.import = ['Say which version is released and which to develop.']
    }
    if (importing && mode === 'local' && !body.git.localSourcePath?.trim()) {
      errors['git.localSourcePath'] = ['Enter the path of the repository to import.']
    }
    if (Object.keys(errors).length > 0) {
      return validation(errors)
    }
    // FR-159: the AI model section (enabled and usable provider, the caller's own connection, a model id).
    const llmFailure = body.llm ? checkCreateLlm(body.llm, user.id) : null
    if (llmFailure) {
      return llmFailure
    }
    // FR-132, FR-136: the caller's own valid connection on the repo's instance, with Developer access to a project it sees.
    let gitlab: { connection: Schemas['GitLabConnectionDto']; repo: Schemas['GitLabRepoDto'] } | null = null
    if (mode === 'gitlab') {
      const checked = checkGitLabBinding(user.id, body.git.connectionId, body.git.instanceId, body.git.repoId ?? '', 'git.')
      if (checked instanceof Response) {
        return checked
      }
      const repo = findGitLabRepo(checked.id, body.git.repoId ?? '')
      if (!repo) {
        return problem(404, 'NOT_FOUND', "The GitLab repository wasn't found, or your GitLab account can't see it.", {
          errors: { 'git.repoId': ['Pick a GitLab project your account can see.'] },
        })
      }
      gitlab = { connection: checked, repo }
    }
    // FR-135, FR-136: the caller's own valid Bitbucket connection, with write access to a repository it sees.
    let bitbucket: { connection: Schemas['BitbucketConnectionDto']; repo: Schemas['BitbucketRepoDto'] } | null = null
    if (mode === 'bitbucket') {
      const checked = checkBitbucketBinding(user.id, body.git.connectionId, body.git.repoId ?? '', 'git.')
      if (checked instanceof Response) {
        return checked
      }
      const repo = findBitbucketRepo(checked.id, body.git.repoId ?? '')
      if (!repo) {
        return problem(404, 'NOT_FOUND', "The Bitbucket repository wasn't found, or your Bitbucket account can't see it.", {
          errors: { 'git.repoId': ['Pick a Bitbucket repository your account can see.'] },
        })
      }
      bitbucket = { connection: checked, repo }
    }
    const hostRefs = gitlab ? gitlabRefsOf(gitlab.repo) : bitbucket ? bitbucketRefsOf(bitbucket.repo) : undefined
    const versions = importing ? importVersions(body, hostRefs) : scratchVersions(body)
    if (versions instanceof Response) {
      return versions
    }
    // FR-178: inference takes no stack and no deployment, and needs a repository with code (an import, or a picked repository that has some).
    const inferring = body.stackSource === 'infer'
    if (inferring && (body.stack || body.deployment)) {
      return validation({ stack: ["A stack or deployment can't be sent with stackSource infer."] })
    }
    if (inferring && (importing ? !projectsDb.inferHasCode : !projectsDb.scratchHasCode)) {
      return problem(400, 'STACK_INFER_NO_CODE', 'The repository has no code to analyse.')
    }
    // FR-641: a recommendation takes no stack and no deployment, and is for a repository without code.
    const recommending = body.stackSource === 'recommend'
    if (recommending && (body.stack || body.deployment)) {
      return validation({ stackSource: ["A stack or deployment can't be sent with stackSource recommend."] })
    }
    // As SdlcMachine.Start: any repository whose base has code, imported or picked; an import without code may ask.
    if (recommending && (importing ? projectsDb.inferHasCode : mode !== 'local' && projectsDb.scratchHasCode)) {
      return validation({ stackSource: ["'recommend' is for a project with no existing code; use 'infer', or choose a stack."] })
    }
    // FR-114–FR-117: the stack composition, validated (STACK_INCOMPATIBLE, VCS_MISMATCH, paths).
    let composition: Schemas['StackCompositionDto'] | null = null
    if (body.stack) {
      const repoVcs = repoVcsOfMode(mode)
      if (repoVcs && body.stack.vcs && body.stack.vcs.pack !== repoVcs) {
        return problem(400, 'VCS_MISMATCH', "The VCS layer isn't the repository's host.")
      }
      const result = validateComposition({ ...body.stack, vcs: body.stack.vcs ?? (repoVcs ? { pack: repoVcs } : null) })
      if (!result.ok) {
        return 'errors' in result
          ? validation(Object.fromEntries(Object.entries(result.errors).map(([k, v]) => [`stack.${k}`, v])))
          : problem(400, 'STACK_INCOMPATIBLE', "These stack choices don't work together.", { violations: result.violations })
      }
      composition = result.composition
    }
    const now = new Date().toISOString()
    const project = seedProject({
      name: body.name,
      slug: slugify(body.name),
      idea: body.idea,
      approvalMode: body.approvalMode ?? 'advisory',
      complianceThreshold: body.complianceThreshold ?? 0.9,
      maxFilesPerStep: body.maxFilesPerStep ?? 20,
      maxReviewCycles: body.maxReviewCycles ?? 3,
      maxBuildFixAttempts: body.maxBuildFixAttempts ?? 5,
      maxStepToolCalls: 80,
      maxParallelSteps: 1,
      tokenBudget: body.tokenBudget ?? null,
      createdAt: now,
      updatedAt: now,
      git: bitbucket
        ? bitbucketGitSettings({
            repoId: bitbucket.repo.id,
            repoFullName: bitbucket.repo.fullName,
            binding: bindingOf(bitbucket.connection, user),
            defaultBranch: body.git.defaultBranch ?? 'main',
          })
        : gitlab
        ? gitlabGitSettings({
            instance: instanceRef(gitlab.connection.instanceId),
            repoId: gitlab.repo.id,
            repoFullName: gitlab.repo.fullPath,
            binding: bindingOf(gitlab.connection, user),
            defaultBranch: body.git.defaultBranch ?? 'main',
          })
        : gitSettings({
        provider: mode ?? 'local',
        ...(mode === 'github_pat' ? { repoUrl: body.git.repoUrl ?? null } : {}),
        ...(mode === 'github_app'
          ? { repoFullName: body.git.repoFullName ?? null, installationId: body.git.installationId ?? null }
          : {}),
        defaultBranch: body.git.defaultBranch ?? 'main',
        hasToken: mode === 'github_pat' && Boolean(body.git.token),
      }),
      members: [{ userId: user.id, role: 'owner' }],
      releaseVersions: versions,
      ...(composition ? { stack: { composition }, stackPacks: packsOf(composition) } : {}),
    })
    if (composition) {
      seedHostsFromComposition(project, composition.deploy, composition.groups)
    }
    // FR-88: the optional Deployment step (one of the caller's own Vercel connections; Local can't deploy).
    if (body.deployment) {
      const failed = applyVercelSetup(project, user.id, body.deployment, 'deployment.')
      if (failed) {
        projectsDb.projects = projectsDb.projects.filter((p) => p !== project)
        return failed
      }
    }
    if (body.llm) {
      applyCreateLlm(project, body.llm, user.id)
    }
    // FR-70: an import queues the Repository Analyst for the version to develop.
    const development = developmentVersionOf(project)
    if (importing && development) {
      project.analyst = { [development.id]: { status: 'queued', runId: null, artifactId: null, artifactVersion: null } }
    }
    // FR-178: the version infers its stack and starts in analysis.
    if (inferring && development) {
      development.stackSource = 'infer'
      development.baseCommitSha ??= 'c0ffee1234567'
      project.currentPhase = 'analysis'
    }
    // FR-641: the version waits for its stack; the project opens on Analysis.
    if (recommending && development) {
      development.stackSource = 'recommend'
      project.currentPhase = 'analysis'
    }
    return HttpResponse.json<Project>(projectDto(project, user.id), { status: 201 })
  }),

  http.get('*/api/projects/:id', ({ params }) => {
    const a = access(params.id)
    return a instanceof Response ? a : HttpResponse.json<Project>(projectDto(a.project, a.userId))
  }),

  http.patch('*/api/projects/:id', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    const body = (await record(request)) as Schemas['UpdateProjectRequest']
    if (body.name?.trim() === '') {
      return validation({ name: ['The name is required.'] })
    }
    // FR-258: 0–10 fix attempts per cycle.
    if (outOfBuildFixRange(body.maxBuildFixAttempts)) {
      return validation({ maxBuildFixAttempts: ['Max build fix attempts must be between 0 and 10.'] })
    }
    if (outOfStepToolCallRange(body.maxStepToolCalls)) {
      return validation({ maxStepToolCalls: ['Max step tool calls must be between 40 and 200.'] })
    }
    if (outOfParallelStepRange(body.maxParallelSteps)) {
      return validation({ maxParallelSteps: ['Max parallel steps must be between 1 and 3.'] })
    }
    const p = a.project
    p.name = body.name ?? p.name
    // FR-441, FR-442: an empty description clears it.
    if (body.description !== undefined && body.description !== null) {
      p.description = body.description.trim() === '' ? null : body.description.trim()
    }
    p.approvalMode = body.approvalMode ?? p.approvalMode
    p.complianceThreshold = body.complianceThreshold ?? p.complianceThreshold
    p.maxFilesPerStep = body.maxFilesPerStep ?? p.maxFilesPerStep
    p.maxReviewCycles = body.maxReviewCycles ?? p.maxReviewCycles
    p.maxBuildFixAttempts = body.maxBuildFixAttempts ?? p.maxBuildFixAttempts
    p.maxStepToolCalls = body.maxStepToolCalls ?? p.maxStepToolCalls
    p.maxParallelSteps = body.maxParallelSteps ?? p.maxParallelSteps
    p.tokenBudget = body.clearTokenBudget ? null : (body.tokenBudget ?? p.tokenBudget)
    touch(p)
    return HttpResponse.json<Project>(projectDto(p, a.userId))
  }),

  http.delete('*/api/projects/:id', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    await record(request)
    projectsDb.projects = projectsDb.projects.filter((p) => p !== a.project)
    return new HttpResponse(null, { status: 204 })
  }),

  http.get('*/api/projects/:id/state', ({ params }) => {
    const a = access(params.id)
    if (a instanceof Response) {
      return a
    }
    return HttpResponse.json<State>(stateDto(a.project))
  }),

  // ---- Members (FR-8) ----
  http.get('*/api/projects/:id/members', ({ params }) => {
    const a = access(params.id)
    return a instanceof Response ? a : HttpResponse.json<Member[]>(a.project.members.map(toMember))
  }),

  http.post('*/api/projects/:id/members', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    const body = (await record(request)) as Schemas['AddMemberRequest']
    const user = authDb.users.find((u) => u.email.toLowerCase() === body.email.toLowerCase())
    if (!user) {
      return problem(404, 'USER_NOT_FOUND', 'No user with that email exists.')
    }
    if (roleOf(a.project, user.id)) {
      return problem(409, 'CONFLICT', 'The user is already a member.')
    }
    const member: StoredMember = { userId: user.id, role: body.role ?? 'viewer', createdAt: new Date().toISOString() }
    a.project.members.push(member)
    return HttpResponse.json<Member>(toMember(member), { status: 201 })
  }),

  http.patch('*/api/projects/:id/members/:userId', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    const body = (await record(request)) as Schemas['UpdateMemberRoleRequest']
    const member = a.project.members.find((m) => m.userId === params.userId)
    if (!member) {
      return problem(404, 'NOT_FOUND', 'The member was not found.')
    }
    const owners = a.project.members.filter((m) => m.role === 'owner').length
    if (member.role === 'owner' && body.role !== 'owner' && owners === 1) {
      return problem(409, 'LAST_OWNER', 'A project needs at least one Owner.')
    }
    member.role = body.role ?? member.role
    return HttpResponse.json<Member>(toMember(member))
  }),

  http.delete('*/api/projects/:id/members/:userId', async ({ request, params }) => {
    const a = access(params.id)
    if (a instanceof Response) {
      return a
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    // Owners remove anyone; any member may remove themselves (leave).
    if (!isOwnerLevel(a) && params.userId !== a.userId) {
      return forbidden()
    }
    await record(request)
    const member = a.project.members.find((m) => m.userId === params.userId)
    if (!member) {
      return problem(404, 'NOT_FOUND', 'The member was not found.')
    }
    if (member.role === 'owner' && a.project.members.filter((m) => m.role === 'owner').length === 1) {
      return problem(409, 'LAST_OWNER', 'A project needs at least one Owner.')
    }
    a.project.members = a.project.members.filter((m) => m !== member)
    return new HttpResponse(null, { status: 204 })
  }),

  // ---- Settings (FR-9, FR-10) ----
  http.get('*/api/projects/:id/settings', ({ params }) => {
    const a = access(params.id)
    if (a instanceof Response) {
      return a
    }
    if (!isOwnerLevel(a)) {
      return forbidden()
    }
    return HttpResponse.json<Schemas['ProjectSettingsDto']>({
      git: gitDto(a.project, isOwnerLevel(a)),
      llm: llmDto(a.project, a.level === 'owner'),
      notifications: { channels: a.project.channels.map(channelDto) },
    })
  }),

  http.patch('*/api/projects/:id/settings/git', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    const body = (await record(request)) as Schemas['UpdateGitSettingsRequest']
    const git = a.project.git
    const provider = body.provider ?? git.provider
    // FR-82/FR-83: only "Switch to GitHub App" moves a project onto the App.
    if (provider === 'github_app' && git.provider !== 'github_app') {
      return validation({ provider: ['Use Switch to GitHub App to move this project onto the Tevrin GitHub App.'] })
    }
    // FR-136: a project can't move onto GitLab or Bitbucket here (only the wizard creates those).
    if ((provider === 'gitlab' || provider === 'bitbucket') && git.provider !== provider) {
      return validation({ provider: ['A project can only be put on GitLab or Bitbucket when it is created.'] })
    }
    // FR-140: fast_forward and squash are Bitbucket's merge strategies only.
    if ((body.mergeStrategy === 'fast_forward' || body.mergeStrategy === 'squash') && git.mode !== 'bitbucket') {
      return validation({ mergeStrategy: ['fast_forward and squash are only available on Bitbucket projects.'] })
    }
    // FR-136 Rebind: the caller's own connection (GitLab: on the project's instance, Developer access; Bitbucket: write).
    if (body.connectionId) {
      if (git.mode !== 'gitlab' && git.mode !== 'bitbucket') {
        return validation({ connectionId: ["Only used to re-bind a GitLab or Bitbucket project's connection."] })
      }
      const user = authDb.users.find((u) => u.id === a.userId)
      const checked =
        git.mode === 'bitbucket'
          ? checkBitbucketBinding(a.userId, body.connectionId, git.externalRepoId ?? '', '')
          : checkGitLabBinding(a.userId, body.connectionId, git.instance?.id, git.externalRepoId ?? '', '')
      if (checked instanceof Response) {
        return checked
      }
      git.binding = bindingOf(checked, { id: a.userId, name: user?.name ?? 'Owner' })
    }
    git.provider = provider
    git.mode = provider
    if (provider === 'local') {
      git.repoUrl = null
    } else if (body.repoUrl) {
      git.repoUrl = body.repoUrl
    }
    if (provider !== 'github_app' && provider !== 'gitlab' && provider !== 'bitbucket') {
      git.installationId = null
      git.repoId = null
      git.repoFullName = null
    }
    // §4.10, FR-64, FR-65: release settings. The prefix can't change while a release is awaiting merge or in progress.
    if (body.tagPrefix !== undefined && body.tagPrefix !== null && body.tagPrefix !== git.tagPrefix) {
      if (checkTagPrefix(body.tagPrefix) !== null) {
        return validation({
          tagPrefix: ['Use up to 20 letters, digits, ".", "_", "/" or "-", not starting with ".", "/" or "-".'],
        })
      }
      const releasing =
        developmentVersionOf(a.project)?.status === 'awaiting_merge' ||
        a.project.releases?.at(-1)?.status === 'in_progress' ||
        a.project.releases?.at(-1)?.status === 'awaiting_merge'
      if (releasing) {
        return problem(409, 'CONFLICT', 'The tag prefix can’t change while a release is in progress or awaiting its merge.')
      }
    }
    git.defaultBranch = body.defaultBranch ?? git.defaultBranch
    git.mergeStrategy = body.mergeStrategy ?? git.mergeStrategy
    git.tagPrefix = body.tagPrefix ?? git.tagPrefix
    git.commitCreditEnabled = body.commitCreditEnabled ?? git.commitCreditEnabled
    if (body.clearToken) {
      git.hasToken = false
    } else if (body.token) {
      git.hasToken = true
    }
    return HttpResponse.json<GitSettings>(gitDto(a.project, isOwnerLevel(a)))
  }),

  http.patch('*/api/projects/:id/settings/notifications', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    const body = (await record(request)) as Schemas['UpdateNotificationSettingsRequest']
    const plan = planChannels(body.channels, a.project.channels)
    if ('errors' in plan) {
      return problem(400, 'VALIDATION', 'The notification settings are invalid.', { errors: plan.errors })
    }
    a.project.channels = plan.channels
    return HttpResponse.json<Schemas['NotificationSettingsDto']>({ channels: a.project.channels.map(channelDto) })
  }),

  http.post('*/api/projects/:id/settings/git/test', async ({ request, params }) => {
    const a = ownerMutation(request, params.id)
    if (a instanceof Response) {
      return a
    }
    await record(request)
    return HttpResponse.json<Schemas['GitTestResultDto']>(projectsDb.gitTestResult)
  }),
]
