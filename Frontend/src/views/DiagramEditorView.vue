<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch, type Ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink, useRoute } from 'vue-router'
import { ConnectionMode, VueFlow, useVueFlow, type Connection, type VueFlowStore } from '@vue-flow/core'
import { Background } from '@vue-flow/background'
import { ControlButton, Controls } from '@vue-flow/controls'
import '@vue-flow/core/dist/style.css'
import '@vue-flow/core/dist/theme-default.css'
import '@vue-flow/controls/dist/style.css'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import SplitButton from 'primevue/splitbutton'
import { useToast } from 'primevue/usetoast'
import { getDiagram, getDiagramVersion, listDiagramVersions, updateDiagram, type GetDiagramResponse, type ListDiagramVersionsResponse } from '../client'
import CollapsibleSection from '../components/CollapsibleSection.vue'
import DiagramEdge from '../components/DiagramEdge.vue'
import DiagramInspector from '../components/DiagramInspector.vue'
import DiagramNode from '../components/DiagramNode.vue'
import PageMenuPortal from '../components/PageMenuPortal.vue'
import { useDeviceSocketStore, type WorkspaceSignal } from '../stores/deviceSocket'
import { useWorkspaceStore } from '../stores/workspace'
import { useMediaQuery } from '../utils/mediaQuery'
import { storedChoice } from '../utils/storedChoice'
import { exportDiagram, fileNameOf, type ImageFormat } from '../utils/diagramExport'
import { EXPORT_THEMES, type ExportTheme } from '../utils/diagramThemes'
import {
  EDITOR_NODE_TYPE,
  LABEL_OPTIONAL,
  NODE_ICONS,
  SECTIONS,
  defaultEdgeType,
  boundsOf,
  editorEdge,
  framing,
  layoutNodes,
  newNodeId,
  toEditor,
  toStored,
  type DiagramDocument,
  type DiagramEdgeData,
  type DiagramNodeData,
  type DiagramNodeType,
  type DiagramSection,
  type EditorEdge,
  type EditorNode,
} from '../utils/diagrams'

type Diagram = GetDiagramResponse
type Version = ListDiagramVersionsResponse[number]

const { t, d } = useI18n()
const route = useRoute()
const toast = useToast()
const workspace = useWorkspaceStore()
const socket = useDeviceSocketStore()
const { screenToFlowCoordinate, updateNodeData, updateEdgeData, getSelectedNodes, getSelectedEdges, removeSelectedNodes, removeSelectedEdges, removeNodes, removeEdges, getNodes } = useVueFlow()

const diagramId = computed(() => Number(route.params.id))
const diagram = ref<Diagram | null>(null)
const phone = useMediaQuery('(max-width: 48rem)')

const openSection = storedChoice<DiagramSection>('tower.diagram-editor.section', SECTIONS.map(({ section }) => section), 'flowchart')
const MENU_SECTIONS = ['properties', 'history'] as const
const openMenu = storedChoice('tower.diagram-editor.menu', MENU_SECTIONS, 'properties')
const toggleMenu = (section: (typeof MENU_SECTIONS)[number]) => (openMenu.value = openMenu.value === section ? null : section)

// Typed as is: unwrapping the deep types of Vue Flow exceeds what TypeScript instantiates
const nodes = ref([]) as Ref<EditorNode[]>
const edges = ref([]) as Ref<EditorEdge[]>
const title = ref('')
const loadError = ref<string | null>(null)
const saveError = ref<string | null>(null)
const conflict = ref(false)
const outdated = ref(false)
const saving = ref(false)
const exporting = ref(false)
const exportTheme = storedChoice<ExportTheme>('tower.diagram-editor.export-theme', EXPORT_THEMES, 'default')

function exportMenu(format: ImageFormat) {
  return EXPORT_THEMES.map((theme) => ({
    label: t(`diagrams.themes.${theme}`),
    icon: theme === exportTheme.value ? 'pi pi-check' : 'pi pi-fw',
    command: () => {
      exportTheme.value = theme
      exportAs(format)
    },
  }))
}

