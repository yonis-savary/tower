import { toPng, toSvg } from 'html-to-image'
import type { GraphNode } from '@vue-flow/core'
import { boundsOf, framing } from './diagrams'
import { themeVariables, type ExportTheme } from './diagramThemes'

export type ImageFormat = 'png' | 'svg'

const PADDING = 40

const SIDES = ['top', 'right', 'bottom', 'left']
const SVG_PAINT = ['fill', 'fill-opacity', 'stroke', 'stroke-width', 'stroke-dasharray', 'stroke-linecap', 'stroke-linejoin', 'stroke-opacity', 'opacity']
// html-to-image copies every computed property on every element otherwise, which makes an SVG of several megabytes
const DRAWN_PROPERTIES = [
  'display', 'position', ...SIDES, 'z-index', 'box-sizing', 'overflow', 'visibility',
  'width', 'height', 'min-width', 'min-height', 'max-width', 'max-height', 'transform', 'transform-origin',
  ...SIDES.map((side) => `margin-${side}`), ...SIDES.map((side) => `padding-${side}`),
  ...SIDES.flatMap((side) => ['width', 'style', 'color'].map((part) => `border-${side}-${part}`)),
  'border-top-left-radius', 'border-top-right-radius', 'border-bottom-left-radius', 'border-bottom-right-radius',
  'flex-direction', 'flex-wrap', 'flex-grow', 'flex-shrink', 'flex-basis', 'align-items', 'align-self', 'justify-content', 'row-gap', 'column-gap',
  'grid-template-columns', 'grid-template-rows', 'grid-column', 'grid-row', 'list-style-type',
  'color', 'background-color', 'box-shadow', 'outline-style', 'outline-width', 'outline-color',
  'font-family', 'font-size', 'font-weight', 'font-style', 'line-height', 'letter-spacing', 'text-align', 'text-transform',
  'text-decoration-line', 'text-decoration-style', 'text-decoration-color', 'text-overflow', 'white-space', 'word-break', 'overflow-wrap', 'vertical-align',
  ...SVG_PAINT,
]
// A PNG is drawn at twice its size, to stay sharp once pasted in a document or a ticket
const PNG_RATIO = 2

// The pane is copied with the transform that frames every node, whatever the user zoomed on
export async function exportDiagram(canvas: HTMLElement, nodes: GraphNode[], format: ImageFormat, theme: ExportTheme, fileName: string): Promise<void> {
  const pane = canvas.querySelector<HTMLElement>('.vue-flow__transformationpane')
  if (!pane || nodes.length === 0) return

  const bounds = boundsOf(nodes)
  const width = Math.ceil(bounds.width + PADDING * 2)
  const height = Math.ceil(bounds.height + PADDING * 2)
  const { x, y, zoom } = framing(bounds, width, height, PADDING, 1)
  const options = {
    width,
    height,
    style: { width: `${width}px`, height: `${height}px`, transform: `translate(${x}px, ${y}px) scale(${zoom})` },
    includeStyleProperties: DRAWN_PROPERTIES,
    // Connection handles are editing aids, not part of the drawing
    filter: (element: Node) => !(element instanceof HTMLElement && element.classList.contains('vue-flow__handle')),
  }

  const url = await withTheme(canvas, theme, () => {
    const background = getComputedStyle(canvas).backgroundColor
    return withInlinedSvgPaint(pane, () =>
      format === 'png'
        ? toPng(pane, { ...options, backgroundColor: background, pixelRatio: PNG_RATIO })
        : toSvg(pane, options).then((svg) => withBackground(svg, background)),
    )
  })
  const link = document.createElement('a')
  link.href = url
  link.download = `${fileName}.${format}`
  link.click()
}

export function fileNameOf(title: string): string {
  return title.trim().replace(/[\\/:*?"<>|]+/g, '-').replace(/\s+/g, ' ') || 'diagram'
}

// html-to-image copies the computed style of the page: the theme is set on the canvas for the time of the export
async function withTheme<T>(canvas: HTMLElement, theme: ExportTheme, run: () => Promise<T>): Promise<T> {
  const original = canvas.getAttribute('style')
  for (const [property, value] of Object.entries(themeVariables(theme))) canvas.style.setProperty(property, value)

  try {
    return await run()
  } finally {
    if (original === null) canvas.removeAttribute('style')
    else canvas.setAttribute('style', original)
  }
}

// html-to-image clones an <svg> whole, without the computed style of its children: their paint is inlined for the time of the export
async function withInlinedSvgPaint<T>(root: HTMLElement, run: () => Promise<T>): Promise<T> {
  const elements = [...root.querySelectorAll<SVGElement>('svg *')]
  const originals = elements.map((element) => element.getAttribute('style'))
  for (const element of elements) {
    const computed = getComputedStyle(element)
    for (const property of SVG_PAINT) element.style.setProperty(property, computed.getPropertyValue(property))
  }

  try {
    return await run()
  } finally {
    elements.forEach((element, index) => {
      const original = originals[index]
      if (original === null) element.removeAttribute('style')
      else element.setAttribute('style', original)
    })
  }
}

// The background of the copied pane moves with its transform: the SVG gets its own, under the whole picture
function withBackground(url: string, color: string): string {
  const prefix = url.slice(0, url.indexOf(',') + 1)
  const svg = decodeURIComponent(url.slice(prefix.length))
  return prefix + encodeURIComponent(svg.replace(/^<svg[^>]*>/, (open) => `${open}<rect width="100%" height="100%" fill="${color}"/>`))
}
