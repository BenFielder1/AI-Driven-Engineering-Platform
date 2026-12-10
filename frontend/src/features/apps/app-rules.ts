import { z } from 'zod'

import type { StatusTone } from '../../components/shared/status-badge'
import type { DeveloperApp } from './apps-api'

/** The API's limits (DeveloperAppRules, FR-472): name 1–100, description up to 1,000, website up to 2,000 characters. */
export const appLimits = { nameMax: 100, descriptionMax: 1000, websiteUrlMax: 2000 } as const

/** SPEC §7's empty-state copy for /apps. */
export const APPS_EMPTY_COPY = 'Register an app to call workflows from your own software'

/** The environment variable the token request reads the secret from: the page never prints a secret into a snippet. */
export const SECRET_ENV_VAR = 'TEVRIN_CLIENT_SECRET'

const absoluteHttpUrl = (value: string) => {
  try {
    const url = new URL(value)
    return (url.protocol === 'http:' || url.protocol === 'https:') && url.host !== ''
  } catch {
    return false
  }
}

/** FR-472: the create and edit form (`websiteUrl` optional, an absolute http or https URL). */
export const appFormSchema = z.object({
  name: z
    .string()
    .trim()
    .min(1, 'Enter a name for the app.')
    .max(appLimits.nameMax, `Use at most ${String(appLimits.nameMax)} characters.`),
  description: z
    .string()
    .trim()
    .max(appLimits.descriptionMax, `Use at most ${String(appLimits.descriptionMax)} characters.`),
  websiteUrl: z
    .string()
    .trim()
    .max(appLimits.websiteUrlMax, `Use at most ${String(appLimits.websiteUrlMax)} characters.`)
    .refine((v) => v === '' || absoluteHttpUrl(v), 'Enter an absolute http or https URL, such as https://example.com.'),
})

export type AppFormValues = z.infer<typeof appFormSchema>

export const appStatusLabels: Record<DeveloperApp['status'], string> = { active: 'Active', disabled: 'Disabled' }
export const appStatusTones: Record<DeveloperApp['status'], StatusTone> = { active: 'success', disabled: 'neutral' }

/** A POSIX shell single-quoted word. */
export function shellQuote(value: string): string {
  return `'${value.replaceAll("'", `'\\''`)}'`
}

/**
 * FR-476, FR-485: a ready-to-run client credentials token request, for `scope` (e.g. `pack:acme-triage`, §4.110) when
 * given. The secret is read from `$TEVRIN_CLIENT_SECRET`, so the snippet never contains it.
 */
export function tokenRequestSnippet(tokenEndpoint: string, clientId: string, scope?: string): string {
  const grant = `  --data 'grant_type=client_credentials'`
  return [
    `curl -X POST ${shellQuote(tokenEndpoint)} \\`,
    `  --user "${clientId.replaceAll(/["$`\\]/g, '\\$&')}:$${SECRET_ENV_VAR}" \\`,
    ...(scope === undefined ? [grant] : [`${grant} \\`, `  --data-urlencode ${shellQuote(`scope=${scope}`)}`]),
  ].join('\n')
}

/** FR-474: the RFC 7591 body Tevrin accepts (client credentials only; `client_name` required). */
export function registrationBody(clientName: string) {
  return {
    client_name: clientName,
    grant_types: ['client_credentials'],
    token_endpoint_auth_method: 'client_secret_basic',
  }
}

/** FR-474, FR-475: a ready-to-run dynamic client registration with the initial access token as the Bearer token. */
export function registrationRequestSnippet(registrationEndpoint: string, initialAccessToken: string, clientName = 'My app'): string {
  return [
    `curl -X POST ${shellQuote(registrationEndpoint)} \\`,
    `  --header ${shellQuote(`Authorization: Bearer ${initialAccessToken}`)} \\`,
    `  --header 'Content-Type: application/json' \\`,
    `  --data ${shellQuote(JSON.stringify(registrationBody(clientName), null, 2))}`,
  ].join('\n')
}
