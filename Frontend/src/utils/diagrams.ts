import dagre from '@dagrejs/dagre'
import type { Edge, GraphNode, Node, Rect, ViewportTransform } from '@vue-flow/core'

export type DiagramSection = 'flowchart' | 'states' | 'classes'
export type DiagramNodeType = 'step' | 'decision' | 'result' | 'state' | 'initial' | 'final' | 'class' | 'interface' | 'enum'
export type DiagramEdgeType = 'arrow' | 'association' | 'composition' | 'aggregation' | 'inheritance' | 'realization' | 'dependency'
export type Visibility = 'public' | 'protected' | 'private' | 'package'

export type DiagramAttribute = { name: string; type?: string; visibility?: Visibility; static?: boolean }
export type DiagramMethod = { name: string; parameters?: string; returns?: string; visibility?: Visibility; static?: boolean; abstract?: boolean }

export type StoredNode = {
  id: string
  type: DiagramNodeType
  label?: string
  description?: string
  expected?: string
  actual?: string
  challenge?: boolean
  abstract?: boolean
  attributes?: DiagramAttribute[]
  methods?: DiagramMethod[]
  values?: string[]
}
export type StoredEdge = { from: string; to: string; type?: DiagramEdgeType; label?: string; from_cardinality?: string; to_cardinality?: string }
export type Position = { x: number; y: number }
export type DiagramDocument = { nodes: StoredNode[]; edges: StoredEdge[]; layout: Record<string, Position> }

export type DiagramNodeData = Omit<StoredNode, 'id'>
export type DiagramEdgeData = Omit<StoredEdge, 'from' | 'to'> & { type: DiagramEdgeType }
export type EditorNode = Node<DiagramNodeData>
export type EditorEdge = Edge<DiagramEdgeData>

export const EDITOR_NODE_TYPE = 'diagram'
export const EDITOR_EDGE_TYPE = 'diagram'

export const SECTIONS: { section: DiagramSection; icon: string; types: DiagramNodeType[] }[] = [
  { section: 'flowchart', icon: 'pi pi-sitemap', types: ['step', 'decision', 'result'] },
  { section: 'states', icon: 'pi pi-sync', types: ['state', 'initial', 'final'] },
  { section: 'classes', icon: 'pi pi-box', types: ['class', 'interface', 'enum'] },
]

export const NODE_ICONS: Record<DiagramNodeType, string> = {
  step: 'pi pi-stop',
  decision: 'pi pi-question',
  result: 'pi pi-verified',
  state: 'pi pi-circle',
  initial: 'pi pi-circle-fill',
  final: 'pi pi-bullseye',
  class: 'pi pi-box',
  interface: 'pi pi-clone',
  enum: 'pi pi-list',
}

export const EDGE_TYPES: DiagramEdgeType[] = ['arrow', 'association', 'composition', 'aggregation', 'inheritance', 'realization', 'dependency']
export const CARDINAL_EDGES: DiagramEdgeType[] = ['association', 'composition', 'aggregation']

// Must match DiagramFormat on the server, which refuses the label of a step left empty
export const LABEL_OPTIONAL: DiagramNodeType[] = ['initial', 'final', 'result']
export const MAX_LABEL_LENGTH = 200
export const MAX_DESCRIPTION_LENGTH = 2000

export type ResultStatus = 'matches' | 'diverges' | 'challenge'

const comparable = (text: string | undefined) => (text ?? '').trim().replace(/\s+/g, ' ').toLowerCase()

// An actual result left empty is the expected one: only a divergence is written down
export function resultStatus({ expected, actual, challenge }: DiagramNodeData): ResultStatus {
  if (challenge) return 'challenge'
  return comparable(actual) === '' || comparable(actual) === comparable(expected) ? 'matches' : 'diverges'
}

export const sectionOf = (type: DiagramNodeType): DiagramSection => SECTIONS.find(({ types }) => types.includes(type))!.section

// Two classes are related, anything else follows a flow
export function defaultEdgeType(source: DiagramNodeType | undefined, target: DiagramNodeType | undefined): DiagramEdgeType {
  return source && target && sectionOf(source) === 'classes' && sectionOf(target) === 'classes' ? 'association' : 'arrow'
}

let edgeSequence = 0
const edgeId = () => `e${++edgeSequence}`

