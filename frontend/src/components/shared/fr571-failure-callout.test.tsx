import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'

import { ApiError, errorMessages, errorNextSteps } from '../../lib/errors'
import { ErrorState } from '../ui/states'
import { FailureCallout } from './failure-callout'

describe('FR-571: FailureCallout says three things', () => {
  it('FR571_three_parts: what happened, what Tevrin did and what you can do, with the actions', () => {
    render(
      <FailureCallout
        role="group"
        label="Stage error"
        title="Tailor the CV failed"
        happened="The model provider returned an error."
        detail="529 overloaded"
        did="Tried 3 times, then stopped the run at “Tailor the CV”."
        canDo="Run it again in a moment, or choose another model."
        actions={<button type="button">Show this stage’s timeline</button>}
      />,
    )
    const callout = screen.getByRole('group', { name: 'Stage error' })
    const terms = within(callout).getAllByRole('term').map((t) => t.textContent)
    expect(terms).toEqual(['What happened', 'What Tevrin did', 'What you can do'])
    expect(callout).toHaveTextContent('The model provider returned an error.')
    expect(callout).toHaveTextContent('Tried 3 times, then stopped the run at “Tailor the CV”.')
    expect(within(callout).getByRole('button', { name: 'Show this stage’s timeline' })).toBeInTheDocument()
  })

  it('FR571_unknown_did_is_left_out: nothing is claimed when the data shows nothing', () => {
    render(<FailureCallout happened="Something failed." canDo="Try again." />)
    expect(screen.getAllByRole('term').map((t) => t.textContent)).toEqual(['What happened', 'What you can do'])
  })

  it('FR571_shared_error_state: a page-level load error uses the callout, with the code\'s copy and next step, never the bare code', async () => {
    const retry = vi.fn()
    render(<ErrorState error={new ApiError({ status: 403, errorCode: 'FORBIDDEN' })} onRetry={retry} title="The runs couldn't load" />)
    const alert = screen.getByRole('alert')
    expect(alert).toHaveTextContent("The runs couldn't load")
    expect(alert).toHaveTextContent(errorMessages.FORBIDDEN)
    expect(alert).toHaveTextContent('Nothing was changed.')
    expect(alert).toHaveTextContent(errorNextSteps.FORBIDDEN)
    expect(alert).not.toHaveTextContent('FORBIDDEN')
    await userEvent.setup().click(within(alert).getByRole('button', { name: 'Try again' }))
    expect(retry).toHaveBeenCalledOnce()
  })
})
