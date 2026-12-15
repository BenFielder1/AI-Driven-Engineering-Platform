import type { ReactNode } from 'react'

import { EmptyState } from '../../components/shared/empty-state'
import { panelClass } from '../../components/shared/panel-class'
import { buttonClasses } from '../../components/ui/button-classes'
import { ErrorState } from '../../components/ui/states'
import { Link, useSearch } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import { useEngineProject } from '../engine-projects/project/engine-project-access'
import { BuilderPage, canEditPack, Loading, UploadButton } from './builder-common'
import { usePackComponents, type ComponentDto, type ComponentKind } from './pack-api'

export interface ComponentListProps<K extends ComponentKind> {
  kind: K
  /** The h2 and document title, e.g. "Agents". */
  title: string
  /** "agent", "artefact template"… */
  noun: string
  /** The list route and the editor route (engineRoutes). */
  listTo: string
  itemTo: string
  emptyDescription: string
  upload: { label: string; accept: string; description: string }
  /** A row's second line (its kind, format, prompt version…). */
  meta: (item: ComponentDto<K>) => ReactNode
  /** FR-569: draws the loaded items in place of the plain list (the Agents page's role cards). */
  renderItems?: (items: ComponentDto<K>[]) => ReactNode
  /** The editor in create mode (`?new=1`). */
  renderCreate: () => ReactNode
  /** More of the page after the list (FR-455: the Tools page's secrets). */
  children?: ReactNode
}

/** `?new=1` on a builder list opens its create form. */
export const isCreating = (search: Record<string, string>) => search.new === '1'

/**
 * A builder list (FR-453, FR-454, FR-458, FR-459): the pack's components of one kind with New and Upload for
 * Contributors, and loading, empty and error states. `?new=1` shows the create form instead.
 */
export function ComponentList<K extends ComponentKind>(props: ComponentListProps<K>) {
  const { project, access } = useEngineProject()
  const search = useSearch()
  const list = usePackComponents(project.id, props.kind)
  const editable = canEditPack(access)
  const headingId = `pack-${props.kind}-title`
  const newLink = editable && (
    <Link to={props.listTo} params={{ id: project.id }} search={{ new: '1' }} className={buttonClasses('primary')}>
      New {props.noun}
    </Link>
  )

  if (editable && isCreating(search)) {
    return (
      <BuilderPage id={headingId} title={`New ${props.noun}`}>
        {props.renderCreate()}
      </BuilderPage>
    )
  }

  let body: ReactNode
  if (list.isPending) {
    body = <Loading label={`Loading ${props.title.toLowerCase()}…`} />
  } else if (list.isError) {
    body = <ErrorState error={list.error} onRetry={() => void list.refetch()} title={`The ${props.title.toLowerCase()} couldn't load`} />
  } else if (list.data.length === 0) {
    body = (
      <EmptyState
        variant="no_data"
        headingLevel={3}
        title={`No ${props.title.toLowerCase()} yet`}
        description={editable ? props.emptyDescription : `This pack has no ${props.title.toLowerCase()} yet.`}
        action={newLink}
      />
    )
  } else if (props.renderItems) {
    body = props.renderItems(list.data)
  } else {
    body = (
      <ul aria-label={props.title} className={cn(panelClass, 'flex flex-col divide-y divide-border/60')}>
        {list.data.map((item) => (
          <li key={item.key} className="flex flex-col gap-1 p-4">
            <Link to={props.itemTo} params={{ id: project.id, key: item.key }} className="font-medium underline-offset-4 hover:underline">
              {item.title}
            </Link>
            <span className="text-sm text-muted-foreground">
              <code className="font-mono text-xs">{item.key}</code> · {props.meta(item)}
            </span>
          </li>
        ))}
      </ul>
    )
  }

  return (
    <BuilderPage
      id={headingId}
      title={props.title}
      actions={
        <>
          {list.isSuccess && list.data.length > 0 && newLink}
          <UploadButton {...props.upload} />
        </>
      }
    >
      {body}
      {props.children}
    </BuilderPage>
  )
}
