<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import {
  getLiveHandlerVersion,
  listLiveHandlerVersions,
  restoreLiveHandlerVersion,
  type GetLiveHandlerVersionResponse,
  type ListLiveHandlerVersionsResponse,
  type ListLiveHandlersResponse,
} from '../client'
import CodeBlock from './CodeBlock.vue'

const visible = defineModel<boolean>('visible', { required: true })
const props = defineProps<{ handler: ListLiveHandlersResponse[number] | null }>()
const emit = defineEmits<{ restored: [] }>()

const { t, d } = useI18n()

const versions = ref<ListLiveHandlerVersionsResponse>([])
const opened = ref<GetLiveHandlerVersionResponse | null>(null)
const error = ref<string | null>(null)
const restoring = ref(false)

async function load() {
  const handler = props.handler
  if (!handler) return
  error.value = null
  const { data } = await listLiveHandlerVersions({ path: { handler: handler.id } })
  if (data) versions.value = data
  else error.value = t('liveHandlers.versions.loadError')
}

async function open(version: number) {
  if (opened.value?.version === version) {
    opened.value = null
    return
  }
  const { data } = await getLiveHandlerVersion({ path: { handler: props.handler!.id, version } })
  opened.value = data ?? null
}

async function restore(version: number) {
  if (!window.confirm(t('liveHandlers.versions.restoreConfirm', { version }))) return

  restoring.value = true
  const { data } = await restoreLiveHandlerVersion({ path: { handler: props.handler!.id, version } })
  restoring.value = false
  if (!data) {
    error.value = t('liveHandlers.versions.restoreError')
    return
  }
  opened.value = null
  await load()
  emit('restored')
}

watch(visible, (shown) => {
  if (!shown) return
  opened.value = null
  void load()
})
</script>

<template>
  <Dialog
    v-model:visible="visible"
    modal
    :header="t('liveHandlers.versions.title', { name: handler?.name ?? '' })"
    :style="{ width: '52rem', maxWidth: 'calc(100vw - 2rem)' }"
  >
    <Message v-if="error" severity="error" :closable="false">{{ error }}</Message>

    <ul class="versions">
      <li v-for="(version, index) in versions" :key="version.version" class="version">
        <div class="version-line">
          <button type="button" class="version-toggle" :aria-expanded="opened?.version === version.version" @click="open(version.version)">
            <strong>v{{ version.version }}</strong>
            <span>{{ version.name }}</span>
            <Tag :value="version.language === 'json' ? 'HandlerJSON' : 'Python'" severity="secondary" />
            <Tag v-if="version.origin === 'mcp'" :value="t('liveHandlers.versions.byAgent')" severity="info" />
            <Tag v-if="index === 0" :value="t('liveHandlers.versions.current')" severity="success" />
            <span class="muted">{{ d(new Date(version.created_at), 'short') }}</span>
          </button>
          <Button
            v-if="index > 0"
            icon="pi pi-replay"
            :label="t('liveHandlers.versions.restore')"
            severity="secondary"
            text
            size="small"
            :loading="restoring"
            @click="restore(version.version)"
          />
        </div>
        <div v-if="opened?.version === version.version" class="version-detail">
          <p class="muted">{{ t('liveHandlers.versions.listen', { patterns: opened.listen.join(' ') }) }}</p>
          <CodeBlock :code="opened.source" :language="opened.language === 'json' ? 'json' : 'python'" />
          <CodeBlock v-if="opened.language === 'python'" :code="JSON.stringify(opened.config, null, 4)" language="json" :filename="t('liveHandlers.form.config')" />
        </div>
      </li>
    </ul>
  </Dialog>
</template>

<style scoped>
.versions {
  display: flex;
  flex-direction: column;
  margin: 0;
  padding: 0;
  list-style: none;
}

.version {
  border-bottom: 1px solid var(--p-content-border-color);
}

.version:last-child {
  border-bottom: 0;
}

.version-line {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.5rem;
}

.version-toggle {
  display: flex;
  flex: 1;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.5rem;
  min-width: 0;
  padding: 0.5rem 0.25rem;
  background: none;
  border: 0;
  color: inherit;
  font: inherit;
  font-size: 0.875rem;
  text-align: left;
  cursor: pointer;
}

.version-toggle:hover {
  background: var(--p-content-hover-background);
}

.muted {
  margin: 0;
  color: var(--p-text-muted-color);
}

.version-detail {
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
  padding: 0.25rem 0.25rem 1rem;
}
</style>
