import { zodResolver } from '@hookform/resolvers/zod'
import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { useForm } from 'react-hook-form'
import type { z } from 'zod'

import { Alert, ErrorSummary } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { fieldErrorSummary } from '../../components/ui/form-errors'
import { LoadingState, PageHeader } from '../../components/ui/states'
import { TextAreaField } from '../../components/ui/textarea-field'
import { applyFieldErrors, errorMessage, isApiError, messageFor, type ErrorCode } from '../../lib/errors'
import { Link, useAppRouter } from '../../lib/navigation'
import { useDocumentTitle } from '../../lib/use-document-title'
import { authKeys } from '../auth/auth-api'
import { approveEffect, rejectEffect } from '../gates/gate-effects'
import { commentSchema, GATE_COMMENT_MAX } from '../gates/gate-schemas'
import type { PipelineGate } from '../gates/gates-api'
import { approvalDecisionLabels, artifactTypeLabels, gateTypeLabels } from '../projects/labels'
import { formatDateTime } from '../../lib/format'
import { RelativeTime } from '../projects/relative-time'
import { useApprovalLink, useConfirmApprovalLink, type ApprovalLinkView } from './approvals-api'
import { panelClass } from '../../components/shared/panel-class'
import { cn } from '../../lib/utils'

type CommentValues = z.infer<typeof commentSchema>

/** Outcomes that end the page: the link can't (or can no longer) be confirmed. */
type Terminal = 'LINK_USED' | 'LINK_EXPIRED' | 'FORBIDDEN' | 'NOT_FOUND' | 'GATE_NOT_PENDING'
const terminalCodes: readonly ErrorCode[] = ['LINK_USED', 'LINK_EXPIRED', 'FORBIDDEN', 'NOT_FOUND', 'GATE_NOT_PENDING']

const terminalTitles: Record<Terminal, string> = {
  LINK_USED: 'This link has already been used',
  LINK_EXPIRED: 'This link has expired',
  FORBIDDEN: "You can't use this link",
  NOT_FOUND: 'Approval link not found',
  GATE_NOT_PENDING: 'This gate is already closed',
}

/** A 200 normally says `valid` or `gate_closed`; `used`/`expired` are mapped too, should the API send them. */
const statusTerminal: Record<Exclude<ApprovalLinkView['status'], 'valid'>, Terminal> = {
  gate_closed: 'GATE_NOT_PENDING',
  used: 'LINK_USED',
  expired: 'LINK_EXPIRED',
}

function terminalOf(error: unknown): Terminal | null {
  return isApiError(error) && error.errorCode !== null && terminalCodes.includes(error.errorCode)
    ? (error.errorCode as Terminal)
    : null
}

/**
 * FR-48: the token is a credential in the URL. `no-referrer` keeps it out of the Referer header of anything this
 * page loads or links to (React hoists the tag into <head> while the page is shown).
 */
function NoReferrer() {
  return <meta name="referrer" content="no-referrer" />
}

/** A heading that takes focus when it appears, so the new state is announced (NFR-A11Y). */
function FocusHeading({ children }: { children: string }) {
  const ref = useRef<HTMLHeadingElement>(null)
  useDocumentTitle(children)
  useEffect(() => {
    ref.current?.focus()
  }, [])
  return (
    <h1 ref={ref} tabIndex={-1} className="mb-4 text-2xl font-semibold tracking-tight focus:outline-none">
      {children}
    </h1>
  )
}

const isSdlcGate = (type: string): type is keyof typeof gateTypeLabels => Object.hasOwn(gateTypeLabels, type)
const isSdlcStageGate = (type: string): type is keyof typeof approveEffect => Object.hasOwn(approveEffect, type)

/** FR-613: the gate's name: a Build gate's lifecycle label, any other pack's gate title. */
export function gateLabel(view: Pick<ApprovalLinkView, 'gateType' | 'gateTitle' | 'projectKind'>): string {
  return view.projectKind === 'sdlc' && isSdlcGate(view.gateType) ? gateTypeLabels[view.gateType] : view.gateTitle
}

/** The app sections a gate's page can be in. */
const GATE_PAGE = /^\/(build|engine|apps|gates)(\/|$)/
// A backslash, a doubled slash or a control character could turn the path into another origin.
// eslint-disable-next-line no-control-regex
const UNSAFE = /[\\\u0000-\u001f\u007f]|\/\//