const saved = ref('')
const snapshot = () => JSON.stringify({ title: title.value.trim(), content: toStored(nodes.value, edges.value) })
const dirty = computed(() => diagram.value !== null && viewed.value === null && snapshot() !== saved.value)

const canvas = ref<(VueFlowStore & { $el: HTMLElement }) | null>(null)

const versions = ref<Version[]>([])
const viewed = ref<Version | null>(null)

const selectedNode = computed(() => (getSelectedEdges.value.length === 0 && getSelectedNodes.value.length === 1 ? (getSelectedNodes.value[0] as unknown as EditorNode) : null))
const selectedEdge = computed(() => (getSelectedNodes.value.length === 0 && getSelectedEdges.value.length === 1 ? (getSelectedEdges.value[0] as unknown as EditorEdge) : null))

async function load() {
  loadError.value = null
  const { data } = await getDiagram({ path: { diagram: diagramId.value } })
  if (!data) {
    loadError.value = t('diagrams.loadError')
    return
  }

  viewed.value = null
  outdated.value = false
  conflict.value = false
  // Shown first: the canvas must be in the page to measure the nodes it lays out
  diagram.value = data
  await show(data.title, data.content)
  saved.value = snapshot()
  void loadVersions()
}

async function loadVersions() {
  const { data } = await listDiagramVersions({ path: { diagram: diagramId.value } })
  if (data) versions.value = data
}

// The nodes without a position, drawn by an agent, are laid out once the browser has measured them
async function show(newTitle: string, content: string) {
  title.value = newTitle
  const shown = toEditor(JSON.parse(content) as DiagramDocument)
  nodes.value = shown.nodes
  edges.value = shown.edges
  if (shown.unplaced.size > 0) await placeNodes(shown.unplaced)
  await frame()
  frameAll()
}

// Through the instance: the setViewport given by useVueFlow before the canvas is mounted stays a no-op
function frameAll(duration = 0) {
  const flow = canvas.value
  if (!flow || flow.getNodes.length === 0) return
  void flow.setViewport(framing(boundsOf(flow.getNodes), flow.dimensions.width, flow.dimensions.height, 48, 1), { duration })
}

// Vue Flow applies new positions on its next update. A timer rather than an animation frame, which a hidden tab never gives
const tick = () => new Promise((resolve) => setTimeout(resolve, 16))

const frame = async () => {
  await nextTick()
  await tick()
}

// Through the instance too: before the canvas is mounted, the findNode given by useVueFlow finds nothing and every node would be laid out at a default size
const sizeOf = (id: string) => canvas.value?.findNode(id)?.dimensions

async function placeNodes(ids: Set<string>) {
  await measured(ids)
  const positions = layoutNodes(nodes.value, edges.value, ids, (id) => sizeOf(id)?.width ? sizeOf(id)! : { width: 160, height: 48 })
  nodes.value = nodes.value.map((node) => (positions.has(node.id) ? { ...node, position: positions.get(node.id)! } : node))
}

// A size counts once it is the same twice in a row: fonts and member lists may still grow a node after its first measure.
// Up to two seconds, since a diagram opened from the list loads before the canvas is mounted
async function measured(ids: Set<string>, attempts = 120) {
  await document.fonts.ready
  await nextTick()
  let previous = ''
  for (let attempt = 0; attempt < attempts; attempt++) {
    const sizes = [...ids].map((id) => sizeOf(id)).map((size) => `${size?.width ?? 0}x${size?.height ?? 0}`)
    const current = sizes.join(',')
    if (current === previous && !sizes.some((size) => size.startsWith('0x'))) return
    previous = current
    await tick()
  }
}

async function arrange() {
  await placeNodes(new Set(nodes.value.map(({ id }) => id)))
  await frame()
  frameAll(300)
}

watch(() => [diagramId.value, workspace.current?.id] as const, ([, workspaceId]) => { if (workspaceId) void load() }, { immediate: true })

