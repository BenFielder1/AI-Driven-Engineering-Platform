import type { Schemas } from '../../api/client'
import type { StackProfileDocument } from '../../features/analysis/stack-profile-format'

type Layer = Schemas['StackProfileLayerDto']

// ---- Profiles for seeds (the §4.27 worked examples) ----------------------------------------------------------------

const layer = (overrides: Partial<Layer> & Pick<Layer, 'status'>): Layer => ({
  option: null,
  path: null,
  mode: null,
  confidence: 'high',
  technology: null,
  evidence: [],
  candidates: [],
  ...overrides,
})

/**
 * §4.27 worked example 1 (FR-180's Vue + Supabase repo): `fe-vue` at `frontend`, Backend none, `data-supabase` (BaaS)
 * and the repository's VCS, with Supabase as the detected database host. `layers`/`hosts` override parts of it.
 */
export function sampleProfile(
  overrides: { layers?: Partial<StackProfileDocument['layers']>; hosts?: Partial<StackProfileDocument['hosts']> } & Partial<
    Omit<StackProfileDocument, 'layers' | 'hosts'>
  > = {},
): StackProfileDocument {
  const { layers, hosts, ...rest } = overrides
  return {
    schemaVersion: 1,
    baseCommitSha: 'c0ffee1234567',
    generalist: false,
    structure: [
      { path: 'frontend', role: 'frontend', note: 'Vue SPA' },
      { path: 'supabase/migrations', role: 'migrations', note: '' },
    ],
    questions: [],
    ...rest,
    layers: {
      frontend: layer({
        option: 'fe-vue',
        path: 'frontend',
        status: 'inferred',
        evidence: [{ file: 'frontend/package.json', text: 'vue 3.5, vite 7' }],
      }),
      backend: layer({ status: 'none', evidence: [] }),
      data: layer({
        option: 'data-supabase',
        mode: 'baas',
        status: 'inferred',
        evidence: [{ file: 'supabase/migrations/0001_init.sql', text: 'Supabase migrations' }],
      }),
      vcs: layer({ option: 'vcs-github', status: 'fixed', confidence: null }),
      ...layers,
    },
    hosts: {
      frontendHost: null,
      backendHost: null,
      databaseHost: 'supabase',
      local: 'none',
      originModel: 'same-origin',
      separateParts: [],
      detected: ['databaseHost'],
      ...hosts,
    },
  }
}

/** §4.27 worked example 2: Backend `unknown`, with the agent's question. */
export function unknownBackendProfile(): StackProfileDocument {
  return sampleProfile({
    layers: { backend: layer({ status: 'unknown', confidence: 'low', evidence: [{ file: 'server/main.go', text: 'package main' }] }) },
    questions: [{ layer: 'backend', text: 'Is the server/ folder the backend, and which framework does it use?' }],
  })
}

/** §4.27 worked example 4 (FR-181's Django repo): Backend `unsupported`. */
export function unsupportedBackendProfile(): StackProfileDocument {
  return sampleProfile({
    layers: {
      backend: layer({
        status: 'unsupported',
        technology: 'Django',
        evidence: [{ file: 'backend/manage.py', text: 'django.core.management' }],
      }),
    },
  })
}

/** The detector's profile for "Fill in manually" (FR-180): what it found, no agent findings. */
export function detectorProfile(): StackProfileDocument {
  return sampleProfile({
    layers: {
      backend: layer({ status: 'unknown', confidence: null }),
      data: layer({ option: 'data-supabase', mode: 'baas', status: 'inferred', confidence: null, evidence: [{ file: 'supabase/config.toml', text: 'supabase' }] }),
    },
    questions: [{ layer: 'backend', text: 'The detector found no backend. Is there one?' }],
  })
}
