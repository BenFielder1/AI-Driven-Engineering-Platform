import type { Schemas } from '../../../api/client'
import type { PipelineAccess } from '../../../engine/run-control/access'

/**
 * SPEC §2: publishing a version, editing the listing and the invite list, withdrawing and restoring, and saying who
 * provides each secret are for the Owner of the pack's engine project (an Admin who isn't a member acts as one).
 */
export const canPublish = (access: PipelineAccess) => access.role === 'owner'

/** FR-479: a version is `x.y.z` (the API decides VERSION_INVALID; this only spares a round trip). */
export const versionPattern = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/

/** §4.103: a pack slug. */
export const slugPattern = /^[a-z][a-z0-9-]{2,39}$/

/** FR-479: release notes are Markdown, at most 10,000 characters. */
export const NOTES_MAX = 10_000
/** FR-480: the listing's limits. */
export const SUMMARY_MAX = 160
export const DESCRIPTION_MAX = 10_000
export const TAGS_MAX = 5
/** FR-482: at most 200 invited addresses per pack. */
export const INVITES_MAX = 200

export function versionProblem(version: string): string | null {
  if (version.trim() === '') {
    return 'Enter a version.'
  }
  return versionPattern.test(version.trim()) ? null : 'Enter the version as MAJOR.MINOR.PATCH, for example 1.2.0.'
}

/** §4.103 slug rules (taken and reserved names are the API's 409 PACK_SLUG_TAKEN). */
export function slugProblem(slug: string): string | null {
  if (slug === '') {
    return 'Enter a name for the pack’s address.'
  }
  if (!slugPattern.test(slug) || slug.includes('--') || slug.endsWith('-')) {
    return 'Use 3–40 lower-case letters, digits and single hyphens, starting with a letter and not ending with a hyphen.'
  }
  return null
}

/** A slug suggested from the pack's title (`Triage desk` → `triage-desk`). */
export function suggestSlug(title: string): string {
  const slug = title
    .toLowerCase()
    .normalize('NFKD')
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^[^a-z]+/, '')
    .slice(0, 40)
    .replace(/-+$/, '')
  return slug.length >= 3 ? slug : ''
}

/** The next patch version after the newest one (`1.2.0` → `1.2.1`), or `1.0.0` for a first publish. */
export function nextVersion(versions: readonly Schemas['PackVersionDto'][]): string {
  const newest = versions
    .map((v) => v.version.split('.').map(Number))
    .filter((parts) => parts.length === 3 && parts.every(Number.isInteger))
    .sort((a, b) => (b[0] ?? 0) - (a[0] ?? 0) || (b[1] ?? 0) - (a[1] ?? 0) || (b[2] ?? 0) - (a[2] ?? 0))[0]
  return newest ? `${String(newest[0])}.${String(newest[1])}.${String((newest[2] ?? 0) + 1)}` : '1.0.0'
}

/** FR-480: a tag is 1–30 lower-case letters, digits and hyphens. */
export const tagPattern = /^[a-z0-9-]{1,30}$/

/** Tags typed as a comma-separated list: trimmed, lower-cased, without blanks and repeats. */
export function parseTags(text: string): string[] {
  return [...new Set(text.split(',').map((t) => t.trim().toLowerCase()).filter((t) => t !== ''))]
}

export function tagsProblem(tags: readonly string[]): string | null {
  if (tags.length > TAGS_MAX) {
    return `Use at most ${String(TAGS_MAX)} tags.`
  }
  const bad = tags.find((t) => !tagPattern.test(t))
  return bad ? `“${bad}” isn’t a tag: use up to 30 lower-case letters, digits and hyphens.` : null
}

/** A plausible email address (the API checks it again). */
const emailPattern = /^[^\s@,;]+@[^\s@,;]+\.[^\s@,;]+$/

/**
 * FR-482: addresses pasted or typed into the invite box, split on commas, semicolons, spaces and new lines. Repeats are
 * dropped (case-insensitively, as §4.108 compares them); `invalid` are the pieces that aren't addresses.
 */
export function parseEmails(text: string): { emails: string[]; invalid: string[] } {
  const seen = new Set<string>()
  const emails: string[] = []
  const invalid: string[] = []
  for (const piece of text.split(/[\s,;]+/)) {
    const email = piece.trim()
    if (email === '') {
      continue
    }
    if (!emailPattern.test(email)) {
      invalid.push(email)
      continue
    }
    if (!seen.has(email.toLowerCase())) {
      seen.add(email.toLowerCase())
      emails.push(email)
    }
  }
  return { emails, invalid }
}
