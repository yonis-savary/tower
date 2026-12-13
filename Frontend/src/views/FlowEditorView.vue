<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, provide, ref, watch, type Ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink, useRoute } from 'vue-router'
import { VueFlow, useVueFlow, type Connection, type Edge } from '@vue-flow/core'
import { Background } from '@vue-flow/background'
import { Controls } from '@vue-flow/controls'
import '@vue-flow/core/dist/style.css'
import '@vue-flow/core/dist/theme-default.css'
import '@vue-flow/controls/dist/style.css'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Select from 'primevue/select'
import Textarea from 'primevue/textarea'
import Tag from 'primevue/tag'
import ToggleSwitch from 'primevue/toggleswitch'
import { useToast } from 'primevue/usetoast'
import { clearFlowRuns, deleteFlowRun } from '../client'
import { useAuthStore } from '../stores/auth'
import { useWorkspaceStore } from '../stores/workspace'
import EventFields from '../components/EventFields.vue'
import AppIcon from '../components/AppIcon.vue'
import FlowEdgeLine from '../components/FlowEdgeLine.vue'
import FlowSecretsPanel from '../components/FlowSecretsPanel.vue'
import FlowVariablesPanel from '../components/FlowVariablesPanel.vue'
import FlowEventCatalogPanel from '../components/FlowEventCatalogPanel.vue'
import FlowNodeCard from '../components/FlowNodeCard.vue'
import CollapsibleSection from '../components/CollapsibleSection.vue'
import PageMenuPortal from '../components/PageMenuPortal.vue'
import { useMediaQuery } from '../utils/mediaQuery'
import { storedChoice } from '../utils/storedChoice'
import { isTyping } from '../utils/globalShortcuts'
import {
  CATEGORIES,
  EDITOR_EDGE_TYPE,
  EDITOR_NODE_TYPE,
  EVENT_TRIGGER,
  FLOW_CATALOG,
  FLOW_SECRETS,
  FLOW_VARIABLES,
  copiedNodes,
  editorEdge,
  getFlow,
  getFlowCatalog,
  listFlowRuns,
  listSecrets,
  newNodeId,
  nodeIconOf,
  pastedNodes,
  pinOf,
  runFlow,
  toEditor,
  toStored,
  updateFlow,
  type EditorNode,
  type FlowDetail,
  type FlowRun,
  type FlowSecret,
  type FlowVariable,
  type NodeCategory,
  type NodeDescriptor,
  type StoredGraph,
} from '../utils/flows'

const { t, te, d } = useI18n()
const route = useRoute()
const toast = useToast()
const auth = useAuthStore()
const workspace = useWorkspaceStore()
const { screenToFlowCoordinate, fitView, updateNodeData, getSelectedNodes, addSelectedNodes, removeSelectedNodes, findNode } = useVueFlow()

const flowId = computed(() => Number(route.params.id))
const flow = ref<FlowDetail | null>(null)
const catalog = ref<NodeDescriptor[]>([])
provide(FLOW_CATALOG, catalog)

const workspaceSecrets = ref<FlowSecret[]>([])
const ownSecrets = ref<FlowSecret[]>([])
const phone = useMediaQuery('(max-width: 48rem)')

const SECTIONS = ['runs', 'variables', 'secrets', 'catalog'] as const
const openCategory = storedChoice('tower.flow-editor.category', CATEGORIES, 'trigger')
const CATEGORY_ICONS: Record<NodeCategory, string> = {
  trigger: 'pi pi-bolt',
  control: 'pi pi-directions',
  value: 'pi pi-calculator',
  action: 'pi pi-send',
  tower: 'pi pi-server',
}
const openSection = storedChoice('tower.flow-editor.section', SECTIONS, 'runs')
const toggleSection = (section: (typeof SECTIONS)[number]) => (openSection.value = openSection.value === section ? null : section)
provide(FLOW_SECRETS, computed(() => [...ownSecrets.value, ...workspaceSecrets.value]))

// Typed as is: unwrapping the deep types of Vue Flow exceeds what TypeScript instantiates
const nodes = ref([]) as Ref<EditorNode[]>
const edges = ref([]) as Ref<Edge[]>
const variables = ref<FlowVariable[]>([])
provide(FLOW_VARIABLES, variables)
const name = ref('')
const enabled = ref(true)
const isPrivate = ref(false)
const isAuthor = computed(() => flow.value !== null && flow.value.user === auth.user?.id)
const loadError = ref<string | null>(null)
const saveError = ref<string | null>(null)
const saving = ref(false)

