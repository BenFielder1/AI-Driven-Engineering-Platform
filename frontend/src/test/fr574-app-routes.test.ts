import { readdirSync, readFileSync } from 'node:fs'
import { join, relative, sep } from 'node:path'
import { describe, expect, it } from 'vitest'

/**
 * FR-574 (D-1.0.0-89): every page under src/app/(app) that existed when M114 started is listed in
 * scripts/ci/app-routes.txt. A listed page that is missing, or a page that isn't listed, fails this test.
 */

const frontend = join(import.meta.dirname, '..', '..')
const appDir = join(frontend, 'src', 'app', '(app)')
const inventoryFile = join(frontend, '..', 'scripts', 'ci', 'app-routes.txt')

function pageFiles(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
    const path = join(dir, entry.name)
    if (entry.isDirectory()) return pageFiles(path)
    return entry.name === 'page.tsx' ? [relative(appDir, path).split(sep).join('/')] : []
  })
}

function inventory(): string[] {
  return readFileSync(inventoryFile, 'utf8')
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line !== '' && !line.startsWith('#'))
}

describe('FR-574: the app route inventory', () => {
  const listed = inventory()
  const present = pageFiles(appDir)

  it('FR574_inventory_sorted_unique: app-routes.txt is sorted and has no duplicates', () => {
    expect(listed.length).toBeGreaterThanOrEqual(65)
    expect(listed).toEqual([...new Set(listed)].sort())
  })

  it('FR574_routes_present: every listed page still exists', () => {
    expect(listed.filter((page) => !present.includes(page))).toEqual([])
  })

  it('FR574_routes_listed: every page under (app) is listed', () => {
    expect(present.filter((page) => !listed.includes(page))).toEqual([])
  })
})
