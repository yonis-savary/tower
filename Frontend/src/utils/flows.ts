import type { InjectionKey, Ref } from 'vue'
import type { Edge, Node } from '@vue-flow/core'
import { client } from '../client/client.gen'

export type PinType = 'exec' | 'text' | 'boolean' | 'number' | 'json' | 'secret' | 'variable'
export type NodeCategory = 'trigger' | 'control' | 'value' | 'action' | 'tower'

export type PinDescriptor = { name: string; type: PinType; default: unknown; connectable: boolean; options: string[] | null; multiline: boolean; inline: boolean }
// `title` and `description` name a kind built from data, such as an MCP tool, which has no label of its own
export type NodeDescriptor = {
  type: string
  category: NodeCategory
  title: string | null
  description: string | null
  inputs: PinDescriptor[]
  outputs: PinDescriptor[]
}

export type StoredNode = { id: string; type: string; position: { x: number; y: number }; inputs: Record<string, unknown>; comment?: string; debug?: boolean }
export type StoredEdge = { source: string; source_pin: string; target: string; target_pin: string }
export type VariableType = 'text' | 'number' | 'boolean' | 'json'
// A value set when the flow is configured, read by the Variable block and written {var.name} in an inline value
export type FlowVariable = { name: string; type: VariableType; value: unknown }
export type StoredGraph = { nodes: StoredNode[]; edges: StoredEdge[]; variables?: FlowVariable[] }

export type FlowRunStatus = 'succeeded' | 'failed'
export type FlowSummary = {
  id: number
  name: string
  listen: string[]
  enabled: boolean
  private: boolean
  user: number
  updated_at: string
  last_run: { id: number; status: FlowRunStatus; created_at: string } | null
}
export type FlowDetail = FlowSummary & { graph: string }
export type FlowRunStep = { node: string; type: string; next: string | null; message: string | null; error: string | null; duration_ms?: number; debug?: string | null }
export type FlowRun = {
  id: number
  history: number | null
  event: string
  manual: boolean
  status: FlowRunStatus
  steps: FlowRunStep[]
  duration_ms: number
  created_at: string
}

// TODO(poc/automation-graph): the generated flow types are looser than these (the catalog is described by a raw example,
// its nulls come as unknown); these routes move to sdk.gen.ts once FlowController describes them by resources
type Refusal = { error?: string }
type Refusals = { default: Refusal }
type FlowInput = { name: string; graph: string; enabled: boolean; private: boolean }

export const listFlows = () => client.get<{ 200: FlowSummary[] }, Refusals>({ url: '/api/flows' })
export const getFlowCatalog = () => client.get<{ 200: NodeDescriptor[] }, Refusals>({ url: '/api/flows/catalog' })
export const getFlow = (id: number) => client.get<{ 200: FlowDetail }, Refusals>({ url: `/api/flows/${id}` })
export const createFlow = (body: FlowInput) =>
  client.post<{ 201: FlowDetail }, Refusals>({ url: '/api/flows', body, headers: { 'Content-Type': 'application/json' } })
export const updateFlow = (id: number, body: FlowInput) =>
  client.put<{ 200: FlowDetail }, Refusals>({ url: `/api/flows/${id}`, body, headers: { 'Content-Type': 'application/json' } })
export const deleteFlow = (id: number) => client.delete<{ 204: void }, Refusals>({ url: `/api/flows/${id}` })
export const listFlowRuns = (id: number) => client.get<{ 200: FlowRun[] }, Refusals>({ url: `/api/flows/${id}/runs` })
export const runFlow = (id: number, body: { type: string; payload: Record<string, unknown>; node: string | null }) =>
  client.post<{ 201: FlowRun }, Refusals>({ url: `/api/flows/${id}/runs`, body, headers: { 'Content-Type': 'application/json' } })

export type FlowSecret = { id: number; name: string; flow: number | null; user: number; author: string | null; updated_at: string }

// A secret belongs to a workspace, shared by its flows, or to one flow
export type SecretOwner = { workspace: number } | { flow: number }

const secretsUrl = (owner: SecretOwner) => ('flow' in owner ? `/api/flows/${owner.flow}/secrets` : `/api/workspaces/${owner.workspace}/secrets`)

