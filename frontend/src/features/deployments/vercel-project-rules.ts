/** Client-side checks mirroring the API (CreateVercelProjectRequest, PutDeploymentEnv); the API re-validates. */

/** A valid Vercel project name from a project slug or name ("Inventory Tracker" → "inventory-tracker"). */
export function suggestVercelProjectName(text: string): string {
  return (
    text
      .toLowerCase()
      .replace(/[^a-z0-9._-]+/g, '-')
      .replace(/-{3,}/g, '--')
      .replace(/^[-.]+|[-.]+$/g, '')
      .slice(0, 100) || 'tevrin-app'
  )
}

const ENV_KEY = /^[A-Za-z_][A-Za-z0-9_]*$/
export const ENV_KEY_MAX = 256
export const ENV_VALUE_MAX = 64 * 1024

/** FR-88: `^[A-Za-z_][A-Za-z0-9_]*$`, up to 256. */
export function checkEnvKey(v: string): string | null {
  const t = v.trim()
  if (!t) {
    return 'Enter the variable name, such as NEXT_PUBLIC_API_URL.'
  }
  if (t.length > ENV_KEY_MAX) {
    return `Names are at most ${String(ENV_KEY_MAX)} characters.`
  }
  return ENV_KEY.test(t) ? null : 'Use letters, digits and "_" only, not starting with a digit.'
}
