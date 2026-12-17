import { cn } from '../../lib/utils'
import type { User } from '../auth/auth-api'
import { initials } from './initials'

/**
 * FR-589 (1.1.0): the user's picture (`avatarUrl`, the uploaded one served from `/api/avatars/{hash}`), or their initials
 * when they haven't uploaded one (D-1.1.0-26: never a Git host's picture). Decorative: the name is always next to it, or
 * `label` names it when it stands alone.
 */
export function UserAvatar({
  user,
  className,
  label,
}: {
  user: Pick<User, 'name' | 'email' | 'avatarUrl'>
  /** Size classes, e.g. `size-8 text-xs`. */
  className?: string
  /** An accessible name, when the avatar stands alone. */
  label?: string
}) {
  if (user.avatarUrl) {
    return (
      <img
        src={user.avatarUrl}
        alt={label ?? ''}
        data-testid="user-avatar-picture"
        className={cn('shrink-0 rounded-full bg-muted object-cover', className)}
      />
    )
  }
  return (
    <span
      role={label ? 'img' : undefined}
      aria-label={label}
      aria-hidden={label ? undefined : true}
      data-testid="user-avatar-initials"
      className={cn('flex shrink-0 items-center justify-center rounded-full bg-primary/15 font-semibold text-primary', className)}
    >
      {initials(user.name, user.email)}
    </span>
  )
}
