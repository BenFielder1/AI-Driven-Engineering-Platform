import { readFileSync } from 'node:fs'
import path from 'node:path'
import { describe, expect, it } from 'vitest'

import css from '../../index.css?raw'
import { authCss } from './auth-css'
import { RADIUS, RADIUS_PX, RADIUS_SCALE, radiusCss, type RadiusStep } from './tokens'

/** 1.1.0 §7.2: 6 tags · 8 menu items, inner parts · 10 buttons, fields, alerts · 14 cards, menus, tables · 18 dialogs. */
const SPEC_SCALE: Record<RadiusStep, number> = { sm: 6, md: 8, lg: 10, xl: 14, '2xl': 18 }
const STEPS = Object.keys(SPEC_SCALE) as RadiusStep[]

/** `var(--radius)` or `calc(var(--radius) ± Npx)` → px, for a base in px. */
function evaluate(expr: string, base: number): number {
  if (expr === 'var(--radius)') {
    return base
  }
  const m = /^calc\(var\(--radius\) ([+-]) (\d+)px\)$/.exec(expr)
  if (!m) {
    throw new Error(`Not a radius step: ${expr}`)
  }
  return base + (m[1] === '-' ? -1 : 1) * Number(m[2])
}

/** The `--radius-<step>` declarations in a stylesheet, evaluated against its own `--radius`. */
function declaredScale(source: string): Record<string, number> {
  const base = /--radius: ([\d.]+)rem;/.exec(source)
  expect(base, '--radius').not.toBeNull()
  const px = Number(base?.[1]) * 16
  const scale: Record<string, number> = {}
  for (const m of source.matchAll(/--radius-([a-z0-9]+): ([^;]+);/g)) {
    scale[m[1] ?? ''] = evaluate(m[2] ?? '', px)
  }
  return scale
}

const source = (file: string) => readFileSync(path.resolve(process.cwd(), file), 'utf8')

