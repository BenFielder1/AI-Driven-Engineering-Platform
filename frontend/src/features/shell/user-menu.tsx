import { BookOpen, ExternalLink, LogOut, Plug, Settings } from 'lucide-react'
import { toast } from 'sonner'

import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from '../../components/ui/dropdown-menu'
import { errorMessage } from '../../lib/errors'
import { Link, navigateFullPage, useAppRouter } from '../../lib/navigation'
import { DOCS_URL } from '../../lib/site'
import { cn } from '../../lib/utils'
import { useLogout, type User } from '../auth/auth-api'
import { whenCollapsed } from './collapse-classes'
import type { SidebarMode } from './use-sidebar-preference'
import { UserAvatar } from './user-avatar'

/**
 * The user menu in the sidebar footer (SPEC §7.1, FR-206): the user's picture (or initials, FR-589), name and email;
 * Settings, Connections, Docs (new tab), Sign out (FR-1). 1.1.0: the theme moved to Settings → Appearance (FR-590,
 * D-1.1.0-20; the ⌘K theme commands stay), and the system role is no longer shown here (FR-595).
 */
export function UserMenu({ user, mode = 'expanded' }: { user: User; mode?: SidebarMode }) {
  const router = useAppRouter()
  const logout = useLogout()

  function signOut() {
    logout.mutate(undefined, {
      // FR-536: on to the auth host's end-session URL, which ends its session too and comes back to `/`. With the session
      // already ended (no URL), the marketing home.
      onSuccess: (endSessionUrl) => {
        if (endSessionUrl) {
          navigateFullPage(endSessionUrl)
        } else {
          void router.navigate({ to: '/' })
        }
      },
      onError: (error) => {
        toast.error(errorMessage(error))
      },
    })
  }

  return (
    <DropdownMenu>
      <DropdownMenuTrigger
        aria-label={`Account menu for ${user.name}`}
        className={cn(
          'flex min-h-11 min-w-0 flex-1 items-center gap-2.5 rounded-lg px-2 text-left hover:bg-sidebar-accent/60',
          whenCollapsed.center[mode],
        )}
      >
        <UserAvatar user={user} className="size-8 text-xs" />
        <span className={cn('flex min-w-0 flex-1 flex-col leading-tight', whenCollapsed.hidden[mode])} aria-hidden>
          <span className="truncate text-sm font-medium">{user.name}</span>
          <span className="truncate text-xs text-muted-foreground">{user.email}</span>
        </span>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="start" side="top" className="w-64">
        <DropdownMenuLabel className="font-normal">
          <span className="block truncate font-medium">{user.name}</span>
          <span className="block truncate text-xs text-muted-foreground">{user.email}</span>
        </DropdownMenuLabel>
        <DropdownMenuSeparator />
        <DropdownMenuItem asChild>
          <Link to="/settings/profile">
            <Settings aria-hidden /> Settings
          </Link>
        </DropdownMenuItem>
        <DropdownMenuItem asChild>
          <Link to="/settings/connections">
            <Plug aria-hidden /> Connections
          </Link>
        </DropdownMenuItem>
        <DropdownMenuSeparator />
        <DropdownMenuItem asChild>
          <a href={DOCS_URL} target="_blank" rel="noopener noreferrer">
            <BookOpen aria-hidden /> Docs
            <ExternalLink aria-hidden className="ml-auto" />
            <span className="sr-only"> (opens in a new tab)</span>
          </a>
        </DropdownMenuItem>
        <DropdownMenuSeparator />
        <DropdownMenuItem
          disabled={logout.isPending}
          onSelect={(e) => {
            e.preventDefault()
            signOut()
          }}
        >
          <LogOut aria-hidden /> {logout.isPending ? 'Signing out…' : 'Sign out'}
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )
}
