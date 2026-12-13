import type { ReactNode } from 'react'

import { cn } from '../../lib/utils'

export type HeadingLevel = 1 | 2 | 3

/**
 * FR-555: a heading with an optional muted second line (two-tone, `.heading-second` in index.css). Both lines are inside
 * the one heading element, so its accessible name is the whole sentence. Size comes from `className` (e.g.
 * `text-4xl sm:text-5xl`): display sizes (`text-4xl` and up) are weight 500 with -0.02em tracking through the type
 * tokens, smaller ones keep the heading weight. Marketing `h1`s and section `h2`s use it (M112); the auth pages use
 * the same `.heading-second` class in auth.css.
 */
export function Heading({
  level = 2,
  children,
  second,
  id,
  className,
}: {
  level?: HeadingLevel
  children: ReactNode
  /** The muted second line. */
  second?: ReactNode
  id?: string
  className?: string
}) {
  const Tag = `h${String(level)}` as 'h1' | 'h2' | 'h3'
  return (
    <Tag id={id} data-slot="heading" className={cn('text-balance', className)}>
      {children}
      {second !== undefined && (
        <>
          {' '}
          <span className="heading-second" data-part="second">
            {second}
          </span>
        </>
      )}
    </Tag>
  )
}