// What the server holds: the graph differs from it once a node, an edge, a value or the name changes
const saved = ref('')
const snapshot = () => JSON.stringify({ name: name.value.trim(), enabled: enabled.value, private: isPrivate.value, graph: toStored(nodes.value, edges.value, variables.value) })
const dirty = computed(() => flow.value !== null && snapshot() !== saved.value)

const runs = ref<FlowRun[]>([])
const shownRun = ref<FlowRun | null>(null)
const runsError = ref<string | null>(null)

const testVisible = ref(false)
const testNode = ref<string | null>(null)
const testType = ref('')
const testPayload = ref('{}')
const testError = ref<string | null>(null)
const testing = ref(false)

const triggers = computed(() =>
  nodes.value
    .filter((node) => catalog.value.find(({ type }) => type === node.data!.kind)?.category === 'trigger')
    .map((node) => ({ value: node.id, kind: node.data!.kind, label: `${kindLabel(node.data!.kind)} · ${node.id}` })),
)
const testsEvent = computed(() => triggers.value.find(({ value }) => value === testNode.value)?.kind === EVENT_TRIGGER)

const palette = computed(() =>
  CATEGORIES.map((category) => ({ category, types: catalog.value.filter((descriptor) => descriptor.category === category) })),
)

async function load(workspaceId: number) {
  loadError.value = null
  const [found, kinds, shared, own] = await Promise.all([getFlow(flowId.value), getFlowCatalog(), listSecrets({ workspace: workspaceId }), listSecrets({ flow: flowId.value })])
  if (!found.data || !kinds.data) {
    loadError.value = t('flows.loadError')
    return
  }

  catalog.value = kinds.data
  workspaceSecrets.value = shared.data ?? []
  ownSecrets.value = own.data ?? []
  flow.value = found.data
  name.value = found.data.name
  enabled.value = found.data.enabled
  isPrivate.value = found.data.private
  const stored = JSON.parse(found.data.graph) as StoredGraph
  variables.value = stored.variables ?? []
  const graph = toEditor(stored)
  nodes.value = graph.nodes
  edges.value = graph.edges.map(styled)
  saved.value = snapshot()
  setTimeout(() => fitView({ padding: 0.2, maxZoom: 1 }))
  void loadRuns()
}

async function loadRuns() {
  const { data } = await listFlowRuns(flowId.value)
  if (data) runs.value = data
}

async function deleteRun(run: FlowRun) {
  runsError.value = null
  const { error } = await deleteFlowRun({ path: { flow: flowId.value, run: run.id } })
  if (error) {
    runsError.value = error.error ?? t('flows.runs.deleteError')
    return
  }

  if (shownRun.value?.id === run.id) show(null)
  runs.value = runs.value.filter(({ id }) => id !== run.id)
}

async function clearRuns() {
  if (!window.confirm(t('flows.runs.clearConfirm'))) return
  runsError.value = null
  const { error } = await clearFlowRuns({ path: { flow: flowId.value } })
  if (error) {
    runsError.value = error.error ?? t('flows.runs.deleteError')
    return
  }

  show(null)
  runs.value = []
}

// The current workspace is read once the page is already shown, after a reload
watch(() => [flowId.value, workspace.current?.id] as const, ([, workspaceId]) => { if (workspaceId) void load(workspaceId) }, { immediate: true })

function kindLabel(kind: string): string {
  const key = `flows.nodes.${kind.replaceAll('.', '_')}`
  return te(key) ? t(key) : (catalog.value.find(({ type }) => type === kind)?.title ?? kind)
}

function addNode(descriptor: NodeDescriptor) {
  const center = screenToFlowCoordinate({ x: window.innerWidth / 2, y: window.innerHeight / 2 })
  nodes.value = [
    ...nodes.value,
    {
      id: newNodeId(nodes.value),
      type: EDITOR_NODE_TYPE,
      position: { x: center.x - 100 + Math.random() * 40, y: center.y - 40 + Math.random() * 40 },
      data: { kind: descriptor.type, inputs: {}, comment: '', debug: false, status: null, message: null, debugLine: null },
    },
  ]
}

