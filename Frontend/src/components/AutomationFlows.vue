<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink, useRouter } from 'vue-router'
import Button from 'primevue/button'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import EmptyState from './EmptyState.vue'
import FlowExportDialog from './FlowExportDialog.vue'
import FlowImportDialog from './FlowImportDialog.vue'
import { duplicateFlow } from '../client'
import { useDeviceSocketStore, type WorkspaceSignal } from '../stores/deviceSocket'
import { useWorkspaceStore } from '../stores/workspace'
import { STARTER_GRAPH, createFlow, deleteFlow, listFlows, type FlowSummary } from '../utils/flows'

const NAME_LENGTH = 100

const { t, d } = useI18n()
const router = useRouter()
const workspace = useWorkspaceStore()
const socket = useDeviceSocketStore()

const flows = ref<FlowSummary[]>([])
const loaded = ref(false)
const error = ref<string | null>(null)
const creating = ref(false)
const duplicating = ref<number | null>(null)
const exported = ref<FlowSummary | null>(null)
const importing = ref(false)

async function load() {
  error.value = null
  const { data } = await listFlows()
  loaded.value = true
  if (data) flows.value = data
  else error.value = t('flows.loadError')
}

watch(() => workspace.current?.id, (id) => { if (id) void load() }, { immediate: true })

const stopListening = socket.onSignal((signal: WorkspaceSignal) => {
  if (signal.type === 'history.created' && signal.history_type.startsWith('flow.')) void load()
})
onBeforeUnmount(stopListening)

async function create() {
  creating.value = true
  const { data, error: refusal } = await createFlow({ name: t('flows.newName'), graph: JSON.stringify(STARTER_GRAPH), enabled: true, private: false })
  creating.value = false
  if (!data) {
    error.value = refusal?.error ?? t('flows.saveError')
    return
  }

  void router.push({ name: 'flow-editor', params: { id: data.id } })
}

async function duplicate(flow: FlowSummary) {
  duplicating.value = flow.id
  const suffix = t('flows.share.copySuffix')
  const name = flow.name.slice(0, NAME_LENGTH - suffix.length) + suffix
  const { data, error: refusal } = await duplicateFlow({ path: { flow: flow.id }, body: { name } })
  duplicating.value = null
  if (!data) {
    error.value = refusal?.error ?? t('flows.share.duplicateError')
    return
  }

  await load()
}

function openImported(id: number) {
  void router.push({ name: 'flow-editor', params: { id } })
}

async function remove(flow: FlowSummary) {
  if (!window.confirm(t('flows.deleteConfirm', { name: flow.name }))) return
  const { error: refusal } = await deleteFlow(flow.id)
  if (refusal) error.value = refusal.error ?? t('flows.deleteError')
  else flows.value = flows.value.filter(({ id }) => id !== flow.id)
}
</script>

<template>
  <div class="flows">
    <div class="flows-intro">
      <p>{{ t('flows.description') }}</p>
      <div class="flows-actions">
        <Button icon="pi pi-download" :label="t('flows.share.import')" severity="secondary" @click="importing = true" />
        <Button icon="pi pi-plus" :label="t('flows.new')" :loading="creating" @click="create" />
      </div>
    </div>

    <Message v-if="error" severity="error" :closable="false">{{ error }}</Message>

    <EmptyState v-if="loaded && flows.length === 0" icon="pi pi-sitemap" :title="t('flows.emptyTitle')" :hint="t('flows.emptyHint')" />

    <ul v-else class="flows-list">
      <li v-for="flow in flows" :key="flow.id" class="flows-item">
        <RouterLink :to="{ name: 'flow-editor', params: { id: flow.id } }" class="flows-link">
          <i
            :class="['pi', flow.last_run?.status === 'failed' ? 'pi-times-circle run-failed' : flow.last_run ? 'pi-check-circle run-ok' : 'pi-circle']"
            aria-hidden="true"
          />
          <span class="flows-name">{{ flow.name }}</span>
          <i v-if="flow.private" class="pi pi-lock flows-private" :title="t('flows.private')" :aria-label="t('flows.private')" />
          <Tag v-if="!flow.enabled" :value="t('flows.paused')" severity="secondary" />
          <span class="flows-listen">
            <Tag v-for="pattern in flow.listen" :key="pattern" :value="pattern" severity="info" />
          </span>
          <span class="flows-date">{{ flow.last_run ? t('flows.lastRun', { date: d(new Date(flow.last_run.created_at), 'short') }) : t('flows.neverRun') }}</span>
        </RouterLink>
        <Button
          icon="pi pi-copy"
          severity="secondary"
          text
          rounded
          :loading="duplicating === flow.id"
          :aria-label="t('flows.share.duplicate')"
          :title="t('flows.share.duplicateHint')"
          @click="duplicate(flow)"
        />
        <Button icon="pi pi-upload" severity="secondary" text rounded :aria-label="t('flows.share.export')" :title="t('flows.share.export')" @click="exported = flow" />
        <Button icon="pi pi-trash" severity="danger" text rounded :aria-label="t('flows.delete')" @click="remove(flow)" />
      </li>
    </ul>

    <FlowExportDialog :flow="exported" @close="exported = null" />
    <FlowImportDialog v-model:visible="importing" @imported="openImported" />
  </div>
</template>

<style scoped>
.flows {
  display: flex;
  flex-direction: column;
  gap: 1rem;
}

.flows-intro {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 1rem;
}

.flows-actions {
  display: flex;
  flex: none;
  gap: 0.5rem;
}

.flows-intro p {
  margin: 0;
  max-width: 48rem;
  color: var(--p-text-muted-color);
}

.flows-list {
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
  margin: 0;
  padding: 0;
  list-style: none;
}

.flows-item {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
  background: var(--p-content-background);
}

.flows-link {
  display: flex;
  flex: 1;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.625rem;
  min-width: 0;
  padding: 0.75rem 1rem;
  color: var(--p-text-color);
  text-decoration: none;
}

.flows-link:hover .flows-name {
  text-decoration: underline;
}

.flows-name {
  font-weight: 600;
}

.flows-listen {
  display: inline-flex;
  flex-wrap: wrap;
  gap: 0.25rem;
}

.flows-date {
  margin-left: auto;
  color: var(--p-text-muted-color);
  font-size: 0.875rem;
}

.flows-private {
  color: var(--p-text-muted-color);
}

.run-ok { color: var(--p-green-500); }
.run-failed { color: var(--p-red-500); }
</style>
