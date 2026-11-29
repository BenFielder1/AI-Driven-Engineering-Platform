import type { DiffLine } from './side-by-side'

/**
 * The largest pair compared in the browser (lines × lines): the comparison keeps an LCS table of that many cells.
 * Larger pairs say so instead of freezing the tab.
 */
export const maxCompareCells = 4_000_000

const splitLines = (text: string) => text.replaceAll('\r\n', '\n').split('\n')

/** Whether `from` and `to` are small enough to compare here (see `maxCompareCells`). */
export function canCompare(from: string, to: string): boolean {
  return (splitLines(from).length + 1) * (splitLines(to).length + 1) <= maxCompareCells
}

/**
 * FR-372: the line diff of two texts in the API's `lines` shape (context, removed, added), from their longest common
 * subsequence. Project-scope versions arrive with their content, and the API has no diff route for them, so the
 * Project artifacts section compares in the browser and renders with the shared `DiffView`.
 */
export function lineDiff(from: string, to: string): DiffLine[] {
  const a = splitLines(from)
  const b = splitLines(to)
  const width = b.length + 1
  // lcs[i * width + j]: the LCS length of a[i..] and b[j..].
  const lcs = new Uint32Array((a.length + 1) * width)
  for (let i = a.length - 1; i >= 0; i -= 1) {
    for (let j = b.length - 1; j >= 0; j -= 1) {
      lcs[i * width + j] =
        a[i] === b[j] ? (lcs[(i + 1) * width + j + 1] ?? 0) + 1 : Math.max(lcs[(i + 1) * width + j] ?? 0, lcs[i * width + j + 1] ?? 0)
    }
  }
  const lines: DiffLine[] = []
  let i = 0
  let j = 0
  while (i < a.length || j < b.length) {
    if (i < a.length && j < b.length && a[i] === b[j]) {
      lines.push({ kind: 'context', oldLine: i + 1, newLine: j + 1, text: a[i] ?? '', skipped: null })
      i += 1
      j += 1
    } else if (i < a.length && (j >= b.length || (lcs[(i + 1) * width + j] ?? 0) >= (lcs[i * width + j + 1] ?? 0))) {
      lines.push({ kind: 'removed', oldLine: i + 1, newLine: null, text: a[i] ?? '', skipped: null })
      i += 1
    } else {
      lines.push({ kind: 'added', oldLine: null, newLine: j + 1, text: b[j] ?? '', skipped: null })
      j += 1
    }
  }
  return lines
}

/**
 * As the API collapses its diffs: each change keeps `context` unchanged lines either side, and every other run of
 * unchanged lines becomes one `skipped` entry with the first hidden line's numbers. Identical texts are one `skipped`.
 */
export function collapseDiff(lines: readonly DiffLine[], context = 3): DiffLine[] {
  const keep = new Array<boolean>(lines.length).fill(false)
  lines.forEach((line, i) => {
    if (line.kind === 'added' || line.kind === 'removed') {
      keep.fill(true, Math.max(0, i - context), Math.min(lines.length, i + context + 1))
    }
  })
  const out: DiffLine[] = []
  let i = 0
  while (i < lines.length) {
    const line = lines[i]
    if (!line) {
      break
    }
    if (keep[i]) {
      out.push(line)
      i += 1
      continue
    }
    let count = 0
    while (i + count < lines.length && !keep[i + count]) {
      count += 1
    }
    out.push({ kind: 'skipped', oldLine: line.oldLine, newLine: line.newLine, text: '', skipped: count })
    i += count
  }
  return out
}