// Each paste of the same copy lands a step further, so that the copies do not cover each other
const PASTE_STEP = 40
let pastes = 0

const selectedIds = () => new Set(getSelectedNodes.value.map(({ id }) => id))

// Text selected in the page, or a field being typed in, keeps the browser's own copy and paste
function leavesClipboardToPage(event: ClipboardEvent): boolean {
  return isTyping(event.target) || isTyping(document.activeElement) || (window.getSelection()?.toString() ?? '') !== ''
}

function onCopy(event: ClipboardEvent, cut = false) {
  const ids = selectedIds()
  if (ids.size === 0 || leavesClipboardToPage(event)) return

  event.preventDefault()
  event.clipboardData?.setData('text/plain', copiedNodes(nodes.value, edges.value, ids))
  pastes = 0
  if (!cut) return

  nodes.value = nodes.value.filter(({ id }) => !ids.has(id))
  edges.value = edges.value.filter((edge) => !ids.has(edge.source) && !ids.has(edge.target))
}

async function onPaste(event: ClipboardEvent) {
  if (leavesClipboardToPage(event)) return
  const pasted = pastedNodes(event.clipboardData?.getData('text/plain') ?? '', nodes.value, PASTE_STEP * ++pastes)
  if (!pasted) return

  event.preventDefault()
  nodes.value = [...nodes.value, ...pasted.nodes]
  edges.value = [...edges.value, ...pasted.edges.map(styled)]
  await nextTick()
  removeSelectedNodes(getSelectedNodes.value)
  addSelectedNodes(pasted.nodes.map(({ id }) => findNode(id)).filter((node) => node !== undefined))
}

const onCut = (event: ClipboardEvent) => onCopy(event, true)

// The gap of the dotted background: a node held with Ctrl lands on its dots
const GRID = 20
const snapping = ref(false)
const followCtrl = (event: KeyboardEvent) => (snapping.value = event.ctrlKey)
const stopSnapping = () => (snapping.value = false)

onMounted(() => {
  document.addEventListener('copy', onCopy)
  document.addEventListener('cut', onCut)
  document.addEventListener('paste', onPaste)
  window.addEventListener('keydown', followCtrl)
  window.addEventListener('keyup', followCtrl)
  window.addEventListener('blur', stopSnapping)
})
onBeforeUnmount(() => {
  document.removeEventListener('copy', onCopy)
  document.removeEventListener('cut', onCut)
  document.removeEventListener('paste', onPaste)
  window.removeEventListener('keydown', followCtrl)
  window.removeEventListener('keyup', followCtrl)
  window.removeEventListener('blur', stopSnapping)
})

function pinsOf(connection: Connection | Edge) {
  const source = nodes.value.find(({ id }) => id === connection.source)
  const target = nodes.value.find(({ id }) => id === connection.target)
  return {
    output: source && pinOf(catalog.value, source.data!.kind, 'outputs', connection.sourceHandle),
    input: target && pinOf(catalog.value, target.data!.kind, 'inputs', connection.targetHandle),
  }
}

// Exec pins join exec pins, data pins any data pin: the server converts the value
function isValidConnection(connection: Connection): boolean {
  if (connection.source === connection.target) return false
  const { output, input } = pinsOf(connection)
  return Boolean(output && input && input.connectable && (output.type === 'exec') === (input.type === 'exec'))
}

// A data input reads one value: a new edge replaces the one it had
function connect(connection: Connection) {
  const { input } = pinsOf(connection)
  const kept = input?.type === 'exec'
    ? edges.value
    : edges.value.filter((edge) => !(edge.target === connection.target && edge.targetHandle === connection.targetHandle))
  const edge = editorEdge(connection.source, connection.sourceHandle!, connection.target, connection.targetHandle!)
  edges.value = [...kept.filter(({ id }) => id !== edge.id), styled(edge)]
}

function styled(edge: Edge): Edge {
  const { output } = pinsOf(edge)
  return { ...edge, type: EDITOR_EDGE_TYPE, class: `flow-edge pin-${output?.type ?? 'json'}`, animated: output?.type === 'exec' }
}

