import type { Schemas } from '../../api/client'
import { makeRun, pin, stored, writeProfile } from './analysis'
import { nextId } from './auth'
import { addEvent } from './lifecycle'
import { makeReleaseVersion, type StoredProject } from './projects'
import { adviceProfile, sampleAdvice, type StoredAdvice } from './stack-advice'

/**
 * Seeds a new project that asked for a recommendation (FR-641): no code, `stackSource: recommend`, phase `analysis` (unless
 * given), the Stack Advisor's run and, once it succeeded, its recommendation as a profile.
 */
export function seedRecommendation(
  p: StoredProject,
  init: {
    phase?: Schemas['Phase']
    run?: NonNullable<Schemas['StackAnalysisRunDto']['status']> | null
    runError?: { code: string; message: string }
    advice?: StoredAdvice
    profileStatus?: NonNullable<Schemas['ArtifactDto']['status']>
  } = {},
): StoredProject {
  p.releaseVersions = [makeReleaseVersion({ version: '0.1.0', stackSource: 'recommend' })]
  p.currentPhase = init.phase ?? 'analysis'
  p.status = 'active'
  const status = init.run === undefined ? 'succeeded' : init.run
  const s = stored(p)
  s.run =
    status === null
      ? null
      : makeRun(status, init.runError ? { errorCode: init.runError.code, error: `${init.runError.code}: ${init.runError.message}` } : {})
  if (status === 'succeeded') {
    const advice = init.advice ?? sampleAdvice()
    s.advice = advice
    const doc = adviceProfile(advice)
    writeProfile(p, doc, { status: init.profileStatus ?? 'draft', narrative: advice.summary })
    if (init.profileStatus === 'locked') {
      pin(p, doc)
    }
  }
  return p
}

/** The worker finishing the Stack Advisor (tests): a new draft, then the live events. */
export function finishRecommendation(p: StoredProject, advice: StoredAdvice = sampleAdvice()) {
  const s = stored(p)
  s.run = { ...(s.run ?? makeRun('running')), status: 'succeeded', runId: s.run?.runId ?? nextId(), completedAt: new Date().toISOString() }
  s.advice = advice
  const artifact = writeProfile(p, adviceProfile(advice), { narrative: advice.summary })
  addEvent(p, {
    type: 'STACK_PROFILE_CREATED',
    category: 'artifact',
    summary: `stack_profile v${String(artifact.version)} created`,
    payload: { artifactId: artifact.id, version: artifact.version, unresolvedLayers: [] },
  })
  addEvent(p, { type: 'RUN_COMPLETED', category: 'run', summary: 'Stack recommendation completed' })
  return artifact
}
