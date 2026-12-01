<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import ToggleSwitch from 'primevue/toggleswitch'
import {
  deleteLiveHandler,
  getLiveHandler,
  getLiveHandlerSandbox,
  listLiveHandlers,
  reorderLiveHandlers,
  updateLiveHandler,
  type GetLiveHandlerResponse,
  type ListLiveHandlersResponse,
} from '../client'
import EmptyState from './EmptyState.vue'
import LiveHandlerFormDialog from './LiveHandlerFormDialog.vue'
import LiveHandlerRunsDialog from './LiveHandlerRunsDialog.vue'
import LiveHandlerTestDialog from './LiveHandlerTestDialog.vue'
import LiveHandlerVersionsDialog from './LiveHandlerVersionsDialog.vue'
import { useDeviceSocketStore, type WorkspaceSignal } from '../stores/deviceSocket'
import { useWorkspaceStore } from '../stores/workspace'
import { RUN_SEVERITY, type LastRun } from '../utils/liveHandlers'

type Handler = ListLiveHandlersResponse[number]

const { t, d } = useI18n()
const workspace = useWorkspaceStore()
const socket = useDeviceSocketStore()

const handlers = ref<ListLiveHandlersResponse>([])
const loaded = ref(false)
const sandboxEnabled = ref(true)
const error = ref<string | null>(null)

const formVisible = ref(false)
const editing = ref<GetLiveHandlerResponse | null>(null)
const selected = ref<Handler | null>(null)
const testVisible = ref(false)
const runsVisible = ref(false)
const versionsVisible = ref(false)

async function load() {
  error.value = null
  const [list, sandbox] = await Promise.all([listLiveHandlers(), getLiveHandlerSandbox()])
  loaded.value = true
  if (list.data) handlers.value = list.data
  else error.value = t('liveHandlers.loadError')
  sandboxEnabled.value = sandbox.data?.enabled ?? true
}

watch(() => workspace.current?.id, (id) => { if (id) void load() }, { immediate: true })

const stopListening = socket.onSignal((signal: WorkspaceSignal) => {
  if (signal.type === 'live_handler.ran' || (signal.type === 'history.created' && signal.history_type.startsWith('live_handler.'))) void load()
})
onBeforeUnmount(stopListening)

function lastRunOf(handler: Handler): LastRun {
  return handler.last_run as LastRun
}

async function openForm(handler: Handler | null) {
  error.value = null
  if (!handler) {
    editing.value = null
    formVisible.value = true
    return
  }

  const { data } = await getLiveHandler({ path: { handler: handler.id } })
  if (!data) {
    error.value = t('liveHandlers.loadError')
    return
  }
  editing.value = data
  formVisible.value = true
}

function openDialog(handler: Handler, dialog: 'test' | 'runs' | 'versions') {
  selected.value = handler
  testVisible.value = dialog === 'test'
  runsVisible.value = dialog === 'runs'
  versionsVisible.value = dialog === 'versions'
}

async function setEnabled(handler: Handler, enabled: boolean) {
  error.value = null
  const { data } = await updateLiveHandler({ path: { handler: handler.id }, body: { enabled } })
  if (!data) error.value = t('liveHandlers.saveError')
  await load()
}

async function move(index: number, offset: -1 | 1) {
  const order = handlers.value.map((handler) => handler.id)
  const target = index + offset
  ;[order[index], order[target]] = [order[target]!, order[index]!]

  error.value = null
  const { data } = await reorderLiveHandlers({ body: { handlers: order } })
  if (data) handlers.value = data
  else error.value = t('liveHandlers.saveError')
}

async function remove(handler: Handler) {
  if (!window.confirm(t('liveHandlers.deleteConfirm', { name: handler.name }))) return

  error.value = null
  const { response } = await deleteLiveHandler({ path: { handler: handler.id } })
  if (!response?.ok) error.value = t('liveHandlers.deleteError')
  await load()
}
</script>

