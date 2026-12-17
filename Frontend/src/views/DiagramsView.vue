<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink, useRouter } from 'vue-router'
import Button from 'primevue/button'
import IconField from 'primevue/iconfield'
import InputIcon from 'primevue/inputicon'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import EmptyState from '../components/EmptyState.vue'
import PageTitle from '../components/PageTitle.vue'
import { createDiagram, deleteDiagram, listDiagrams, type ListDiagramsResponse } from '../client'
import { useAuthStore } from '../stores/auth'
import { useDeviceSocketStore, type WorkspaceSignal } from '../stores/deviceSocket'
import { useWorkspaceStore } from '../stores/workspace'

const { t, d } = useI18n()
const router = useRouter()
const auth = useAuthStore()
const workspace = useWorkspaceStore()
const socket = useDeviceSocketStore()

const diagrams = ref<ListDiagramsResponse>([])
const loaded = ref(false)
const error = ref<string | null>(null)
const creating = ref(false)
const search = ref('')

const shown = computed(() => {
  const words = search.value.trim().toLowerCase()
  return words ? diagrams.value.filter(({ title }) => title.toLowerCase().includes(words)) : diagrams.value
})

async function load() {
  error.value = null
  const { data } = await listDiagrams()
  loaded.value = true
  if (data) diagrams.value = data
  else error.value = t('diagrams.loadError')
}

watch(() => workspace.current?.id, (id) => { if (id) void load() }, { immediate: true })

const stopListening = socket.onSignal((signal: WorkspaceSignal) => {
  if (signal.type === 'history.created' && signal.history_type.startsWith('diagram.')) void load()
})
onBeforeUnmount(stopListening)

async function create() {
  creating.value = true
  const { data, error: refusal } = await createDiagram({ body: { title: t('diagrams.newTitle') } })
  creating.value = false
  if (!data) {
    error.value = (refusal as { error?: string } | undefined)?.error ?? t('diagrams.saveError')
    return
  }

  void router.push({ name: 'diagram-editor', params: { id: data.id } })
}

// The member who created it, or the author of the workspace
const canDelete = (diagram: ListDiagramsResponse[number]) => diagram.created_by === auth.user?.id || workspace.current?.author === auth.user?.id

async function remove(diagram: ListDiagramsResponse[number]) {
  if (!window.confirm(t('diagrams.deleteConfirm', { title: diagram.title }))) return
  const { error: refusal } = await deleteDiagram({ path: { diagram: diagram.id } })
  if (refusal) error.value = (refusal as { error?: string }).error ?? t('diagrams.deleteError')
  else diagrams.value = diagrams.value.filter(({ id }) => id !== diagram.id)
}
</script>

<template>
  <PageTitle icon="pi pi-share-alt" :label="t('diagrams.title')" />

  <div class="page-section diagrams">
    <div class="diagrams-intro">
      <p>{{ t('diagrams.description') }}</p>
      <div class="diagrams-actions">
        <IconField v-if="diagrams.length > 0">
          <InputIcon class="pi pi-search" />
          <InputText v-model="search" :placeholder="t('diagrams.search')" :aria-label="t('diagrams.search')" />
        </IconField>
        <Button icon="pi pi-plus" :label="t('diagrams.new')" :loading="creating" @click="create" />
      </div>
    </div>

    <Message v-if="error" severity="error" :closable="false">{{ error }}</Message>

    <EmptyState v-if="loaded && diagrams.length === 0" icon="pi pi-share-alt" :title="t('diagrams.emptyTitle')" :hint="t('diagrams.emptyHint')" />
    <p v-else-if="loaded && shown.length === 0" class="diagrams-none">{{ t('diagrams.noMatch') }}</p>

    <ul v-else class="diagrams-list">
      <li v-for="diagram in shown" :key="diagram.id" class="diagrams-item">
        <RouterLink :to="{ name: 'diagram-editor', params: { id: diagram.id } }" class="diagrams-link">
          <i class="pi pi-share-alt" aria-hidden="true" />
          <span class="diagrams-name">{{ diagram.title }}</span>
          <span class="diagrams-date">
            {{ t('diagrams.updated', { author: diagram.updated_by ?? t('diagrams.unknownAuthor'), date: d(new Date(diagram.updated_at), 'short'), version: diagram.version }) }}
          </span>
        </RouterLink>
        <Button v-if="canDelete(diagram)" icon="pi pi-trash" severity="danger" text rounded :aria-label="t('diagrams.delete')" :title="t('diagrams.delete')" @click="remove(diagram)" />
      </li>
    </ul>
  </div>
</template>

<style scoped>
.diagrams {
  display: flex;
  flex-direction: column;
  gap: 1rem;
}

.diagrams-intro {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-start;
  justify-content: space-between;
  gap: 1rem;
}

.diagrams-intro p {
  margin: 0;
  max-width: 48rem;
  color: var(--p-text-muted-color);
}

.diagrams-actions {
  display: flex;
  flex: none;
  gap: 0.5rem;
}

.diagrams-none {
  margin: 0;
  color: var(--p-text-muted-color);
}

.diagrams-list {
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
  margin: 0;
  padding: 0;
  list-style: none;
}

.diagrams-item {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
  background: var(--p-content-background);
}

.diagrams-link {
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

.diagrams-link:hover .diagrams-name {
  text-decoration: underline;
}

.diagrams-name {
  font-weight: 600;
}

.diagrams-date {
  margin-left: auto;
  color: var(--p-text-muted-color);
  font-size: 0.875rem;
}
</style>
