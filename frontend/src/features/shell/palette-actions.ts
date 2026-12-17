import { FolderGit2, House, Monitor, Moon, Plus, SquareArrowOutUpRight, Sun, type LucideIcon } from 'lucide-react'

import { DOCS_URL } from '../../lib/site'
import type { ThemePreference } from '../../lib/theme'

/** What a palette action does: go to an app path, switch the theme (FR-204), or open an external page in a new tab. */
export type PaletteActionKind =
  | { type: 'navigate'; href: string }
  | { type: 'theme'; theme: ThemePreference }
  | { type: 'external'; href: string }

export interface PaletteAction {
  key: string
  label: string
  icon: LucideIcon
  keywords: readonly string[]
  run: PaletteActionKind
}

/** FR-207, FR-209: the new-project wizard with "Import an existing repository" chosen. */
export const IMPORT_REPOSITORY_HREF = '/build/new?source=import'

/** FR-209: the palette's actions, in order (FR-529: New engine project before New build project). */
export function paletteActions(): PaletteAction[] {
  return [
    { key: 'go-home', label: 'Go to Home', icon: House, keywords: ['dashboard', 'start', 'setup'], run: { type: 'navigate', href: '/home' } },
    { key: 'new-engine-project', label: 'New engine project', icon: Plus, keywords: ['create', 'engine', 'pack'], run: { type: 'navigate', href: '/engine/new' } },
    { key: 'new-project', label: 'New build project', icon: Plus, keywords: ['create', 'start', 'sdlc'], run: { type: 'navigate', href: '/build/new' } },
    {
      key: 'import-repository',
      label: 'Import repository',
      icon: FolderGit2,
      keywords: ['import', 'existing', 'github', 'gitlab', 'bitbucket', 'project'],
      run: { type: 'navigate', href: IMPORT_REPOSITORY_HREF },
    },
    { key: 'theme-light', label: 'Switch theme: Light', icon: Sun, keywords: ['theme', 'appearance'], run: { type: 'theme', theme: 'light' } },
    { key: 'theme-dark', label: 'Switch theme: Dark', icon: Moon, keywords: ['theme', 'appearance'], run: { type: 'theme', theme: 'dark' } },
    {
      key: 'theme-system',
      label: 'Switch theme: System',
      icon: Monitor,
      keywords: ['theme', 'appearance', 'os'],
      run: { type: 'theme', theme: 'system' },
    },
    {
      key: 'open-docs',
      label: 'Open docs',
      icon: SquareArrowOutUpRight,
      keywords: ['documentation', 'help', 'guide'],
      run: { type: 'external', href: DOCS_URL },
    },
  ]
}
