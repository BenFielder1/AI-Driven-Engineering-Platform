import type { ReactNode } from 'react'

import { Link } from '../../lib/navigation'
import { settingsAccountKeys, settingsNavItems, type NavItem } from '../shell/nav-config'

const linkClass =
  'flex min-h-10 items-center gap-2 rounded-md px-3 text-sm font-medium whitespace-nowrap transition-colors outline-none focus-visible:ring-[3px] focus-visible:ring-ring/50'
const activeLinkClass = 'bg-primary/10 text-foreground'
const inactiveLinkClass = 'text-muted-foreground hover:bg-accent hover:text-foreground'

function SectionLink({ item }: { item: NavItem }) {
  return (
    <Link
      to={item.to}
      className={linkClass}
      // FR-584: the sidebar's item is the one aria-current="page"; this link marks the current one of its set.
      activeProps={{ className: activeLinkClass, 'aria-current': 'true' }}
      inactiveProps={{ className: inactiveLinkClass }}
    >
      <item.icon aria-hidden className="size-4 shrink-0" />
      {item.sectionLabel ?? item.label}
    </Link>
  )
}

/**
 * /settings/* (FR-586, SPEC §7.1): the Settings area's own navigation, **Account** (Profile, Security, Appearance), then
 * Notifications, Connections and API tokens, beside the page. Each page has its own h1 (PageHeader). On narrow screens
 * the nav is a row above the page that scrolls sideways.
 */
export function SettingsLayout({ children }: { children: ReactNode }) {
  const account = settingsNavItems.filter((item) => settingsAccountKeys.has(item.key))
  const rest = settingsNavItems.filter((item) => !settingsAccountKeys.has(item.key))
  return (
    <div className="flex flex-col gap-6 lg:flex-row lg:items-start lg:gap-8">
      <nav aria-label="Settings" className="min-w-0 lg:sticky lg:top-20 lg:w-52 lg:shrink-0">
        <div className="flex gap-1 overflow-x-auto pb-1 lg:flex-col lg:overflow-visible lg:pb-0">
          <div className="flex shrink-0 gap-1 lg:flex-col">
            <p id="settings-account-label" className="label hidden px-3 pb-1 text-muted-foreground lg:block">
              Account
            </p>
            <ul aria-labelledby="settings-account-label" className="flex gap-1 lg:flex-col">
              {account.map((item) => (
                <li key={item.key}>
                  <SectionLink item={item} />
                </li>
              ))}
            </ul>
          </div>
          <span aria-hidden className="mx-1 w-px shrink-0 bg-border lg:mx-3 lg:my-2 lg:h-px lg:w-auto" />
          <ul aria-label="More settings" className="flex shrink-0 gap-1 lg:flex-col">
            {rest.map((item) => (
              <li key={item.key}>
                <SectionLink item={item} />
              </li>
            ))}
          </ul>
        </div>
      </nav>
      <div className="min-w-0 flex-1">{children}</div>
    </div>
  )
}