<template>
  <Message v-if="!sandboxEnabled" class="panel-error" severity="warn" :closable="false">{{ t('liveHandlers.sandboxDisabled') }}</Message>
  <Message v-if="error" class="panel-error" severity="error" :closable="false">{{ error }}</Message>

  <EmptyState
    v-if="loaded && !handlers.length"
    icon="pi pi-code"
    :title="t('liveHandlers.emptyTitle')"
    :hint="t('liveHandlers.emptyHint')"
  >
    <Button :label="t('liveHandlers.new')" icon="pi pi-plus" @click="openForm(null)" />
  </EmptyState>

  <section v-else-if="handlers.length" class="panel">
    <header class="panel-header">
      <p class="description">{{ t('liveHandlers.description') }}</p>
      <Button :label="t('liveHandlers.new')" icon="pi pi-plus" size="small" @click="openForm(null)" />
    </header>

    <div class="table-wrapper">
      <table class="list">
        <thead>
          <tr>
            <th>{{ t('liveHandlers.order') }}</th>
            <th>{{ t('liveHandlers.enabled') }}</th>
            <th>{{ t('liveHandlers.name') }}</th>
            <th>{{ t('liveHandlers.listen') }}</th>
            <th>{{ t('liveHandlers.lastRun') }}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          <tr v-for="(handler, index) in handlers" :key="handler.id" :class="{ disabled: !handler.enabled }">
            <td>
              <div class="order">
                <span class="position">{{ index + 1 }}</span>
                <Button icon="pi pi-arrow-up" severity="secondary" text size="small" :disabled="index === 0" :aria-label="t('liveHandlers.moveUp')" :title="t('liveHandlers.moveUp')" @click="move(index, -1)" />
                <Button icon="pi pi-arrow-down" severity="secondary" text size="small" :disabled="index === handlers.length - 1" :aria-label="t('liveHandlers.moveDown')" :title="t('liveHandlers.moveDown')" @click="move(index, 1)" />
              </div>
            </td>
            <td>
              <ToggleSwitch
                :model-value="handler.enabled"
                :aria-label="handler.enabled ? t('liveHandlers.disable') : t('liveHandlers.enable')"
                @update:model-value="setEnabled(handler, $event)"
              />
            </td>
            <td class="name">
              <strong>{{ handler.name }}</strong>
              <span class="meta">
                <Tag :value="handler.language === 'json' ? 'HandlerJSON' : 'Python'" severity="secondary" />
                <span class="muted">v{{ handler.version }}</span>
              </span>
            </td>
            <td>
              <span class="patterns">
                <code v-for="pattern in handler.listen" :key="pattern" class="pattern">{{ pattern }}</code>
              </span>
            </td>
            <td>
              <button v-if="lastRunOf(handler)" type="button" class="last-run" @click="openDialog(handler, 'runs')">
                <Tag :value="t(`liveHandlers.status.${lastRunOf(handler)!.status}`)" :severity="RUN_SEVERITY[lastRunOf(handler)!.status] ?? 'secondary'" />
                <span class="muted">{{ d(new Date(lastRunOf(handler)!.created_at), 'short') }}</span>
              </button>
              <span v-else class="muted">{{ t('liveHandlers.neverRun') }}</span>
            </td>
            <td>
              <div class="buttons">
                <Button icon="pi pi-play" severity="secondary" text size="small" :aria-label="t('liveHandlers.test.open')" :title="t('liveHandlers.test.open')" @click="openDialog(handler, 'test')" />
                <Button icon="pi pi-list" severity="secondary" text size="small" :aria-label="t('liveHandlers.runs.open')" :title="t('liveHandlers.runs.open')" @click="openDialog(handler, 'runs')" />
                <Button icon="pi pi-history" severity="secondary" text size="small" :aria-label="t('liveHandlers.versions.open')" :title="t('liveHandlers.versions.open')" @click="openDialog(handler, 'versions')" />
                <Button icon="pi pi-pencil" severity="secondary" text size="small" :aria-label="t('liveHandlers.edit')" :title="t('liveHandlers.edit')" @click="openForm(handler)" />
                <Button icon="pi pi-trash" severity="secondary" text size="small" :aria-label="t('liveHandlers.delete')" :title="t('liveHandlers.delete')" @click="remove(handler)" />
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </section>

  <LiveHandlerFormDialog v-model:visible="formVisible" :handler="editing" @saved="load" />
  <LiveHandlerTestDialog v-model:visible="testVisible" :handler="selected" @ran="load" />
  <LiveHandlerRunsDialog v-model:visible="runsVisible" :handler="selected" />
  <LiveHandlerVersionsDialog v-model:visible="versionsVisible" :handler="selected" @restored="load" />
</template>

<style scoped>
.panel {
  max-width: 80rem;
  padding: var(--panel-padding);
  background: var(--p-content-background);
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
}

.panel-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 1rem;
  margin-bottom: 1rem;
}

.panel-header :deep(button) {
  flex: none;
}

.panel-error {
  max-width: 80rem;
  margin-bottom: 0.75rem;
}

.description,
.muted {
  margin: 0;
  color: var(--p-text-muted-color);
}

.table-wrapper {
  overflow-x: auto;
}

.list {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.875rem;
}

.list th,
.list td {
  padding: 0.375rem 0.5rem;
  border-bottom: 1px solid var(--p-content-border-color);
  text-align: left;
  vertical-align: middle;
}

.list th {
  color: var(--p-text-muted-color);
  font-weight: 500;
  white-space: nowrap;
}

.list tbody tr:last-child td {
  border-bottom: 0;
}

.disabled td:not(:nth-child(-n + 2)):not(:last-child) {
  opacity: 0.6;
}

.order {
  display: flex;
  align-items: center;
}

.position {
  min-width: 1.25rem;
  color: var(--p-text-muted-color);
  text-align: center;
}

.name {
  overflow-wrap: anywhere;
}

.meta {
  display: flex;
  align-items: center;
  gap: 0.375rem;
  margin-top: 0.25rem;
  font-size: 0.8125rem;
}

.patterns {
  display: flex;
  flex-wrap: wrap;
  gap: 0.25rem;
}

.pattern {
  padding: 0.0625rem 0.3125rem;
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
  font-size: 0.8125rem;
}

.last-run {
  display: flex;
  align-items: center;
  gap: 0.375rem;
  padding: 0;
  background: none;
  border: 0;
  color: inherit;
  font: inherit;
  white-space: nowrap;
  cursor: pointer;
}

.buttons {
  display: flex;
  justify-content: flex-end;
  gap: 0.125rem;
}

@media (max-width: 30rem) {
  .panel-header {
    flex-direction: column;
  }
}
</style>