// An agent or another member changed the diagram: shown at once while nothing is being edited here
const stopListening = socket.onSignal(async (signal: WorkspaceSignal) => {
  if (signal.type !== 'history.created' || !signal.history_type.startsWith('diagram.') || !diagram.value) return
  const { data } = await getDiagram({ path: { diagram: diagramId.value } })
  if (!data || data.version === diagram.value.version) return
  if (dirty.value || viewed.value) outdated.value = true
  else await load()
})
onBeforeUnmount(stopListening)

function addNode(type: DiagramNodeType) {
  const center = screenToFlowCoordinate({ x: window.innerWidth / 2, y: window.innerHeight / 2 })
  const data: DiagramNodeData = { type, ...(LABEL_OPTIONAL.includes(type) ? {} : { label: t(`diagrams.nodes.${type}`) }) }
  if (type === 'class' || type === 'interface') Object.assign(data, { attributes: [], methods: [] })
  if (type === 'enum') data.values = []
  nodes.value = [...nodes.value, { id: newNodeId(nodes.value), type: EDITOR_NODE_TYPE, position: { x: center.x - 80 + Math.random() * 40, y: center.y - 24 + Math.random() * 40 }, data }]
}

function connect(connection: Connection) {
  const typeOf = (id: string) => nodes.value.find((node) => node.id === id)?.data?.type
  edges.value = [...edges.value, editorEdge(connection.source, connection.target, { type: defaultEdgeType(typeOf(connection.source), typeOf(connection.target)) })]
}

const updateNode = (id: string, data: Partial<DiagramNodeData>) => updateNodeData(id, data)
const updateEdge = (id: string, data: Partial<DiagramEdgeData>) => updateEdgeData(id, data)

function removeSelection() {
  removeEdges(getSelectedEdges.value)
  removeNodes(getSelectedNodes.value)
}

async function save(overwrite = false) {
  if (!diagram.value) return
  saving.value = true
  saveError.value = null
  const { data, error, response } = await updateDiagram({
    path: { diagram: diagram.value.id },
    body: { title: title.value.trim(), content: JSON.stringify(toStored(nodes.value, edges.value)), ...(overwrite ? {} : { version: diagram.value.version }) },
  })
  saving.value = false
  if (!data) {
    conflict.value = response?.status === 409
    saveError.value = conflict.value ? null : ((error as { error?: string } | undefined)?.error ?? t('diagrams.saveError'))
    return
  }

  diagram.value = data
  conflict.value = false
  outdated.value = false
  saved.value = snapshot()
  void loadVersions()
  toast.add({ severity: 'success', summary: t('diagrams.saved'), life: 2500 })
}

async function viewVersion(version: Version) {
  if (version.version === diagram.value?.version) return void backToCurrent()
  if (dirty.value && !window.confirm(t('diagrams.history.leaveConfirm'))) return
  const { data } = await getDiagramVersion({ path: { version: version.id } })
  if (!data) return

  viewed.value = version
  await show(data.title, data.content)
}

async function backToCurrent() {
  if (!diagram.value) return
  viewed.value = null
  await load()
}

// The version shown becomes the next one, over whatever the diagram holds now
async function restore() {
  viewed.value = null
  await save(true)
}

async function copyForAgents() {
  await navigator.clipboard.writeText(JSON.stringify(toStored(nodes.value, edges.value), null, 2))
  toast.add({ severity: 'info', summary: t('diagrams.copied'), life: 2500 })
}


async function exportAs(format: ImageFormat) {
  if (!canvas.value) return
  exporting.value = true
  // A selected node or link is outlined: the image shows the diagram as it would be printed
  removeSelectedNodes(getSelectedNodes.value)
  removeSelectedEdges(getSelectedEdges.value)
  await nextTick()
  try {
    await exportDiagram(canvas.value.$el, getNodes.value, format, exportTheme.value ?? 'default', fileNameOf(title.value))
  } catch {
    toast.add({ severity: 'error', summary: t('diagrams.exportError'), life: 4000 })
  }
  exporting.value = false
}
</script>

