import type { SprintDiagram, SprintDocPage, SprintLink } from '../stores/tasks'

export type SprintEntry =
  | { kind: 'url'; key: string; label: string; link: SprintLink }
  | { kind: 'doc'; key: string; label: string; docPage: SprintDocPage }
  | { kind: 'diagram'; key: string; label: string; diagram: SprintDiagram }

export function hostOf(url: string): string {
  try {
    return new URL(url).hostname.replace(/^www\./, '')
  } catch {
    return url
  }
}

export function linkLabel(link: SprintLink): string {
  return link.label || hostOf(link.url)
}

export function sortedEntries(links: SprintLink[], docPages: SprintDocPage[], diagrams: SprintDiagram[]): SprintEntry[] {
  const entries: SprintEntry[] = [
    ...links.map((link) => ({ kind: 'url' as const, key: `url-${link.id}`, label: linkLabel(link), link })),
    ...docPages.map((docPage) => ({ kind: 'doc' as const, key: `doc-${docPage.id}`, label: docPage.title, docPage })),
    ...diagrams.map((diagram) => ({ kind: 'diagram' as const, key: `diagram-${diagram.id}`, label: diagram.title, diagram })),
  ]
  return entries.sort((a, b) => a.label.localeCompare(b.label, undefined, { sensitivity: 'base', numeric: true }))
}

/** The same site always gets the same color : the icon stays recognizable without its favicon */
export function hueOf(url: string): number {
  return [...hostOf(url)].reduce((hash, character) => (hash * 31 + character.charCodeAt(0)) % 360, 7)
}

/** A typed address without scheme is a web page */
export function normalizedUrl(url: string): string {
  const trimmed = url.trim()
  return /^[a-z][a-z0-9+.-]*:\/\//i.test(trimmed) ? trimmed : `https://${trimmed}`
}
