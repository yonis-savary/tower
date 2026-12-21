<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Select from 'primevue/select'
import SelectButton from 'primevue/selectbutton'
import { useToast } from 'primevue/usetoast'
import DocPageDialog from './DocPageDialog.vue'
import SprintLinkIcon from './SprintLinkIcon.vue'
import { listDiagrams, listDocPages, type ListDiagramsResponse, type ListDocPagesResponse } from '../client'
import { useTasksStore, type SprintDiagram, type SprintDocPage, type SprintLink } from '../stores/tasks'
import { normalizedUrl, sortedEntries, type SprintEntry } from '../utils/sprintLinks'

const props = defineProps<{ links: SprintLink[]; docPages: SprintDocPage[]; diagrams: SprintDiagram[]; sprint?: number }>()

const { t } = useI18n()
const toast = useToast()
const store = useTasksStore()

const sorted = computed(() => sortedEntries(props.links, props.docPages, props.diagrams))

const visible = ref(false)
const editing = ref<SprintLink | null>(null)
const kind = ref<'url' | 'doc' | 'diagram'>('url')
const kinds = computed(() => [
  { value: 'url', label: t('tasks.links.kindUrl') },
  { value: 'doc', label: t('tasks.links.kindDoc') },
  { value: 'diagram', label: t('tasks.links.kindDiagram') },
])
const form = ref({ url: '', label: '', page: null as number | null, diagram: null as number | null })
const pages = ref<ListDocPagesResponse>([])
const diagrams = ref<ListDiagramsResponse>([])
const reading = ref<SprintDocPage | null>(null)
const saving = ref(false)
const error = ref<string | null>(null)

function edit(link: SprintLink | null) {
  editing.value = link
  kind.value = 'url'
  form.value = { url: link?.url ?? '', label: link?.label ?? '', page: null, diagram: null }
  error.value = null
  visible.value = true
  if (!link) void loadTargets()
}

async function loadTargets() {
  const [docs, drawn] = await Promise.all([listDocPages(), listDiagrams()])
  pages.value = docs.data ?? []
  diagrams.value = drawn.data ?? []
}

async function save() {
  saving.value = true
  error.value = null

  const saved = await saveEntry()
  saving.value = false

  if (saved) visible.value = false
  else error.value = t('tasks.links.saveError')
}

function saveEntry(): Promise<boolean> {
  if (kind.value === 'doc') return store.addDocPage(props.sprint!, form.value.page!)
  if (kind.value === 'diagram') return store.addDiagram(props.sprint!, form.value.diagram!)

  const body = { url: normalizedUrl(form.value.url), label: form.value.label.trim() || null }
  return editing.value ? store.updateLink(editing.value.id, body) : store.addLink(props.sprint!, body)
}

async function remove(entry: SprintEntry) {
  if (!window.confirm(t('tasks.links.removeConfirm', { label: entry.label }))) return
  const removed = await removeEntry(entry)
  if (!removed) toast.add({ severity: 'error', summary: t('tasks.links.saveError'), life: 5000 })
}

function removeEntry(entry: SprintEntry): Promise<boolean> {
  if (entry.kind === 'doc') return store.removeDocPage(entry.docPage.id)
  if (entry.kind === 'diagram') return store.removeDiagram(entry.diagram.id)
  return store.removeLink(entry.link.id)
}
</script>