<template>
  <div class="diagram-editor">
    <header class="diagram-editor-bar">
      <RouterLink :to="{ name: 'diagrams' }" class="diagram-editor-back" :aria-label="t('diagrams.back')" :title="t('diagrams.back')">
        <i class="pi pi-arrow-left" aria-hidden="true" />
      </RouterLink>
      <InputText v-model="title" class="diagram-editor-title" :aria-label="t('diagrams.titleLabel')" maxlength="255" :disabled="viewed !== null" />
      <span class="diagram-editor-spacer" />
      <Button icon="pi pi-sitemap" :label="t('diagrams.arrange')" severity="secondary" :disabled="viewed !== null || nodes.length === 0" :title="t('diagrams.arrangeHint')" @click="arrange" />
      <Button icon="pi pi-copy" severity="secondary" :aria-label="t('diagrams.copyForAgents')" :title="t('diagrams.copyForAgents')" @click="copyForAgents" />
      <SplitButton
        :icon="exporting ? 'pi pi-spin pi-spinner' : 'pi pi-image'"
        label="PNG"
        severity="secondary"
        :model="exportMenu('png')"
        :disabled="exporting || nodes.length === 0"
        :button-props="{ title: t('diagrams.exportPng', { theme: t(`diagrams.themes.${exportTheme ?? 'default'}`) }) }"
        :menu-button-props="{ 'aria-label': t('diagrams.exportTheme'), title: t('diagrams.exportTheme') }"
        @click="exportAs('png')"
      />
      <SplitButton
        :icon="exporting ? 'pi pi-spin pi-spinner' : 'pi pi-file-export'"
        label="SVG"
        severity="secondary"
        :model="exportMenu('svg')"
        :disabled="exporting || nodes.length === 0"
        :button-props="{ title: t('diagrams.exportSvg', { theme: t(`diagrams.themes.${exportTheme ?? 'default'}`) }) }"
        :menu-button-props="{ 'aria-label': t('diagrams.exportTheme'), title: t('diagrams.exportTheme') }"
        @click="exportAs('svg')"
      />
      <Button icon="pi pi-save" :label="t('diagrams.save')" :loading="saving" :disabled="!dirty" @click="save()" />
    </header>

    <Message v-if="loadError" severity="error" :closable="false">{{ loadError }}</Message>
    <Message v-if="saveError" severity="error" closable @close="saveError = null">{{ saveError }}</Message>
    <Message v-if="conflict" severity="warn" :closable="false">
      <div class="diagram-editor-notice">
        {{ t('diagrams.conflict') }}
        <Button :label="t('diagrams.overwrite')" severity="warn" size="small" @click="save(true)" />
        <Button :label="t('diagrams.reload')" severity="secondary" size="small" text @click="load" />
      </div>
    </Message>
    <Message v-else-if="outdated" severity="info" :closable="false">
      <div class="diagram-editor-notice">
        {{ t('diagrams.outdated') }}
        <Button :label="t('diagrams.reload')" severity="secondary" size="small" @click="load" />
      </div>
    </Message>
    <Message v-if="viewed" severity="secondary" :closable="false">
      <div class="diagram-editor-notice">
        {{ t('diagrams.history.viewing', { version: viewed.version, date: d(new Date(viewed.created_at), 'short') }) }}
        <Button icon="pi pi-replay" :label="t('diagrams.history.restore')" size="small" @click="restore" />
        <Button :label="t('diagrams.history.back')" severity="secondary" size="small" text @click="backToCurrent" />
      </div>
    </Message>

    <div v-if="diagram" class="diagram-editor-body">
      <aside class="diagram-editor-palette" :aria-label="t('diagrams.palette')">
        <CollapsibleSection
          v-for="group in SECTIONS"
          :key="group.section"
          :title="t(`diagrams.sections.${group.section}`)"
          :icon="group.icon"
          :open="openSection === group.section"
          :count="group.types.length"
          @toggle="openSection = openSection === group.section ? null : group.section"
        >
          <button
            v-for="type in group.types"
            :key="type"
            type="button"
            :class="['diagram-palette-item', `section-${group.section}`]"
            :disabled="viewed !== null"
            @click="addNode(type)"
          >
            <i :class="[NODE_ICONS[type], 'diagram-palette-icon']" aria-hidden="true" />
            {{ t(`diagrams.nodes.${type}`) }}
          </button>
        </CollapsibleSection>
        <p class="diagram-editor-hint">{{ t('diagrams.hint') }}</p>
      </aside>

      <VueFlow
        ref="canvas"
        v-model:nodes="nodes"
        v-model:edges="edges"
        :connection-mode="ConnectionMode.Loose"
        :delete-key-code="viewed ? null : ['Backspace', 'Delete']"
        :multi-selection-key-code="['Shift', 'Meta']"
        :nodes-draggable="viewed === null"
        :nodes-connectable="viewed === null"
        :min-zoom="0.1"
        class="diagram-editor-canvas"
        @connect="connect"
      >
        <template #node-diagram="nodeProps">
          <DiagramNode v-bind="nodeProps" />
        </template>
        <template #edge-diagram="edgeProps">
          <DiagramEdge v-bind="edgeProps" />
        </template>
        <Background :gap="20" />
        <Controls :show-fit-view="false">
          <ControlButton :title="t('diagrams.fit')" @click="frameAll(300)">
            <i class="pi pi-expand" aria-hidden="true" />
          </ControlButton>
        </Controls>
      </VueFlow>
    </div>

    <PageMenuPortal v-if="diagram" :label="t('diagrams.title')" :inline="phone" fill>
      <div class="diagram-editor-menu">
        <CollapsibleSection :title="t('diagrams.inspector.title')" icon="pi pi-sliders-h" :open="openMenu === 'properties'" @toggle="toggleMenu('properties')">
          <DiagramInspector :node="selectedNode" :edge="selectedEdge" :readonly="viewed !== null" @update-node="updateNode" @update-edge="updateEdge" @remove="removeSelection" />
        </CollapsibleSection>
        <CollapsibleSection :title="t('diagrams.history.title')" icon="pi pi-history" :open="openMenu === 'history'" :count="versions.length" @toggle="toggleMenu('history')">
          <p class="diagram-editor-hint diagram-history-hint">{{ t('diagrams.history.hint') }}</p>
          <button
            v-for="version in versions"
            :key="version.id"
            type="button"
            :class="['diagram-version', { selected: (viewed?.id ?? null) === version.id || (!viewed && version.version === diagram.version) }]"
            @click="viewVersion(version)"
          >
            <span class="diagram-version-title">
              {{ t('diagrams.history.version', { version: version.version }) }}
              <span v-if="version.version === diagram.version" class="diagram-version-current">{{ t('diagrams.history.current') }}</span>
            </span>
            <span class="diagram-version-meta">
              {{ version.author ?? t('diagrams.unknownAuthor') }}<template v-if="version.token"> · {{ t('diagrams.history.viaToken', { name: version.token }) }}</template>
              · {{ d(new Date(version.created_at), 'short') }}
            </span>
          </button>
        </CollapsibleSection>
      </div>
    </PageMenuPortal>
  </div>