export const listSecrets = (owner: SecretOwner) => client.get<{ 200: FlowSecret[] }, Refusals>({ url: secretsUrl(owner) })
export const createSecret = (owner: SecretOwner, body: { name: string; value: string }) =>
  client.post<{ 201: FlowSecret }, Refusals>({ url: secretsUrl(owner), body, headers: { 'Content-Type': 'application/json' } })
export const updateSecret = (id: number, body: { name: string; value?: string }) =>
  client.put<{ 200: FlowSecret }, Refusals>({ url: `/api/flow-secrets/${id}`, body, headers: { 'Content-Type': 'application/json' } })
export const deleteSecret = (id: number) => client.delete<{ 204: void }, Refusals>({ url: `/api/flow-secrets/${id}` })

export const WEBHOOK_TRIGGER = 'webhook.received'
export const EVENT_TRIGGER = 'event.received'

export const flowHookUrl = (key: string) => `${window.location.origin}/api/flow-hooks/${key}`

const NODE_ICONS: Record<string, string> = {
  'event.received': 'pi pi-bolt',
  'schedule.tick': 'pi pi-clock',
  'schedule.daily': 'pi pi-calendar',
  'webhook.received': 'pi pi-globe',
  'flow.branch': 'pi pi-directions',
  'value.field': 'pi pi-search',
  'value.compare': 'pi pi-equals',
  'value.logic': 'pi pi-filter',
  'value.not': 'pi pi-ban',
  'value.text': 'pi pi-pencil',
  'value.debug': 'pi pi-eye',
  'value.object': 'pi pi-box',
  'value.string': 'pi pi-align-left',
  'value.math': 'pi pi-calculator',
  'value.date': 'pi pi-calendar-clock',
  'value.select': 'pi pi-arrow-right-arrow-left',
  'value.variable': 'pi pi-sliders-h',
  'action.emit': 'pi pi-send',
  'action.notify': 'pi pi-bell',
  'action.script': 'pi pi-code',
  'action.http': 'pi pi-external-link',
}

export const TOWER_NODE_PREFIX = 'tower.'

export const nodeIconOf = (kind: string) => NODE_ICONS[kind] ?? (kind.startsWith(TOWER_NODE_PREFIX) ? 'pi pi-server' : 'pi pi-circle')

export const CATEGORIES: NodeCategory[] = ['trigger', 'control', 'value', 'action', 'tower']

export const STARTER_GRAPH: StoredGraph = {
  nodes: [{ id: 'start', type: 'event.received', position: { x: 0, y: 0 }, inputs: { pattern: '*' } }],
  edges: [],
}

export type EditorNodeData = {
  kind: string
  inputs: Record<string, unknown>
  comment: string
  debug: boolean
  status: 'ran' | 'failed' | null
  message: string | null
  debugLine: string | null
}
export type EditorNode = Node<EditorNodeData>

export const MAX_COMMENT_LENGTH = 2000

export const EDITOR_NODE_TYPE = 'tower'
export const EDITOR_EDGE_TYPE = 'tower'

export const FLOW_CATALOG: InjectionKey<Ref<NodeDescriptor[]>> = Symbol('flow-catalog')

export const FLOW_SECRETS: InjectionKey<Ref<FlowSecret[]>> = Symbol('flow-secrets')

export const FLOW_VARIABLES: InjectionKey<Ref<FlowVariable[]>> = Symbol('flow-variables')

export const VARIABLE_TYPES: VariableType[] = ['text', 'number', 'boolean', 'json']

// As the server checks it: the name is written in {var.name}, so it holds no dot
export const VARIABLE_NAME = /^[A-Za-z_][A-Za-z0-9_]{0,63}$/

export const MAX_VARIABLES = 50

export function variableDefault(type: VariableType): unknown {
  return { text: '', number: 0, boolean: false, json: null }[type]
}

// The variables of an export code, to fill before the import: null when the code does not read as one
export function variablesOfCode(code: string): FlowVariable[] | null {
  const document = decodedCode(code)
  const variables = document?.graph?.variables
  return Array.isArray(variables) ? variables : null
}