/** Whether `path` is a same-origin app path (also once percent-decoded, so `%2F%2F` or `%5C` can't sneak through). */
export function isSafeGatePagePath(path: string): boolean {
  let decoded: string
  try {
    decoded = decodeURIComponent(path)
  } catch {
    return false
  }
  return [path, decoded].every((p) => GATE_PAGE.test(p) && !UNSAFE.test(p))
}

/**
 * FR-613: the page the gate is shown on (a Build project's page, an engine run page or an app's run page). Anything
 * else falls back as the backend does: the project's page, or the gate inbox for an app's gate.
 */
export function gatePagePath(view: Pick<ApprovalLinkView, 'pagePath' | 'projectId' | 'projectKind'>): string {
  if (isSafeGatePagePath(view.pagePath)) {
    return view.pagePath
  }
  if (view.projectKind === 'engine') {
    return `/engine/${view.projectId}`
  }
  return view.projectKind === 'app' ? '/gates' : `/build/${view.projectId}`
}

function TerminalState({ code, view }: { code: Terminal; view?: ApprovalLinkView }) {
  return (
    <>
      <FocusHeading>{terminalTitles[code]}</FocusHeading>
      <Alert tone={code === 'FORBIDDEN' || code === 'NOT_FOUND' ? 'error' : 'warning'}>
        <p>{messageFor(code, 'approvalLink')}</p>
      </Alert>
      <div className="mt-4 flex flex-wrap gap-2">
        {view && code !== 'FORBIDDEN' ? (
          <Link to={gatePagePath(view)} className={buttonClasses('secondary')}>
            Open {view.projectName}
          </Link>
        ) : (
          <Link to="/home" className={buttonClasses('secondary')}>
            Go to Home
          </Link>
        )}
      </div>
    </>
  )
}

function Summary({ view }: { view: ApprovalLinkView }) {
  const a = view.artifactSummary
  return (
    <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-sm">
      <dt className="text-muted-foreground">Project</dt>
      <dd className="break-words">
        <Link to={gatePagePath(view)} className="font-medium text-primary underline">
          {view.projectName}
        </Link>
      </dd>
      <dt className="text-muted-foreground">Gate</dt>
      <dd>{gateLabel(view)}</dd>
      <dt className="text-muted-foreground">Decision</dt>
      <dd className="font-semibold">{approvalDecisionLabels[view.decision]}</dd>
      {a && (
        <>
          <dt className="text-muted-foreground">Artifact</dt>
          <dd className="break-words">
            {artifactTypeLabels[a.type]} v{a.version}
            {a.title && <> — {a.title}</>}
          </dd>
        </>
      )}
      <dt className="text-muted-foreground">Link expires</dt>
      <dd>
        {formatDateTime(view.expiresAt)} (<RelativeTime iso={view.expiresAt} />)
      </dd>
    </dl>
  )
}

/** A Build stage gate's effect (SPEC §4.2); other packs' gates say theirs on the gate's page. */
const effectOf = (view: ApprovalLinkView) => {
  if (view.projectKind !== 'sdlc' || !isSdlcStageGate(view.gateType)) {
    return null
  }
  return view.decision === 'approve' ? approveEffect[view.gateType] : rejectEffect[view.gateType]
}