</template>

<style scoped>
.diagram-editor {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 0.75rem;
  height: calc(100dvh - 3rem);
}

.diagram-editor-bar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.5rem;
}

.diagram-editor-back {
  display: inline-flex;
  padding: 0.5rem;
  color: var(--p-text-color);
  border-radius: var(--p-content-border-radius);
}

.diagram-editor-back:hover {
  background: var(--p-content-hover-background);
}

.diagram-editor-title {
  width: 20rem;
  font-weight: 600;
}

.diagram-editor-spacer {
  flex: 1;
}

.diagram-editor-notice {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.75rem;
}

.diagram-editor-body {
  display: grid;
  flex: 1;
  grid-template-columns: 12rem 1fr;
  grid-template-rows: minmax(0, 1fr);
  min-height: 0;
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
  overflow: hidden;
}

.diagram-editor-palette {
  display: flex;
  flex-direction: column;
  min-height: 0;
  padding: 0.5rem;
  overflow: hidden;
  background: var(--p-content-background);
  border-right: 1px solid var(--p-content-border-color);
}

.diagram-editor-palette > .diagram-editor-hint {
  flex: none;
  padding: 0 0.25rem;
}

.diagram-palette-item {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  width: 100%;
  padding: 0.375rem 0.5rem;
  color: var(--p-text-color);
  background: transparent;
  border: 0;
  border-left: 3px solid var(--section);
  border-radius: 2px;
  font: inherit;
  font-size: 0.875rem;
  text-align: left;
  cursor: pointer;
}