describe('FR-583: softer shapes on the §7.2 scale', () => {
  it('FR583_tokens: the base radius is 10 px and the scale is 6, 8, 10, 14 and 18 px', () => {
    expect(RADIUS).toBe('0.625rem')
    expect(RADIUS_PX).toBe(10)
    expect(RADIUS_SCALE).toEqual(SPEC_SCALE)
    expect(radiusCss('lg')).toBe('var(--radius)')
    expect(radiusCss('sm')).toBe('calc(var(--radius) - 4px)')
    expect(radiusCss('2xl')).toBe('calc(var(--radius) + 8px)')
  })

  it('FR583_app: index.css (the app and the marketing site) declares the base and derives every step to the scale', () => {
    expect(css).toContain(`--radius: ${RADIUS};`)
    const scale = declaredScale(css)
    for (const step of STEPS) {
      expect(scale[step], `--radius-${step}`).toBe(SPEC_SCALE[step])
      expect(css).toContain(`--radius-${step}: ${radiusCss(step)};`)
    }
  })

  it('FR583_auth: auth.css declares the same scale, with cards at 14 px and controls and alerts at 10 px', () => {
    const auth = authCss()
    const scale = declaredScale(auth)
    for (const step of STEPS) {
      expect(scale[step], `auth --radius-${step}`).toBe(SPEC_SCALE[step])
    }
    expect(auth).toMatch(/\.auth-card \{[^}]*border-radius: var\(--radius-xl\);/)
    for (const selector of ['.button-secondary {', "input[type='password'] {", '.form-error {', '.skip-link {']) {
      const blocks = auth.split(selector).slice(1).map((rest) => rest.split('}')[0])
      expect(blocks.some((block) => block?.includes('border-radius: var(--radius-lg);')), selector).toBe(true)
    }
    // Page surfaces: a hairline border and no shadow.
    expect(auth).not.toMatch(/box-shadow/)
  })

  it('FR583_marketing: the marketing site shares index.css and uses only scale steps (no arbitrary or inline radii)', () => {
    expect(source('src/app/layout.tsx')).toContain("import '../index.css'")
    const files = import.meta.glob<string>(['../../features/marketing/**/*.tsx', '!../../features/marketing/**/*.test.tsx'], {
      query: '?raw',
      import: 'default',
      eager: true,
    })
    expect(Object.keys(files).length).toBeGreaterThan(0)
    for (const [file, text] of Object.entries(files)) {
      expect(text, file).not.toMatch(/rounded-\[|borderRadius|border-radius/)
    }
  })

  it('FR583_connections: Connections uses scale steps only: cards 14 px, the lists and boxes inside them 8 px, no shadow', () => {
    const files = import.meta.glob<string>(['../../features/connections/**/*.tsx', '!../../features/connections/**/*.test.tsx'], {
      query: '?raw',
      import: 'default',
      eager: true,
    })
    expect(Object.keys(files).length).toBeGreaterThan(0)
    let innerBoxes = 0
    for (const [file, text] of Object.entries(files)) {
      expect(text, file).not.toMatch(/rounded-\[|borderRadius|border-radius|shadow-/)
      // A bordered box inside a card (a list of connections, a dialog's "what it can do" box) is an inner part: 8 px.
      expect(text, file).not.toMatch(/rounded-(lg|xl) border border-border\/60/)
      innerBoxes += [...text.matchAll(/rounded-md border border-border\/60/g)].length
    }
    expect(innerBoxes).toBeGreaterThanOrEqual(8)
  })

  it('FR583_auth_layout: the web /login and /register card has a hairline border, no shadow and no glow', () => {
    const layout = source('src/features/auth/auth-layout.tsx')
    expect(layout).toContain('cn(panelClass,')
    expect(layout).not.toMatch(/shadow-|blur-|bg-signal|gradient/)
  })

  it('FR583_primitives: buttons and fields 10 px, cards and menus 14 px, menu items 8 px, dialogs and sheets 18 px', () => {
    expect(source('src/components/ui/button-classes.ts')).toMatch(/min-h-10 [^']*rounded-lg/)
    expect(source('src/components/ui/field-classes.ts')).toMatch(/min-h-10 [^']*rounded-lg/)
    expect(source('src/components/ui/alert.tsx')).toContain('rounded-lg border')
    const panel = source('src/components/shared/panel-class.ts')
    expect(panel).toContain("'rounded-xl border border-border bg-card")
    expect(panel).not.toMatch(/shadow-/)
    const menu = source('src/components/ui/dropdown-menu.tsx')
    expect(menu).toMatch(/overflow-y-auto rounded-xl border[^']*p-1[^']*shadow-lg/)
    expect(menu).toMatch(/min-h-11 cursor-default items-center gap-2 rounded-md/)
    expect(source('src/components/ui/command.tsx')).toMatch(/min-h-11 cursor-default items-center gap-2 rounded-md/)
    expect(source('src/components/ui/radix-dialog.tsx')).toMatch(/gap-4 rounded-2xl border/)
    expect(source('src/components/ui/sheet.tsx')).toMatch(/rounded-l-2xl border-l/)
    // Nested corners: tabs sit 4 px inside a 10 px list → 6 px.
    const tabs = source('src/components/ui/radix-tabs.tsx')
    expect(tabs).toMatch(/rounded-lg bg-muted p-1/)
    expect(tabs).toMatch(/min-h-9 items-center justify-center gap-1.5 rounded-sm/)
    // Tables: a rounded container, square rows.
    const table = source('src/components/shared/data-table.tsx')
    expect(table).toContain("cn(panelClass, 'overflow-x-auto')")
    expect(table).not.toMatch(/<tr[^>]*rounded/)
    // The active tab is marked by a border and the page colour, not a shadow.
    expect(tabs).not.toMatch(/shadow-/)
    expect(tabs).toContain('data-[state=active]:border-border')
  })

  /** Every app, engine and component source (not tests): the whole UI the rules apply to. */
  const uiSources = () =>
    Object.entries(
      import.meta.glob<string>(['../../**/*.tsx', '../../**/*.ts', '!../../**/*.test.ts', '!../../**/*.test.tsx', '!../../api/generated/**'], {
        query: '?raw',
        import: 'default',
        eager: true,
      }),
    )

  /**
   * §7.2: a padded `rounded-full` is a pill, allowed only for status: StatusBadge, the "Current" deployment and the
   * signal-coloured status chips of the marketing sample run, plus the canvas's round end node (a shape, not a pill).
   * Dots, counts and avatars are rounded-full without horizontal padding of 2 or more.
   */
  const STATUS_PILLS = [/bg-signal/, /data-testid="deployment-current"/]
  const STATUS_FILES = [/components\/shared\/status-badge\.tsx$/, /engine\/canvas\/flow-canvas\.tsx$/]

  it('FR583_pills_only_for_status: no filter, tab, step, tag or link is a pill', () => {
    const offenders: string[] = []
    expect(uiSources().length).toBeGreaterThan(200)
    for (const [file, text] of uiSources()) {
      if (STATUS_FILES.some((f) => f.test(file))) {
        continue
      }
      text.split('\n').forEach((line, i) => {
        if (/\brounded-full\b/.test(line) && /\bpx-([2-9]|\d{2})(\.5)?\b/.test(line) && !STATUS_PILLS.some((p) => p.test(line))) {
          offenders.push(`${file}:${String(i + 1)}`)
        }
      })
    }
    expect(offenders).toEqual([])
  })

  it('FR583_page_surfaces_flat: page surfaces and active tabs have no shadow (only floating layers do)', () => {
    for (const file of [
      'src/features/marketing/components/home/hero-run.tsx',
      'src/features/marketing/components/previews/preview-frame.tsx',
      'src/features/marketing/components/home/home-tabs.tsx',
      'src/components/ui/radix-tabs.tsx',
      'src/components/ui/theme-selector.tsx',
    ]) {
      expect(source(file), file).not.toMatch(/shadow-/)
    }
    // Any panelClass surface carries no shadow.
    for (const [file, text] of uiSources()) {
      expect(text, file).not.toMatch(/panelClass,[^)]*\bshadow-/)
    }
  })
})