async function save() {
  if (!flow.value) return
  saving.value = true
  saveError.value = null
  const { data, error } = await updateFlow(flow.value.id, {
    name: name.value.trim(),
    graph: JSON.stringify(toStored(nodes.value, edges.value, variables.value)),
    enabled: enabled.value,
    private: isPrivate.value,
  })
  saving.value = false
  if (!data) {
    saveError.value = error?.error ?? t('flows.saveError')
    return
  }

  flow.value = data
  // The server writes the key of each webhook trigger
  for (const node of (JSON.parse(data.graph) as StoredGraph).nodes) {
    if (nodes.value.some(({ id }) => id === node.id)) updateNodeData(node.id, { inputs: node.inputs })
  }
  saved.value = snapshot()
  toast.add({ severity: 'success', summary: t('flows.saved'), life: 2500 })
}

function openTest() {
  if (!triggers.value.some(({ value }) => value === testNode.value)) testNode.value = triggers.value[0]?.value ?? null
  testType.value = testType.value || flow.value?.listen.find((pattern) => !/[*?]/.test(pattern)) || ''
  testError.value = null
  testVisible.value = true
}

async function test() {
  if (!flow.value) return
  let payload: Record<string, unknown>
  try {
    payload = JSON.parse(testPayload.value || '{}')
  } catch {
    testError.value = t('flows.test.invalidPayload')
    return
  }

  if (dirty.value) await save()
  if (dirty.value) return

  testing.value = true
  const type = testsEvent.value ? testType.value.trim() : 'flow.test'
  const { data, error } = await runFlow(flow.value.id, { type, payload, node: testNode.value })
  testing.value = false
  if (!data) {
    testError.value = error?.error ?? t('flows.test.error')
    return
  }

  testVisible.value = false
  await loadRuns()
  show(data)
}

function show(run: FlowRun | null) {
  shownRun.value = run
  const steps = new Map((run?.steps ?? []).map((step) => [step.node, step]))
  for (const node of nodes.value) {
    const step = steps.get(node.id)
    updateNodeData(node.id, { status: step ? (step.error ? 'failed' : 'ran') : null, message: step?.error ?? step?.message ?? null, debugLine: step?.debug ?? null })
  }
}
</script>