// The same code, with the values of its variables replaced
export function withVariableValues(code: string, values: Record<string, unknown>): string {
  const document = decodedCode(code)
  if (!document?.graph || !Array.isArray(document.graph.variables)) return code

  document.graph.variables = document.graph.variables.map((variable) => (variable.name in values ? { ...variable, value: values[variable.name] } : variable))
  const bytes = new TextEncoder().encode(JSON.stringify(document))
  return btoa(Array.from(bytes, (byte) => String.fromCharCode(byte)).join(''))
}

function decodedCode(code: string): { graph?: StoredGraph } | null {
  try {
    const binary = atob(code.replace(/\s/g, ''))
    return JSON.parse(new TextDecoder().decode(Uint8Array.from(binary, (character) => character.charCodeAt(0))))
  } catch {
    return null
  }
}

export function toEditor(graph: StoredGraph): { nodes: EditorNode[]; edges: Edge[] } {
  return {
    nodes: graph.nodes.map((node) => ({
      id: node.id,
      type: EDITOR_NODE_TYPE,
      position: { ...node.position },
      data: { kind: node.type, inputs: { ...node.inputs }, comment: node.comment ?? '', debug: node.debug ?? false, status: null, message: null, debugLine: null },
    })),
    edges: graph.edges.map((edge) => editorEdge(edge.source, edge.source_pin, edge.target, edge.target_pin)),
  }
}

export function toStored(nodes: EditorNode[], edges: Edge[], variables: FlowVariable[] = []): StoredGraph {
  return {
    nodes: nodes.map((node) => ({
      id: node.id,
      type: node.data!.kind,
      position: { x: Math.round(node.position.x), y: Math.round(node.position.y) },
      inputs: node.data!.inputs,
      ...(node.data!.comment.trim() ? { comment: node.data!.comment } : {}),
      ...(node.data!.debug ? { debug: true } : {}),
    })),
    edges: edges.map((edge) => ({ source: edge.source, source_pin: edge.sourceHandle!, target: edge.target, target_pin: edge.targetHandle! })),
    ...(variables.length > 0 ? { variables } : {}),
  }
}

export function editorEdge(source: string, sourcePin: string, target: string, targetPin: string): Edge {
  return { id: `${source}.${sourcePin}>${target}.${targetPin}`, source, sourceHandle: sourcePin, target, targetHandle: targetPin }
}

export function pinOf(catalog: NodeDescriptor[], kind: string, side: 'inputs' | 'outputs', name: string | null | undefined): PinDescriptor | undefined {
  return catalog.find((descriptor) => descriptor.type === kind)?.[side].find((pin) => pin.name === name)
}

// Copied nodes travel as text, so that they can be pasted in another flow or another tab
const CLIPBOARD_MARK = 'tower_flow_nodes'

export function copiedNodes(nodes: EditorNode[], edges: Edge[], ids: Set<string>): string {
  const inner = edges.filter((edge) => ids.has(edge.source) && ids.has(edge.target))
  return JSON.stringify({ [CLIPBOARD_MARK]: 1, ...toStored(nodes.filter(({ id }) => ids.has(id)), inner) })
}

export function pastedNodes(text: string, existing: EditorNode[], offset: number): { nodes: EditorNode[]; edges: Edge[] } | null {
  let copied: Partial<StoredGraph> & { [CLIPBOARD_MARK]?: number }
  try {
    copied = JSON.parse(text)
  } catch {
    return null
  }
  if (copied?.[CLIPBOARD_MARK] !== 1 || !Array.isArray(copied.nodes) || !Array.isArray(copied.edges)) return null

  const taken: { id: string }[] = [...existing]
  const ids = new Map<string, string>()
  const nodes = copied.nodes.map((node) => {
    const id = newNodeId(taken)
    ids.set(node.id, id)
    taken.push({ id })
    return { ...node, id, position: { x: node.position.x + offset, y: node.position.y + offset } }
  })
  const edges = copied.edges
    .filter((edge) => ids.has(edge.source) && ids.has(edge.target))
    .map((edge) => ({ ...edge, source: ids.get(edge.source)!, target: ids.get(edge.target)! }))

  return toEditor({ nodes, edges })
}

export function newNodeId(nodes: { id: string }[]): string {
  const taken = new Set(nodes.map(({ id }) => id))
  let index = nodes.length + 1
  while (taken.has(`n${index}`)) index++
  return `n${index}`
}