function ConfirmForm({
  token,
  view,
  onDone,
}: {
  token: string
  view: ApprovalLinkView
  onDone: (result: { gate: PipelineGate } | { terminal: Terminal }) => void
}) {
  const confirm = useConfirmApprovalLink(token, view.projectId, view.runId)
  const [serverErrors, setServerErrors] = useState<string[]>([])
  const reject = view.decision === 'reject'
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitted },
  } = useForm<CommentValues>({ resolver: zodResolver(commentSchema), defaultValues: { comment: '' } })

  const onSubmit = handleSubmit(({ comment }) => {
    setServerErrors([])
    confirm.mutate(comment.trim() ? { comment } : {}, {
      onSuccess: (gate) => {
        onDone({ gate })
      },
      onError: (error) => {
        const terminal = terminalOf(error)
        if (terminal) {
          onDone({ terminal })
          return
        }
        const unmatched = applyFieldErrors(error, setError, ['comment'])
        setServerErrors(
          unmatched.length > 0 ? unmatched : isApiError(error, 'VALIDATION') ? [] : [errorMessage(error, 'approvalLink')],
        )
      },
    })
  })

  const effect = effectOf(view)
  return (
    <form noValidate onSubmit={(e) => void onSubmit(e)} aria-labelledby="confirm-title" className="mt-6 flex flex-col gap-4">
      <h2 id="confirm-title" className="text-lg">
        {reject ? 'Confirm the rejection' : 'Confirm the approval'}
      </h2>
      {effect && <p className="text-sm">{effect}</p>}
      <ErrorSummary
        title="We couldn't record your decision"
        errors={[
          ...serverErrors.map((message) => ({ message })),
          ...(isSubmitted ? fieldErrorSummary(errors, { comment: 'approval-comment' }) : []),
        ]}
      />
      <TextAreaField
        id="approval-comment"
        label={reject ? 'Feedback (optional)' : 'Comment (optional)'}
        rows={4}
        maxLength={GATE_COMMENT_MAX}
        error={errors.comment?.message}
        {...register('comment')}
      />
      <div className="flex flex-wrap gap-2">
        <Button
          type="submit"
          variant={reject ? 'danger' : 'primary'}
          pending={confirm.isPending}
          pendingLabel={reject ? 'Rejecting…' : 'Approving…'}
        >
          {reject ? 'Confirm rejection' : 'Confirm approval'}
        </Button>
        <Link to={gatePagePath(view)} className={buttonClasses('secondary')}>
          Cancel
        </Link>
      </div>
    </form>
  )
}

/**
 * /approvals/:token (FR-48, SPEC §7): what a one-click link decides, and a confirmation (with an optional comment)
 * that records it. Expired, used, forbidden, not found and gate-closed links say that nothing changed. A signed-out
 * user is sent to sign in and comes back here.
 */
export function ApprovalPage({ token }: { token: string }) {
  const router = useAppRouter()
  const queryClient = useQueryClient()
  const link = useApprovalLink(token)
  const [result, setResult] = useState<{ gate: PipelineGate } | { terminal: Terminal } | null>(null)
  const unauthenticated = link.isError && isApiError(link.error, 'UNAUTHENTICATED')

  // The app's global 401 handler (main.tsx) does the same; this keeps the page correct on its own. Signing in returns
  // here through the login page's same-origin `returnUrl`.
  useEffect(() => {
    if (unauthenticated) {
      queryClient.setQueryData(authKeys.me(), null)
      const returnUrl = router.state.location.href
      void router.navigate({ to: '/login', search: { returnUrl }, replace: true })
    }
  }, [unauthenticated, router, queryClient])

  let content
  if (link.isPending || unauthenticated) {
    content = <LoadingState label="Loading the approval…" />
  } else if (link.isError) {
    const terminal = terminalOf(link.error)
    content = terminal ? (
      <TerminalState code={terminal} />
    ) : (
      <>
        <FocusHeading>Approval</FocusHeading>
        <Alert tone="error" role="alert" title="The approval couldn't load">
          <p>{errorMessage(link.error, 'approvalLink')}</p>
          <Button variant="secondary" className="mt-2" onClick={() => void link.refetch()}>
            Try again
          </Button>
        </Alert>
      </>
    )
  } else if (result && 'terminal' in result) {
    content = <TerminalState code={result.terminal} view={link.data} />
  } else if (result) {
    const label = gateLabel(link.data)
    content = (
      <>
        <FocusHeading>{result.gate.status === 'rejected' ? `${label} rejected` : `${label} approved`}</FocusHeading>
        <Alert tone="success" role="status">
          <p>
            Your decision on {link.data.projectName} was recorded. This link can&apos;t be used again.
          </p>
        </Alert>
        <Link to={gatePagePath(link.data)} className={buttonClasses('primary', 'mt-4')}>
          Open {link.data.projectName}
        </Link>
      </>
    )
  } else if (link.data.status !== 'valid') {
    content = <TerminalState code={statusTerminal[link.data.status]} view={link.data} />
  } else {
    const view = link.data
    content = (
      <>
        <PageHeader title={`${approvalDecisionLabels[view.decision]} ${gateLabel(view).toLowerCase()}?`} />
        <section aria-label="Approval summary" className={cn(panelClass, 'p-4')}>
          <Summary view={view} />
        </section>
        <ConfirmForm token={token} view={view} onDone={setResult} />
      </>
    )
  }

  return (
    <div className="mx-auto max-w-2xl">
      <NoReferrer />
      {content}
    </div>
  )
}