<template>
  <div class="flow-editor">
    <header class="flow-editor-bar">
      <RouterLink :to="{ name: 'automation', query: { tab: 'flows' } }" class="flow-editor-back" :aria-label="t('flows.back')" :title="t('flows.back')">
        <i class="pi pi-arrow-left" aria-hidden="true" />
      </RouterLink>
      <InputText v-model="name" class="flow-editor-name" :aria-label="t('flows.nameLabel')" maxlength="100" />
      <label class="flow-editor-enabled">
        <ToggleSwitch v-model="enabled" />
        {{ enabled ? t('flows.enabled') : t('flows.paused') }}
      </label>
      <label class="flow-editor-enabled" :title="isAuthor ? t('flows.privateHint') : t('flows.privateAuthorOnly')">
        <ToggleSwitch v-model="isPrivate" :disabled="!isAuthor" />
        <i class="pi pi-lock" aria-hidden="true" />
        {{ t('flows.private') }}
      </label>
      <span v-if="flow" class="flow-editor-listen">
        <Tag v-for="pattern in flow.listen" :key="pattern" :value="pattern" severity="secondary" />
      </span>
      <span class="flow-editor-spacer" />
      <Button icon="pi pi-play" :label="t('flows.test.button')" severity="secondary" @click="openTest" />
      <Button icon="pi pi-save" :label="t('flows.save')" :loading="saving" :disabled="!dirty" @click="save" />
    </header>

    <Message v-if="loadError" severity="error" :closable="false">{{ loadError }}</Message>
    <Message v-if="saveError" severity="error" closable @close="saveError = null">{{ saveError }}</Message>

    <div v-if="flow" class="flow-editor-body">
      <aside class="flow-editor-palette" :aria-label="t('flows.palette')">
        <CollapsibleSection
          v-for="group in palette"
          :key="group.category"
          :title="t(`flows.categories.${group.category}`)"
          :icon="CATEGORY_ICONS[group.category]"
          :open="openCategory === group.category"
          :count="group.types.length"
          @toggle="openCategory = openCategory === group.category ? null : group.category"
        >
          <button
            v-for="descriptor in group.types"
            :key="descriptor.type"
            type="button"
            :class="['flow-palette-item', `category-${descriptor.category}`]"
            @click="addNode(descriptor)"
          >
            <AppIcon :icon="nodeIconOf(descriptor.type)" class="flow-palette-icon" />
            {{ kindLabel(descriptor.type) }}
          </button>
        </CollapsibleSection>
        <p class="flow-editor-hint">{{ t('flows.hint') }}</p>
      </aside>

      <VueFlow
        v-model:nodes="nodes"
        v-model:edges="edges"
        class="flow-editor-canvas"
        :is-valid-connection="isValidConnection"
        :delete-key-code="['Backspace', 'Delete']"
        :multi-selection-key-code="['Shift', 'Meta']"
        :snap-to-grid="snapping"
        :snap-grid="[GRID, GRID]"
        @connect="connect"
      >
        <template #node-tower="nodeProps">
          <FlowNodeCard v-bind="nodeProps" />
        </template>
        <template #edge-tower="edgeProps">
          <FlowEdgeLine v-bind="edgeProps" />
        </template>
        <Background :gap="GRID" />
        <Controls />
      </VueFlow>

    </div>

    <PageMenuPortal v-if="flow" :label="t('automation.tabs.flows')" :inline="phone" fill>
      <div class="flow-editor-menu">
        <CollapsibleSection :title="t('flows.runs.title')" icon="pi pi-history" :open="openSection === 'runs'" @toggle="toggleSection('runs')">
          <template #actions>
            <Button v-if="runs.length > 0" icon="pi pi-trash" severity="danger" text rounded size="small" :aria-label="t('flows.runs.clear')" :title="t('flows.runs.clear')" @click="clearRuns" />
            <Button icon="pi pi-refresh" text rounded size="small" :aria-label="t('flows.runs.refresh')" :title="t('flows.runs.refresh')" @click="loadRuns" />
          </template>
          <Message v-if="runsError" severity="error" size="small" :closable="false">{{ runsError }}</Message>
          <p v-if="runs.length === 0" class="flow-editor-hint">{{ t('flows.runs.empty') }}</p>
          <div v-for="run in runs" :key="run.id" class="flow-run-item">
            <div class="flow-run-row">
              <button
                type="button"
                :class="['flow-run', { selected: shownRun?.id === run.id }]"
                :aria-expanded="shownRun?.id === run.id"
                @click="show(shownRun?.id === run.id ? null : run)"
              >
                <i :class="['pi', shownRun?.id === run.id ? 'pi-chevron-down' : 'pi-chevron-right', 'flow-run-chevron']" aria-hidden="true" />
                <i :class="run.status === 'succeeded' ? 'pi pi-check-circle run-ok' : 'pi pi-times-circle run-failed'" aria-hidden="true" />
                <span class="flow-run-event">{{ run.event }}</span>
                <Tag v-if="run.manual" :value="t('flows.runs.manual')" severity="secondary" class="flow-run-manual" />
                <span class="flow-run-date">{{ d(new Date(run.created_at), 'short') }} · {{ t('flows.runs.duration', { ms: run.duration_ms }) }}</span>
              </button>
              <Button icon="pi pi-trash" severity="secondary" text rounded size="small" class="flow-run-delete" :aria-label="t('flows.runs.delete')" :title="t('flows.runs.delete')" @click="deleteRun(run)" />
            </div>
            <ol v-if="shownRun?.id === run.id" class="flow-run-steps">
              <li v-for="(step, index) in run.steps" :key="index" :class="{ failed: step.error }">
                <strong>{{ kindLabel(step.type) }}</strong>
                <span v-if="step.next"> → {{ step.next }}</span>
                <span v-if="step.duration_ms !== undefined" class="flow-run-duration">{{ t('flows.runs.duration', { ms: step.duration_ms }) }}</span>
                <div v-if="step.message || step.error" class="flow-run-message">{{ step.error ?? step.message }}</div>
                <code v-if="step.debug" class="flow-run-debug">{{ step.debug }}</code>
              </li>
            </ol>
          </div>
        </CollapsibleSection>

        <CollapsibleSection :title="t('flows.variables.button')" icon="pi pi-sliders-h" :open="openSection === 'variables'" :count="variables.length" @toggle="toggleSection('variables')">
          <FlowVariablesPanel v-model="variables" />
        </CollapsibleSection>

        <CollapsibleSection :title="t('flows.secrets.button')" icon="pi pi-key" :open="openSection === 'secrets'" :count="ownSecrets.length" @toggle="toggleSection('secrets')">
          <FlowSecretsPanel :owner="{ flow: flow.id }" compact @change="ownSecrets = $event" />
        </CollapsibleSection>

        <CollapsibleSection :title="t('flows.catalog.button')" icon="pi pi-book" :open="openSection === 'catalog'" @toggle="toggleSection('catalog')">
          <FlowEventCatalogPanel />
        </CollapsibleSection>
      </div>
    </PageMenuPortal>

    <Dialog v-model:visible="testVisible" :header="t('flows.test.title')" modal :style="{ width: '32rem' }">
      <form class="flow-test-form" @submit.prevent="test">
        <p class="flow-editor-hint">{{ t('flows.test.description') }}</p>
        <div class="flow-test-field">
          <label for="flow-test-node">{{ t('flows.test.trigger') }}</label>
          <Select v-model="testNode" input-id="flow-test-node" :options="triggers" option-label="label" option-value="value" fluid />
        </div>
        <EventFields v-if="testsEvent" v-model:type="testType" v-model:payload="testPayload" />
        <div v-else class="flow-test-field">
          <label for="flow-test-payload">{{ t('events.payloadLabel') }}</label>
          <Textarea id="flow-test-payload" v-model="testPayload" rows="4" fluid />
        </div>
        <Message v-if="testError" severity="error" :closable="false">{{ testError }}</Message>
        <div class="flow-test-actions">
          <Button type="button" :label="t('flows.cancel')" severity="secondary" text @click="testVisible = false" />
          <Button type="submit" icon="pi pi-play" :label="t('flows.test.run')" :loading="testing" />
        </div>
      </form>
    </Dialog>
  </div>