export function toEditor(document: DiagramDocument): { nodes: EditorNode[]; edges: EditorEdge[]; unplaced: Set<string> } {
  const unplaced = new Set<string>()
  const nodes = document.nodes.map(({ id, ...data }) => {
    const position = document.layout[id]
    if (!position) unplaced.add(id)
    return { id, type: EDITOR_NODE_TYPE, position: position ? { ...position } : { x: 0, y: 0 }, data: structuredClone(data) }
  })
  const edges = document.edges.map(({ from, to, ...data }) => editorEdge(from, to, { ...data, type: data.type ?? 'arrow' }))
  return { nodes, edges, unplaced }
}

export function editorEdge(source: string, target: string, data: DiagramEdgeData): EditorEdge {
  return { id: edgeId(), type: EDITOR_EDGE_TYPE, source, target, data }
}

// Empty fields are left out: the stored document stays what an agent would write
export function toStored(nodes: EditorNode[], edges: EditorEdge[]): DiagramDocument {
  return {
    nodes: nodes.map(({ id, data }) => compact({ id, ...data! }) as StoredNode),
    edges: edges.map(({ source, target, data }) => compact({ from: source, to: target, ...data! }) as StoredEdge),
    layout: Object.fromEntries(nodes.map(({ id, position }) => [id, { x: Math.round(position.x), y: Math.round(position.y) }])),
  }
}

function compact(values: Record<string, unknown>): Record<string, unknown> {
  return Object.fromEntries(
    Object.entries(values)
      .map(([key, value]) => [key, Array.isArray(value) ? value.map((item) => (typeof item === 'object' && item ? compact(item) : item)) : value])
      .filter(([, value]) => value !== undefined && value !== '' && value !== false && !(Array.isArray(value) && value.length === 0)),
  )
}

export function newNodeId(nodes: { id: string }[]): string {
  const taken = new Set(nodes.map(({ id }) => id))
  let index = nodes.length + 1
  while (taken.has(`n${index}`)) index++
  return `n${index}`
}

// getRectOfNodes and fitView of Vue Flow 1.48 answer bounds shifted from where the nodes are drawn
export function boundsOf(nodes: GraphNode[]): Rect {
  const left = Math.min(...nodes.map(({ computedPosition }) => computedPosition.x))
  const top = Math.min(...nodes.map(({ computedPosition }) => computedPosition.y))
  const right = Math.max(...nodes.map(({ computedPosition, dimensions }) => computedPosition.x + dimensions.width))
  const bottom = Math.max(...nodes.map(({ computedPosition, dimensions }) => computedPosition.y + dimensions.height))
  return { x: left, y: top, width: right - left, height: bottom - top }
}

export function framing(bounds: Rect, width: number, height: number, padding: number, maxZoom: number): ViewportTransform {
  const zoom = Math.min((width - padding * 2) / bounds.width, (height - padding * 2) / bounds.height, maxZoom)
  return { x: (width - bounds.width * zoom) / 2 - bounds.x * zoom, y: (height - bounds.height * zoom) / 2 - bounds.y * zoom, zoom }
}

const LAYOUT_GAP = 80
// Width of a 0.75rem edge label, estimated before it is drawn
const LABEL_CHARACTER_WIDTH = 7
const LABEL_PADDING = 16

// A link's label sits just above the node it leads to: that node is laid out at least as wide as the label
function widthWithIncomingLabels(id: string, width: number, edges: EditorEdge[]): number {
  const labels = edges.filter(({ target, data }) => target === id && data?.label).map(({ data }) => data!.label!.length * LABEL_CHARACTER_WIDTH + LABEL_PADDING)
  return Math.max(width, ...labels)
}