.diagram-palette-item:hover:not(:disabled) {
  background: var(--p-content-hover-background);
}

.diagram-palette-item:disabled {
  cursor: default;
  opacity: 0.5;
}

.diagram-palette-item.section-flowchart { --section: var(--p-blue-500); }
.diagram-palette-item.section-states { --section: var(--p-orange-500); }
.diagram-palette-item.section-classes { --section: var(--p-purple-500); }

.diagram-palette-icon {
  width: 1rem;
  color: var(--section);
  font-size: 0.8125rem;
  text-align: center;
}

.diagram-editor-hint {
  margin: 0.5rem 0 0;
  color: var(--p-text-muted-color);
  font-size: 0.8125rem;
}

.diagram-editor-canvas {
  --diagram-canvas: light-dark(var(--p-surface-50), var(--p-surface-950));
  --diagram-surface: var(--p-content-background);
  --diagram-text: var(--p-text-color);
  --diagram-text-muted: var(--p-text-muted-color);
  --diagram-border: light-dark(var(--p-surface-500), var(--p-surface-400));
  --diagram-line: light-dark(var(--p-surface-600), var(--p-surface-300));
  --diagram-success-border: var(--p-green-500);
  --diagram-success-fill: light-dark(var(--p-green-50), color-mix(in srgb, var(--p-green-500) 15%, var(--p-surface-900)));
  --diagram-success-mark: var(--p-green-600);
  --diagram-failure-border: var(--p-red-500);
  --diagram-failure-fill: light-dark(var(--p-red-50), color-mix(in srgb, var(--p-red-500) 15%, var(--p-surface-900)));
  --diagram-failure-mark: var(--p-red-600);
  --diagram-challenge-border: var(--p-blue-500);
  --diagram-challenge-fill: light-dark(var(--p-blue-50), color-mix(in srgb, var(--p-blue-500) 15%, var(--p-surface-900)));
  --diagram-challenge-mark: var(--p-blue-600);
  --diagram-font: inherit;
  --diagram-font-mono: var(--p-font-family-mono, ui-monospace, monospace);
  background: var(--diagram-canvas);
}

.diagram-editor-menu {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
}

.diagram-history-hint {
  margin: 0 0.5rem 0.5rem;
}

.diagram-version {
  display: flex;
  flex-direction: column;
  gap: 0.125rem;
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

.diagram-version:hover {
  background: var(--p-content-hover-background);
}

.diagram-version.selected {
  background: var(--p-highlight-background);
  color: var(--p-highlight-color);
}

.diagram-version-current {
  margin-left: 0.375rem;
  color: var(--p-primary-color);
  font-size: 0.75rem;
}

.diagram-version-meta {
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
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
  stroke: var(--p-primary-color);
}

/* A positioned node shrinks to the width left in the pane, which is narrow until the canvas is sized: the layout would measure it too small */
:deep(.vue-flow__node-diagram) {
  width: max-content;
  padding: 0;
  background: transparent;
  border: 0;
  box-shadow: none;
}

@media (max-width: 48rem) {
  .diagram-editor {
    height: auto;
    min-height: calc(100dvh - 3rem);
  }

  .diagram-editor-body {
    grid-template-columns: 1fr;
    grid-template-rows: auto minmax(32rem, 1fr);
  }

  .diagram-editor-palette {
    border-right: 0;
    border-bottom: 1px solid var(--p-content-border-color);
  }
}
</style>