</template>

<style scoped>
.flow-editor {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 0.75rem;
  height: calc(100dvh - 3rem);
}

.flow-editor-bar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.75rem;
}

.flow-editor-back {
  display: inline-flex;
  padding: 0.5rem;
  color: var(--p-text-color);
  border-radius: var(--p-content-border-radius);
}

.flow-editor-back:hover {
  background: var(--p-content-hover-background);
}

.flow-editor-name {
  width: 18rem;
  font-weight: 600;
}

.flow-editor-enabled,
.flow-editor-listen {
  display: inline-flex;
  align-items: center;
  gap: 0.5rem;
}

.flow-editor-spacer {
  flex: 1;
}

.flow-editor-body {
  display: grid;
  flex: 1;
  grid-template-columns: 12rem 1fr;
  grid-template-rows: minmax(0, 1fr);
  min-height: 0;
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
  overflow: hidden;
}

.flow-editor-palette {
  display: flex;
  flex-direction: column;
  min-height: 0;
  padding: 0.5rem;
  overflow: hidden;
  background: var(--p-content-background);
  border-right: 1px solid var(--p-content-border-color);
}

.flow-editor-menu {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
}

.flow-editor-palette > .flow-editor-hint {
  flex: none;
  padding: 0 0.25rem;
}

.flow-palette-item {
  padding: 0.375rem 0.5rem;
  color: var(--p-text-color);
  background: transparent;
  border: 0;
  border-left: 3px solid var(--category, var(--p-surface-500));
  border-radius: 2px;
  font: inherit;
  font-size: 0.875rem;
  text-align: left;
  cursor: pointer;
}

.flow-palette-item {
  display: flex;
  align-items: center;
  gap: 0.5rem;
}

.flow-palette-icon {
  width: 1rem;
  color: var(--category, var(--p-text-muted-color));
  font-size: 0.8125rem;
  text-align: center;
}

.flow-palette-item:hover {
  background: var(--p-content-hover-background);
}

.flow-palette-item.category-trigger { --category: var(--p-red-500); }
.flow-palette-item.category-value { --category: var(--p-green-600); }
.flow-palette-item.category-action { --category: var(--p-blue-500); }
.flow-palette-item.category-tower { --category: var(--p-purple-500); }

