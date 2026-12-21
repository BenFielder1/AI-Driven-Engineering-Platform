import { useQueryClient } from '@tanstack/react-query'
import { useContext, useEffect, useState } from 'react'

import { pipelineLiveBus } from '../../engine/live/live-bus'
import { projectIdOf } from '../../engine/live/pipeline-live'
import { applyBuildCheckUpdate } from '../execution/build-checks-api'
import { notificationKeys } from '../notifications/notifications-api'
import { invalidatePackQueries } from '../pack-builder/pack-api'
import { projectKeys, type Project } from '../projects/projects-api'
import { LiveConnectionContext } from './live-connection'
import { invalidateAfterJoin, invalidateForEvent } from './live-invalidation'

/**
 * `connecting` until joined; `live` while receiving events; `reconnecting` while SignalR retries; `offline` when the
 * connection or the join failed (the page still works, it just doesn't refresh by itself).
 */
export type LiveStatus = 'connecting' | 'live' | 'reconnecting' | 'offline'

/**
 * FR-47, FR-92: the event types that raise a notification (mirrors `NotificationRules.ForEvent` in Tevrin.Domain). Other
 * events never change the bell, so they don't refresh it. `CONNECTION_INVALID` raises the personal `connection_invalid`
 * notification; a project-scoped one (an LLM or Vercel connection) arrives on the project hub, a GitHub one (no project)
 * is picked up by the bell's poll.
 */
export const NOTIFYING_EVENT_TYPES: ReadonlySet<string> = new Set([
  'GATE_CREATED',
  'GATE_OVERDUE',
  'ARTIFACT_CREATED',
  'ARTIFACT_RESTORED',
  'STEP_BLOCKED',
  'RUN_FAILED',
  'BUDGET_EXCEEDED',
  'REVIEW_COMPLETED',
  'RELEASE_COMPLETED',
  'RELEASE_FAILED',
  'RELEASE_AWAITING_MERGE',
  'ROLLBACK_COMPLETED',
  'DEPLOYMENT_FAILED',
  'DEPLOYMENT_PREVIEW_READY',
  'CONNECTION_INVALID',
  'LLM_BINDING_CLEARED',
  // FR-136, FR-155.
  'GIT_BINDING_CLEARED',
  'DATABASE_PROVISIONING_FAILED',
  'DATABASE_EXPIRING',
  'MIGRATION_RUN_FAILED',
  'DEPLOYMENT_TARGET_FAILED',
  // FR-193 (stack_profile_ready rides on ARTIFACT_CREATED and RUN_FAILED).
  'TRACKER_IMPORT_FAILED',
])

/** Trailing debounce for the notification refresh, so a burst of events (a draft, an execution run) refetches once. */
export const NOTIFICATION_REFRESH_DEBOUNCE_MS = 500

/**
 * FR-46: while a project page is open, receive its events over the projects hub and refresh the affected queries.
 * Joins the project's group on connect and after every automatic reconnect, then refetches what may have been missed
 * (see `invalidateAfterJoin`), leaves it and closes the connection on unmount.
 */
export function useProjectLive(projectId: string): LiveStatus {
  const factory = useContext(LiveConnectionContext)
  const queryClient = useQueryClient()
  const [status, setStatus] = useState<LiveStatus>('connecting')

  useEffect(() => {
    let disposed = false
    let notificationRefresh: ReturnType<typeof setTimeout> | undefined
    const connection = factory()
    const update = (next: LiveStatus) => {
      if (!disposed) {
        setStatus(next)
      }
    }
    // FR-626: a pack change missed while disconnected; only after a rejoin (the first load is fresh), and only for an
    // engine project with a pack (its pack queries aren't under the project's key, so invalidateAfterJoin misses them).
    const refreshPackAfterJoin = (rejoin: boolean) => {
      const project = queryClient.getQueryData<Project>(projectKeys.detail(projectId))
      if (rejoin && project?.kind === 'engine' && project.pack) {
        void invalidatePackQueries(queryClient, projectId)
      }
    }
    const join = async (rejoin: boolean) => {
      try {
        await connection.invoke('Join', projectId)
        if (disposed) {
          return
        }
        // Events sent before the join completed (while the page was opening, or while disconnected) never reach this
        // client, so everything about the project is refetched now, the page's first-load queries included.
        void invalidateAfterJoin(queryClient, projectId)
        refreshPackAfterJoin(rejoin)
        pipelineLiveBus.resync(projectId)
        update('live')
      } catch {
        // FORBIDDEN (no longer a member) or the hub is unavailable: stay usable without live updates. After a
        // reconnect, events were lost while disconnected and none will arrive now, so refetch once anyway (the join is
        // tried again on the next reconnect).
        if (rejoin && !disposed) {
          void invalidateAfterJoin(queryClient, projectId)
          refreshPackAfterJoin(rejoin)
          pipelineLiveBus.resync(projectId)
        }
        update('offline')
      }
    }

    connection.onProjectEvent((message) => {
      if (!disposed && message.projectId === projectId) {
        void invalidateForEvent(queryClient, projectId, message.category, message.type)
        // FR-47: an event that may notify someone refreshes the bell's unread count and the notification lists soon rather
        // than at the next 30 s poll (which stays as the fallback). Debounced, and without cancelling an in-flight fetch,
        // so a burst of events doesn't abort and restart the same requests over and over.
        if (NOTIFYING_EVENT_TYPES.has(message.type)) {
          clearTimeout(notificationRefresh)
          notificationRefresh = setTimeout(() => {
            notificationRefresh = undefined
            if (!disposed) {
              void queryClient.invalidateQueries({ queryKey: notificationKeys.all }, { cancelRefetch: false })
            }
          }, NOTIFICATION_REFRESH_DEBOUNCE_MS)
        }
      }
    })
    // FR-259: the build check item goes straight into the cached list; its BUILD_CHECK_* projectEvent (category `step`)
    // also refreshes the execution queries, so a missed message is caught up by that refetch.
    connection.onBuildCheckUpdated((message) => {
      if (!disposed && message.projectId === projectId) {
        applyBuildCheckUpdate(queryClient, projectId, message.check)
      }
    })
    // FR-302: pipeline messages go to the engine views that are open (src/engine/live/live-bus.ts).
    connection.onPipelineEvent((event) => {
      const eventProject = projectIdOf(event) ?? projectId
      if (!disposed && eventProject === projectId) {
        pipelineLiveBus.publish(projectId, event)
      }
    })
    // FR-626, D-1.1.0-43: a saved change to the pack (in another tab, or by someone else) refreshes the Pack page, the
    // builder lists and the project (FR-624: the first save points it at its copy). The message carries no content.
    connection.onPackUpdated((message) => {
      if (!disposed && message.projectId === projectId) {
        void invalidatePackQueries(queryClient, projectId)
      }
    })
    connection.onReconnecting(() => {
      update('reconnecting')
    })
    connection.onReconnected(() => {
      if (disposed) {
        return
      }
      // Events sent while we were disconnected are lost: rejoin, then refresh everything about the project (after the
      // join, so nothing sent during the rejoin is missed either).
      void join(true)
    })
    connection.onClose(() => {
      update('offline')
    })

    void connection
      .start()
      .then(() => (disposed ? undefined : join(false)))
      .catch(() => {
        update('offline')
      })

    return () => {
      disposed = true
      clearTimeout(notificationRefresh)
      void connection
        .invoke('Leave', projectId)
        .catch(() => undefined)
        .finally(() => void connection.stop().catch(() => undefined))
    }
  }, [factory, projectId, queryClient])

  return status
}
