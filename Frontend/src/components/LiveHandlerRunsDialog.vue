<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Message from 'primevue/message'
import Select from 'primevue/select'
import Tag from 'primevue/tag'
import {
  getLiveHandlerRun,
  listLiveHandlerRuns,
  type GetLiveHandlerRunResponse,
  type ListLiveHandlerRunsData,
  type ListLiveHandlerRunsResponse,
  type ListLiveHandlersResponse,
} from '../client'
import LiveHandlerRunResult from './LiveHandlerRunResult.vue'
import { useDeviceSocketStore, type WorkspaceSignal } from '../stores/deviceSocket'
import { RUN_SEVERITY, RUN_STATUSES } from '../utils/liveHandlers'

const PAGE_SIZE = 50

type RunStatus = NonNullable<NonNullable<ListLiveHandlerRunsData['query']>['status']>

const visible = defineModel<boolean>('visible', { required: true })
const props = defineProps<{ handler: ListLiveHandlersResponse[number] | null }>()

const { t, d } = useI18n()
const socket = useDeviceSocketStore()

const runs = ref<ListLiveHandlerRunsResponse>([])
const status = ref<RunStatus | null>(null)
const loading = ref(false)
const hasMore = ref(false)
const error = ref<string | null>(null)
const opened = ref<GetLiveHandlerRunResponse | null>(null)

const statusOptions = (RUN_STATUSES as RunStatus[]).map((value) => ({ value, label: t(`liveHandlers.status.${value}`) }))

async function load(more = false) {
  const handler = props.handler
  if (!handler) return

  loading.value = true
  error.value = null
  const before = more ? runs.value.at(-1)?.id : undefined
  const { data } = await listLiveHandlerRuns({ path: { handler: handler.id }, query: { before, status: status.value ?? undefined } })
  loading.value = false

  if (!data) {
    error.value = t('liveHandlers.runs.loadError')
    return
  }
  runs.value = more ? [...runs.value, ...data] : data
  hasMore.value = data.length === PAGE_SIZE
}

async function open(run: ListLiveHandlerRunsResponse[number]) {
  if (opened.value?.id === run.id) {
    opened.value = null
    return
  }
  const { data } = await getLiveHandlerRun({ path: { handler: props.handler!.id, run: run.id } })
  opened.value = data ?? null
}

watch(visible, (shown) => {
  if (!shown) return
  status.value = null
  opened.value = null
  void load()
})

watch(status, () => {
  if (visible.value) void load()
})

const stopListening = socket.onSignal((signal: WorkspaceSignal) => {
  if (visible.value && signal.type === 'live_handler.ran' && signal.handler === props.handler?.id) void load()
})
onBeforeUnmount(stopListening)
</script>

<template>
  <Dialog
    v-model:visible="visible"
    modal
    :header="t('liveHandlers.runs.title', { name: handler?.name ?? '' })"
    :style="{ width: '56rem', maxWidth: 'calc(100vw - 2rem)' }"
  >
    <div class="toolbar">
      <Select v-model="status" :options="statusOptions" option-label="label" option-value="value" :placeholder="t('liveHandlers.runs.allStatuses')" show-clear :aria-label="t('liveHandlers.runs.filter')" />
      <Button icon="pi pi-refresh" severity="secondary" text :aria-label="t('liveHandlers.runs.refresh')" :title="t('liveHandlers.runs.refresh')" :loading="loading" @click="load()" />
    </div>

    <Message v-if="error" severity="error" :closable="false">{{ error }}</Message>
    <p v-else-if="!loading && !runs.length" class="muted">{{ t('liveHandlers.runs.empty') }}</p>

    <ul class="runs">
      <li v-for="run in runs" :key="run.id" class="run" :class="{ open: opened?.id === run.id }">
        <button type="button" class="run-line" :aria-expanded="opened?.id === run.id" @click="open(run)">
          <Tag :value="t(`liveHandlers.status.${run.status}`)" :severity="RUN_SEVERITY[run.status] ?? 'secondary'" />
          <code class="event">{{ run.event }}</code>
          <Tag v-if="run.manual" :value="t('liveHandlers.manual')" severity="info" />
          <span class="preview">{{ run.errors_preview || run.output_preview }}</span>
          <span class="muted date">{{ d(new Date(run.created_at), 'short') }}</span>
        </button>
        <LiveHandlerRunResult v-if="opened?.id === run.id" :run="opened" class="detail" />
      </li>
    </ul>

    <Button v-if="hasMore" class="more" :label="t('liveHandlers.runs.more')" severity="secondary" text :loading="loading" @click="load(true)" />
  </Dialog>
</template>

<style scoped>
.toolbar {
  display: flex;
  justify-content: space-between;
  gap: 0.5rem;
  margin-bottom: 0.75rem;
}

.muted {
  color: var(--p-text-muted-color);
}

.runs {
  display: flex;
  flex-direction: column;
  margin: 0;
  padding: 0;
  list-style: none;
}

.run {
  border-bottom: 1px solid var(--p-content-border-color);
}

.run:last-child {
  border-bottom: 0;
}

.run-line {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  width: 100%;
  padding: 0.5rem 0.25rem;
  background: none;
  border: 0;
  color: inherit;
  font: inherit;
  font-size: 0.875rem;
  text-align: left;
  cursor: pointer;
}

.run-line:hover {
  background: var(--p-content-hover-background);
}

.event {
  flex: none;
}

.preview {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  color: var(--p-text-muted-color);
  font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
  font-size: 0.75rem;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.date {
  flex: none;
  font-size: 0.8125rem;
}

.detail {
  padding: 0.5rem 0.25rem 1rem;
}

.more {
  display: block;
  margin: 0.75rem auto 0;
}
</style>
