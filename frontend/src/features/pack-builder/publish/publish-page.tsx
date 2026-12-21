import { useState } from 'react'
import { toast } from 'sonner'

import { EmptyState } from '../../../components/shared/empty-state'
import { Alert } from '../../../components/ui/alert'
import { Badge, type BadgeTone } from '../../../components/ui/badge'
import { Button } from '../../../components/ui/button'
import { buttonClasses } from '../../../components/ui/button-classes'
import { ConfirmDialog } from '../../../components/ui/confirm-dialog'
import { ErrorState } from '../../../components/ui/states'
import { Section } from '../../../engine/pages/run-states'
import { errorMessage, messageFor } from '../../../lib/errors'
import { Link } from '../../../lib/navigation'
import { useDocumentTitle } from '../../../lib/use-document-title'
import { engineRoutes, isUserPack, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { ListingDetailView } from '../../marketplace/listing-detail'
import { Loading } from '../builder-common'
import { useUserPack } from '../pack-api'
import { packSources, usePackSummary } from '../pack-page/pack-page-api'
import { PackSections } from '../pack-page/pack-sections'
import { SecretProviderEditor } from '../tools/secret-provider-editor'
import { usePackSecrets } from '../tools/tools-api'
import { AccessSection } from './access-section'
import { InvitesSection } from './invites-section'
import { ListingEditor } from './listing-editor'
import { usePackListing, useSetPackWithdrawn, type PackListing } from './publish-api'
import { canPublish } from './publish-model'
import { VersionsSection } from './versions-section'

type PublishState = 'unpublished' | 'listed' | 'unlisted' | 'withdrawn'

/** SPEC §7: the Publish page's states. */
export function publishState(listing: PackListing): PublishState {
  if (listing.slug === null) {
    return 'unpublished'
  }
  return listing.status
}

const stateCopy: Record<PublishState, { label: string; tone: BadgeTone; text: string }> = {
  unpublished: { label: 'Not published yet', tone: 'neutral', text: 'Publish a first version to give the pack its address and listing.' },
  listed: { label: 'Listed', tone: 'success', text: 'It is in the marketplace for the people who may see it.' },
  unlisted: { label: 'Unlisted', tone: 'warning', text: 'It is hidden from browsing and new access requests. Apps that have access keep it.' },
  withdrawn: {
    label: 'Withdrawn',
    tone: 'danger',
    text: 'It is hidden, new runs are refused and apps have lost access. Restore it to list it again.',
  },
}

/** FR-522: who provides each secret, as published with the next version. */
function PublishSecrets({ projectId, owner }: { projectId: string; owner: boolean }) {
  const secrets = usePackSecrets(projectId)
  let body
  if (secrets.isPending) {
    body = <Loading label="Loading the secrets…" />
  } else if (secrets.isError) {
    body = <ErrorState error={secrets.error} onRetry={() => void secrets.refetch()} title="The secrets couldn't load" />
  } else if (secrets.data.length === 0) {
    body = <p className="text-sm text-muted-foreground">This pack has no secrets.</p>
  } else {
    body = (
      <ul aria-label="Secrets and who provides them" className="flex flex-col divide-y divide-border/60 rounded-xl border border-border">
        {secrets.data.map((s) => (
          <li key={s.name} className="flex flex-col gap-2 p-3">
            <code className="font-mono text-sm">{s.name}</code>
            {s.description && <p className="text-sm">{s.description}</p>}
            <SecretProviderEditor projectId={projectId} secret={s} owner={owner} />
          </li>
        ))}
      </ul>
    )
  }
  return (
    <Section id="publish-secrets-title" title="Secrets">
      <p className="mb-3 text-sm text-muted-foreground">
        Say who provides each value. The listing shows it with the hosts the value is sent to, never the value.
      </p>
      {body}
    </Section>
  )
}

/** FR-481: withdraw the whole pack, or restore it (it comes back unlisted; apps request access again). */
function PackStateSection({ projectId, listing, title }: { projectId: string; listing: PackListing; title: string }) {
  const change = useSetPackWithdrawn(projectId)
  const [confirming, setConfirming] = useState<'withdraw' | 'restore' | null>(null)
  const withdrawn = listing.status === 'withdrawn'
  return (
    <Section id="publish-state-title" title={withdrawn ? 'Restore' : 'Withdraw'}>
      <div className="flex flex-col gap-3">
        <p className="text-sm text-muted-foreground">
          {withdrawn
            ? 'Restoring brings the pack back unlisted. Apps that had access must request it again.'
            : 'Withdrawing hides the pack, refuses new runs and ends every app’s access. Runs already going finish. You can restore it later.'}
        </p>
        <div>
          <Button
            variant={withdrawn ? 'secondary' : 'danger'}
            onClick={() => {
              setConfirming(withdrawn ? 'restore' : 'withdraw')
            }}
          >
            {withdrawn ? 'Restore pack' : 'Withdraw pack'}
          </Button>
        </div>
      </div>
      <ConfirmDialog
        open={confirming !== null}
        title={confirming === 'restore' ? `Restore ${title}?` : `Withdraw ${title}?`}
        confirmLabel={confirming === 'restore' ? 'Restore pack' : 'Withdraw pack'}
        pendingLabel={confirming === 'restore' ? 'Restoring…' : 'Withdrawing…'}
        pending={change.isPending}
        destructive={confirming === 'withdraw'}
        onCancel={() => {
          setConfirming(null)
        }}
        onConfirm={() => {
          if (confirming === null) {
            return
          }
          const action = confirming
          change.mutate(action, {
            onSuccess: () => {
              setConfirming(null)
              toast.success(action === 'restore' ? `${title} restored, unlisted.` : `${title} withdrawn.`)
            },
            onError: (error) => {
              setConfirming(null)
              toast.error(errorMessage(error, 'withdrawPack'))
            },
          })
        }}
      >
        {confirming === 'restore'
          ? 'It comes back unlisted. List it from the listing when you are ready. Apps must request access again.'
          : 'It disappears from the marketplace, new runs are refused and every app loses access. Active runs finish.'}
      </ConfirmDialog>
    </Section>
  )
}

/**
 * FR-626: the publisher's preview of the listing, from the pack as it is now, with the same parts as its Pack page.
 */
function ListingPreview({ projectId }: { projectId: string }) {
  const summary = usePackSummary(projectId)
  let body
  if (summary.isPending) {
    body = <Loading label="Loading the preview…" />
  } else if (summary.isError) {
    body = <ErrorState error={summary.error} onRetry={() => void summary.refetch()} title="The preview couldn't load" />
  } else {
    body = <PackSections page={summary.data} level={4} prefix="Listing preview: " />
  }
  return (
    <Section id="publish-listing-preview-title" title="Listing preview">
      <p className="mb-3 text-sm text-muted-foreground">The pack as it is now, in the parts its listing and Pack page show.</p>
      {body}
    </Section>
  )
}

/** FR-625, §7.1: a copy of an official pack can't be published, and the page says why. */
function CopyNotPublishable() {
  const { project } = useEngineProject()
  return (
    <EmptyState
      variant="no_data"
      headingLevel={2}
      title="This copy can't be published"
      description={`${messageFor('PACK_NOT_PUBLISHABLE')} It is your own copy of the official ${project.pack?.title ?? ''} pack: a copy can't be published, listed or exported. You can still run it and change it here.`}
      action={
        <Link to={engineRoutes.pack} params={{ id: project.id }} className={buttonClasses('secondary')}>
          View the pack
        </Link>
      }
    />
  )
}

/**
 * /engine/:id/publish (FR-479–FR-482, FR-487, FR-488, FR-522, SPEC §7): a user pack's versions and the publish form, its
 * listing, the invite list, the apps with access (Owners: block, unblock), who provides each secret, withdraw or restore, and a preview of what the listing shows. Everyone in the
 * project reads it; only Owners act (SPEC §2). States: not published yet, listed, unlisted, withdrawn.
 */
export function PublishPage() {
  const { project, access } = useEngineProject()
  useDocumentTitle(`Publish · ${project.name}`)
  const userPack = isUserPack(project)
  const pack = useUserPack(project.id)
  // FR-625: the listing is read only once the pack is known not to be a copy (a copy has none; the page says why).
  const copy = pack.data?.source === packSources.copy
  const listing = usePackListing(project.id, userPack && pack.isSuccess && !copy)
  const owner = canPublish(access)

  if (userPack && copy) {
    return <CopyNotPublishable />
  }
  if (!userPack) {
    return (
      <EmptyState
        variant="no_data"
        headingLevel={2}
        title="Official packs are published by Tevrin"
        description="This project follows an official pack, which is already in the marketplace. If you change it here, your copy can't be published either: copies stay in this project."
        action={
          <Link to={engineRoutes.pack} params={{ id: project.id }} className={buttonClasses('secondary')}>
            View the pack
          </Link>
        }
      />
    )
  }

  const title = project.pack?.title ?? project.name
  let body
  if (pack.isError) {
    body = <ErrorState error={pack.error} onRetry={() => void pack.refetch()} title="The pack couldn't load" />
  } else if (listing.isPending) {
    body = <Loading label="Loading the listing…" />
  } else if (listing.isError) {
    body = <ErrorState error={listing.error} onRetry={() => void listing.refetch()} title="The listing couldn't load" />
  } else {
    const data = listing.data
    const state = publishState(data)
    body = (
      <>
        <Alert tone={state === 'withdrawn' ? 'warning' : 'info'} role="status" title={stateCopy[state].label}>
          <p>{stateCopy[state].text}</p>
          {data.slug && state !== 'withdrawn' && (
            <p className="mt-2">
              <Link to="/marketplace/$slug" params={{ slug: data.slug }} className="text-primary underline-offset-4 hover:underline">
                View it in the marketplace
              </Link>
            </p>
          )}
        </Alert>
        {!owner && <p className="text-sm text-muted-foreground">Only project Owners publish versions, edit the listing and manage invites.</p>}
        <VersionsSection projectId={project.id} packTitle={title} slug={data.slug} owner={owner} />
        <ListingEditor
          projectId={project.id}
          listing={data}
          owner={owner}
          onReload={() => {
            void listing.refetch()
          }}
        />
        {owner && <InvitesSection projectId={project.id} isPublic={data.visibility === 'public'} />}
        {owner && data.slug !== null && <AccessSection projectId={project.id} />}
        <PublishSecrets projectId={project.id} owner={owner} />
        {owner && data.slug !== null && <PackStateSection projectId={project.id} listing={data} title={title} />}
        {data.detail && (
          <Section id="publish-preview-title" title="What the listing shows">
            <p className="mb-3 text-sm text-muted-foreground">Worked out from version {data.latestVersion ?? ''}; you don&apos;t write this part.</p>
            <ListingDetailView detail={data.detail} level={4} />
          </Section>
        )}
        <ListingPreview projectId={project.id} />
      </>
    )
  }

  return (
    <section aria-labelledby="publish-title" className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center gap-2">
        <h2 id="publish-title" className="text-xl">
          Publish
        </h2>
        {listing.isSuccess && <Badge tone={stateCopy[publishState(listing.data)].tone}>{stateCopy[publishState(listing.data)].label}</Badge>}
      </div>
      {body}
    </section>
  )
}