<template>
  <div v-if="sorted.length || sprint">
    <ul class="sprint-links" :aria-label="t('tasks.links.title')">
      <li v-for="entry in sorted" :key="entry.key" class="sprint-link">
        <a v-if="entry.kind === 'url'" :href="entry.link.url" target="_blank" rel="noopener noreferrer" :title="entry.link.url">
          <SprintLinkIcon :link="entry.link" />
          <span class="label">{{ entry.label }}</span>
        </a>
        <RouterLink v-else-if="entry.kind === 'diagram'" :to="{ name: 'diagram-editor', params: { id: entry.diagram.diagram } }" :title="t('tasks.links.openDiagram')">
          <i class="pi pi-share-alt doc-icon" aria-hidden="true" />
          <span class="label">{{ entry.label }}</span>
        </RouterLink>
        <button v-else type="button" :title="t('tasks.links.openDoc')" @click="reading = entry.docPage">
          <i class="pi pi-book doc-icon" aria-hidden="true" />
          <span class="label">{{ entry.label }}</span>
        </button>
        <template v-if="sprint">
          <Button v-if="entry.kind === 'url'" icon="pi pi-pencil" severity="secondary" text rounded size="small" :aria-label="t('tasks.links.edit')" :title="t('tasks.links.edit')" @click="edit(entry.link)" />
          <Button icon="pi pi-times" severity="secondary" text rounded size="small" :aria-label="t('tasks.links.remove')" :title="t('tasks.links.remove')" @click="remove(entry)" />
        </template>
      </li>
      <li v-if="sprint">
        <Button :label="t('tasks.links.add')" icon="pi pi-link" severity="secondary" text size="small" @click="edit(null)" />
      </li>
    </ul>

    <Dialog v-if="sprint" v-model:visible="visible" modal :header="t(editing ? 'tasks.links.edit' : 'tasks.links.add')" :style="{ width: 'min(30rem, calc(100vw - 2rem))' }">
      <form class="link-form" @submit.prevent="save">
        <Message v-if="error" severity="error" :closable="false">{{ error }}</Message>
        <SelectButton v-if="!editing" v-model="kind" :options="kinds" option-label="label" option-value="value" :allow-empty="false" size="small" />
        <div v-if="kind === 'doc'" class="field">
          <label :for="`link-page-${sprint}`">{{ t('tasks.links.page') }}</label>
          <Select :input-id="`link-page-${sprint}`" v-model="form.page" :options="pages" option-label="title" option-value="id" filter :empty-message="t('tasks.links.noPages')" fluid />
        </div>
        <div v-else-if="kind === 'diagram'" class="field">
          <label :for="`link-diagram-${sprint}`">{{ t('tasks.links.diagram') }}</label>
          <Select :input-id="`link-diagram-${sprint}`" v-model="form.diagram" :options="diagrams" option-label="title" option-value="id" filter :empty-message="t('tasks.links.noDiagrams')" fluid />
        </div>
        <template v-else>
          <div class="field">
            <label :for="`link-url-${sprint}`">{{ t('tasks.links.url') }}</label>
            <InputText :id="`link-url-${sprint}`" v-model="form.url" type="text" inputmode="url" placeholder="https://" maxlength="2000" required autofocus fluid />
          </div>
          <div class="field">
            <label :for="`link-label-${sprint}`">{{ t('tasks.links.label') }}</label>
            <InputText :id="`link-label-${sprint}`" v-model="form.label" maxlength="100" fluid />
            <small>{{ t('tasks.links.labelHint') }}</small>
          </div>
        </template>
        <div class="actions">
          <Button type="submit" :label="t('tasks.save')" :loading="saving" :disabled="(kind === 'doc' && form.page === null) || (kind === 'diagram' && form.diagram === null)" />
        </div>
      </form>
    </Dialog>

    <DocPageDialog v-if="reading" :visible="true" :page="reading.page" :title="reading.title" @update:visible="reading = null" />
  </div>
</template>

<style scoped>
.sprint-links {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 0.25rem;
  margin: 0;
  padding: 0;
  list-style: none;
}

.sprint-link {
  display: flex;
  align-items: center;
  min-width: 0;
}

.sprint-link a,
.sprint-link button {
  display: inline-flex;
  align-items: center;
  gap: 0.375rem;
  min-width: 0;
  color: var(--p-text-color);
  font-size: 0.875rem;
  text-decoration: none;
}

.sprint-link button {
  padding: 0;
  font-family: inherit;
  background: none;
  border: none;
  cursor: pointer;
}

.doc-icon {
  flex: none;
  width: 1rem;
  color: var(--p-primary-color);
  font-size: 0.875rem;
  text-align: center;
}

.sprint-link a:hover .label,
.sprint-link button:hover .label {
  text-decoration: underline;
}

.label {
  overflow: hidden;
  max-width: 16rem;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.link-form,
.field {
  display: flex;
  flex-direction: column;
}

.link-form {
  gap: 1rem;
}

.field {
  gap: 0.375rem;
}

.field small {
  color: var(--p-text-muted-color);
}

.actions {
  display: flex;
  justify-content: flex-end;
}
</style>
