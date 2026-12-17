import { readFileSync } from 'node:fs'
import path from 'node:path'
import { describe, expect, it } from 'vitest'

import { RADIUS, RADIUS_PX, RADIUS_SCALE, type RadiusStep } from './tokens'

// Vitest runs from frontend/.
const skill = readFileSync(path.resolve(process.cwd(), '../.claude/skills/tevrin-app-ui/SKILL.md'), 'utf8').replace(/\r\n/g, '\n')

describe('FR-597: the tevrin-app-ui skill', () => {
  it('FR597_front_matter: has a name and a description saying when to use it', () => {
    const front = /^---\nname: tevrin-app-ui\ndescription: "([^"]+)"\n---\n/.exec(skill)
    expect(front).not.toBeNull()
    expect(front?.[1]).toMatch(/Use when/)
  })

  it('FR597_radius: the shape table and the base radius equal the token file', () => {
    expect(skill).toContain(`\`--radius: ${RADIUS}\``)
    expect(skill).toContain(`The base radius is ${String(RADIUS_PX)} px`)
    const rows = [...skill.matchAll(/^\| (sm|md|lg|xl|2xl) \| (\d+) px \| `rounded-([a-z0-9]+)` \|/gm)]
    const table: Record<string, number> = Object.fromEntries(rows.map((m): [string, number] => [m[1] ?? '', Number(m[2])]))
    expect(table).toEqual(RADIUS_SCALE)
    for (const m of rows) {
      expect(m[3], `utility for ${m[1] as RadiusStep}`).toBe(m[1])
    }
  })

  it('FR597_sections: records the shape, navigation, settings and icon rules with a review checklist', () => {
    for (const heading of ['## Shape scale', '## Navigation', '## Settings', '## Icons', '## Review checklist']) {
      expect(skill).toContain(heading)
    }
    expect(skill.slice(skill.indexOf('## Review checklist')).match(/^- \[ \] /gm)?.length).toBeGreaterThanOrEqual(8)
  })
})