.flow-editor-hint {
  margin: 0.5rem 0 0;
  color: var(--p-text-muted-color);
  font-size: 0.8125rem;
}

.flow-editor-canvas {
  background: light-dark(var(--p-surface-50), var(--p-surface-950));
}

/* The default theme of Vue Flow is light only */
:deep(.vue-flow__background pattern circle) {
  fill: light-dark(var(--p-surface-300), var(--p-surface-700));
}

:deep(.vue-flow__controls) {
  box-shadow: 0 1px 4px rgb(0 0 0 / 0.2);
}

:deep(.vue-flow__controls-button) {
  color: var(--p-text-color);
  background: var(--p-content-background);
  border-bottom-color: var(--p-content-border-color);
}

:deep(.vue-flow__controls-button:hover) {
  background: var(--p-content-hover-background);
}

:deep(.vue-flow__controls-button svg) {
  fill: currentColor;
}

:deep(.vue-flow__connection-path) {
  stroke: light-dark(var(--p-surface-500), var(--p-surface-400));
}

.flow-run-item {
  display: flex;
  flex-direction: column;
}

.flow-run-row {
  display: flex;
  align-items: center;
}

.flow-run-delete {
  flex: none;
}

@media (hover: hover) {
  .flow-run-delete {
    opacity: 0;
  }

  .flow-run-row:hover .flow-run-delete,
  .flow-run-delete:focus-visible {
    opacity: 1;
  }
}

.flow-run {
  flex: 1;
  min-width: 0;
  display: grid;
  grid-template-columns: auto auto 1fr auto;
  align-items: center;
  gap: 0.25rem 0.5rem;
  padding: 0.375rem 0.5rem;
  color: var(--p-text-color);
  background: transparent;
  border: 0;
  border-radius: var(--p-content-border-radius);
  font: inherit;
  font-size: 0.8125rem;
  text-align: left;
  cursor: pointer;
}

.flow-run:hover {
  background: var(--p-content-hover-background);
}

.flow-run.selected {
  background: var(--p-highlight-background);
  color: var(--p-highlight-color);
}

.flow-run-event {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.flow-run-duration {
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
  font-variant-numeric: tabular-nums;
}

.flow-run-steps .flow-run-duration {
  margin-left: 0.375rem;
}

.flow-run-chevron {
  color: var(--p-text-muted-color);
  font-size: 0.625rem;
}

.flow-run-manual {
  grid-column: 4;
}

.flow-run-date {
  grid-column: 3 / -1;
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
}

.run-ok { color: var(--p-green-500); }
.run-failed { color: var(--p-red-500); }

.flow-run-steps {
  display: flex;
  flex-direction: column;
  gap: 0.375rem;
  margin: 0.25rem 0 0.5rem;
  padding-left: 2.5rem;
  font-size: 0.8125rem;
}

.flow-run-steps .failed {
  color: var(--p-red-500);
}

.flow-run-message {
  color: var(--p-text-muted-color);
  overflow-wrap: anywhere;
}

.flow-run-debug {
  display: block;
  color: var(--p-text-color);
  font-size: 0.75rem;
  overflow-wrap: anywhere;
  white-space: pre-wrap;
}

.flow-test-form {
  display: flex;
  flex-direction: column;
  gap: 1rem;
}

.flow-test-field {
  display: flex;
  flex-direction: column;
  gap: 0.375rem;
}

.flow-test-actions {
  display: flex;
  justify-content: flex-end;
  gap: 0.5rem;
}

:deep(.flow-edge.pin-exec path) { stroke: light-dark(var(--p-surface-500), var(--p-surface-300)); stroke-width: 2.5; }
:deep(.flow-edge.pin-text path) { stroke: var(--p-pink-500); }
:deep(.flow-edge.pin-boolean path) { stroke: var(--p-red-600); }
:deep(.flow-edge.pin-number path) { stroke: var(--p-green-500); }
:deep(.flow-edge.pin-json path) { stroke: var(--p-sky-500); }

/* On a phone the page sections follow the canvas: the page scrolls instead */
@media (max-width: 48rem) {
  .flow-editor {
    height: auto;
    min-height: calc(100dvh - 3rem);
  }

  .flow-editor-body {
    grid-template-rows: minmax(32rem, 1fr);
  }
}
</style>
