/**
 * Where focus goes when the control that had it leaves the page (its row was removed, or the action it offered is
 * done): the element marked `data-focus-key="<key>"` inside `container`, or null. Keys are compared as plain strings,
 * so emails and versions need no escaping.
 */
export function keyedElement(container: HTMLElement | null, key: string | null | undefined): HTMLElement | null {
  if (!container || key === null || key === undefined) {
    return null
  }
  for (const element of container.querySelectorAll<HTMLElement>('[data-focus-key]')) {
    if (element.dataset.focusKey === key) {
      return element
    }
  }
  return null
}

/** The neighbour to move to when `items[index]` goes: the next one, else the previous one, else null. */
export function neighbourOf<T>(items: readonly T[], index: number): T | null {
  return items[index + 1] ?? items[index - 1] ?? null
}