export function layoutNodes(nodes: EditorNode[], edges: EditorEdge[], ids: Set<string>, sizeOf: (id: string) => { width: number; height: number }): Map<string, Position> {
  const graph = new dagre.graphlib.Graph()
  graph.setGraph({ rankdir: 'TB', nodesep: 40, ranksep: 110, marginx: 0, marginy: 0 })
  graph.setDefaultEdgeLabel(() => ({}))
  // dagre lays out siblings in the reverse of their insertion order: inserted backwards, they read in the document's order
  for (const id of [...ids].reverse()) {
    const { width, height } = sizeOf(id)
    graph.setNode(id, { width: widthWithIncomingLabels(id, width, edges), height })
  }
  for (const edge of [...edges].reverse()) {
    if (!ids.has(edge.source) || !ids.has(edge.target)) continue
    // A parent or an interface is drawn above what extends or implements it, as UML reads
    if (edge.data?.type === 'inheritance' || edge.data?.type === 'realization') graph.setEdge(edge.target, edge.source)
    else graph.setEdge(edge.source, edge.target)
  }
  dagre.layout(graph)

  const kept = nodes.filter(({ id }) => !ids.has(id))
  const left = kept.length === 0 ? 0 : Math.max(...kept.map(({ id, position }) => position.x + sizeOf(id).width)) + LAYOUT_GAP
  const top = kept.length === 0 ? 0 : Math.min(...kept.map(({ position }) => position.y))

  const positions = new Map<string, Position>()
  for (const id of ids) {
    const { x, y } = graph.node(id)
    const { width, height } = sizeOf(id)
    positions.set(id, { x: Math.round(left + x - width / 2), y: Math.round(top + y - height / 2) })
  }
  return positions
}

// Members are edited as lines of UML notation: `- name: type`, `+ static send(to: Email): void`
const VISIBILITY_SIGNS: Record<Visibility, string> = { public: '+', protected: '#', private: '-', package: '~' }
const SIGN_VISIBILITIES = Object.fromEntries(Object.entries(VISIBILITY_SIGNS).map(([visibility, sign]) => [sign, visibility])) as Record<string, Visibility>

export const visibilitySign = (visibility: Visibility | undefined) => (visibility ? VISIBILITY_SIGNS[visibility] : '')

export function attributeLine(attribute: DiagramAttribute): string {
  return [visibilitySign(attribute.visibility), attribute.static ? 'static ' : '', attribute.name, attribute.type ? `: ${attribute.type}` : ''].join('')
}

export function methodLine(method: DiagramMethod): string {
  return [
    visibilitySign(method.visibility),
    method.static ? 'static ' : '',
    method.abstract ? 'abstract ' : '',
    `${method.name}(${method.parameters ?? ''})`,
    method.returns ? `: ${method.returns}` : '',
  ].join('')
}

type Modifiers = { visibility?: Visibility; static?: boolean; abstract?: boolean; rest: string }

function modifiersOf(line: string): Modifiers {
  let rest = line.trim()
  const modifiers: Modifiers = { rest }
  const sign = SIGN_VISIBILITIES[rest[0] ?? '']
  if (sign) {
    modifiers.visibility = sign
    rest = rest.slice(1).trim()
  }
  for (let word = /^(static|abstract)\s+/.exec(rest); word; word = /^(static|abstract)\s+/.exec(rest)) {
    modifiers[word[1] as 'static' | 'abstract'] = true
    rest = rest.slice(word[0].length)
  }
  modifiers.rest = rest
  return modifiers
}

export function parseAttributes(text: string): DiagramAttribute[] {
  return text.split('\n').filter((line) => line.trim()).map((line) => {
    const { visibility, static: isStatic, rest } = modifiersOf(line)
    const colon = rest.indexOf(':')
    const name = (colon < 0 ? rest : rest.slice(0, colon)).trim()
    const type = colon < 0 ? '' : rest.slice(colon + 1).trim()
    return { name: name || rest, ...(type ? { type } : {}), ...(visibility ? { visibility } : {}), ...(isStatic ? { static: true } : {}) }
  })
}

export function parseMethods(text: string): DiagramMethod[] {
  return text.split('\n').filter((line) => line.trim()).map((line) => {
    const { visibility, static: isStatic, abstract, rest } = modifiersOf(line)
    // name(parameters): returns, the parameters running to the last closing parenthesis
    const match = /^([^(]*)\((.*)\)\s*(?::\s*(.*))?$/.exec(rest)
    const name = (match?.[1] ?? rest).trim()
    const parameters = match?.[2]?.trim() ?? ''
    const returns = match?.[3]?.trim() ?? ''
    return {
      name,
      ...(parameters ? { parameters } : {}),
      ...(returns ? { returns } : {}),
      ...(visibility ? { visibility } : {}),
      ...(isStatic ? { static: true } : {}),
      ...(abstract ? { abstract: true } : {}),
    }
  })
}
