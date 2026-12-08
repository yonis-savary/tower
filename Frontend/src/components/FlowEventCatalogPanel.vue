<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import InputText from 'primevue/inputtext'
import { SUGGESTION_SOURCES, useEventSuggestionsStore, type SuggestionSource } from '../stores/eventSuggestions'
import { useWorkspaceStore } from '../stores/workspace'
import { TOWER_EVENT_TYPES, sectionOf } from '../utils/eventTypes'
import { historyLabel } from '../utils/historyLine'
import { exampleOf } from '../utils/eventExamples'
import CodeBlock from './CodeBlock.vue'

type Entry = { type: string; label: string | null; sources: ('tower' | SuggestionSource)[]; example: string | null }

const { t, te } = useI18n()
const workspace = useWorkspaceStore()
const store = useEventSuggestionsStore()

const query = ref('')
const copied = ref<string | null>(null)
const opened = ref<string | null>(null)

onMounted(() => void store.load())
watch(() => workspace.current?.id, () => void store.load())

/** Every event type of the workspace, those of Tower included, once each and from A to Z */
const entries = computed<Entry[]>(() => {
  const byType = new Map<string, Entry>()
  const add = (type: string, source: Entry['sources'][number]) => {
    const entry = byType.get(type) ?? { type, label: null, sources: [], example: exampleOf(type) }
    if (!entry.sources.includes(source)) entry.sources.push(source)
    byType.set(type, entry)
  }

  for (const type of TOWER_EVENT_TYPES) {
    const section = sectionOf(type)
    if (!section || workspace.hasSection(section)) add(type, 'tower')
  }
  for (const source of SUGGESTION_SOURCES) for (const type of store.bySource[source] ?? []) add(type, source)

  return [...byType.values()]
    .map((entry) => {
      const label = historyLabel({ t, te }, entry.type)
      return { ...entry, label: label === entry.type ? null : label }
    })
    .sort((a, b) => a.type.localeCompare(b.type))
})

const shown = computed(() => {
  const search = query.value.trim().toLowerCase()
  return search ? entries.value.filter(({ type, label }) => type.toLowerCase().includes(search) || !!label?.toLowerCase().includes(search)) : entries.value
})

function toggle(type: string) {
  opened.value = opened.value === type ? null : type
}

async function copy(type: string) {
  await navigator.clipboard.writeText(type)
  copied.value = type
  setTimeout(() => {
    if (copied.value === type) copied.value = null
  }, 1500)
}
</script>

<template>
  <section class="flow-catalog">
    <InputText v-model="query" size="small" :placeholder="t('flows.catalog.search')" :aria-label="t('flows.catalog.search')" fluid />
    <p class="flow-catalog-hint">{{ t('flows.catalog.hint', { count: entries.length }) }}</p>
    <p v-if="shown.length === 0" class="flow-catalog-hint">{{ t('flows.catalog.empty') }}</p>
    <ul>
      <li v-for="entry in shown" :key="entry.type">
        <div class="flow-catalog-entry">
          <button
            type="button"
            class="flow-catalog-main"
            :disabled="!entry.example"
            :aria-expanded="entry.example ? opened === entry.type : undefined"
            :title="entry.example ? t('flows.catalog.example') : t('flows.catalog.noExample')"
            @click="toggle(entry.type)"
          >
            <span class="flow-catalog-type">
              <i v-if="entry.example" :class="['pi', opened === entry.type ? 'pi-chevron-down' : 'pi-chevron-right']" aria-hidden="true" />
              <code>{{ entry.type }}</code>
            </span>
            <span v-if="entry.label" class="flow-catalog-label">{{ entry.label }}</span>
            <span class="flow-catalog-sources">
              <span v-for="source in entry.sources" :key="source" :class="['flow-catalog-source', source]">{{ t(`eventSuggestions.${source}`) }}</span>
            </span>
          </button>
          <button type="button" class="card-action flow-catalog-copy" :aria-label="t('flows.catalog.copy')" :title="t('flows.catalog.copy')" @click="copy(entry.type)">
            <i :class="['pi', copied === entry.type ? 'pi-check' : 'pi-copy']" aria-hidden="true" />
          </button>
        </div>
        <CodeBlock v-if="entry.example && opened === entry.type" :code="entry.example" language="json" filename="payload" class="flow-catalog-example" />
      </li>
    </ul>
  </section>
</template>

<style scoped>
.flow-catalog {
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
}

.flow-catalog-hint {
  margin: 0;
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
}

ul {
  display: flex;
  flex-direction: column;
  gap: 0.125rem;
  margin: 0;
  padding: 0;
  list-style: none;
}

.flow-catalog-entry {
  position: relative;
}

.flow-catalog-main {
  display: flex;
  flex-direction: column;
  gap: 0.125rem;
  width: 100%;
  padding: 0.375rem 2rem 0.375rem 0.5rem;
  border: 0;
  border-radius: var(--p-content-border-radius);
  background: none;
  color: inherit;
  font: inherit;
  text-align: left;
  cursor: pointer;
}

.flow-catalog-main:disabled {
  cursor: default;
}

.flow-catalog-main:hover {
  background: var(--p-content-hover-background);
}

.flow-catalog-copy {
  position: absolute;
  top: 0.25rem;
  right: 0.25rem;
}

.flow-catalog-example {
  margin: 0.25rem 0 0.5rem;
}

.flow-catalog-type {
  display: flex;
  align-items: center;
  gap: 0.375rem;
  font-size: 0.8125rem;
  word-break: break-all;
}

.flow-catalog-type .pi {
  color: var(--p-text-muted-color);
  font-size: 0.625rem;
}

.flow-catalog-label {
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
}

.flow-catalog-sources {
  display: flex;
  flex-wrap: wrap;
  gap: 0.25rem;
}

.flow-catalog-source {
  padding: 0 0.375rem;
  border-radius: 999px;
  background: var(--p-content-hover-background);
  color: var(--p-text-muted-color);
  font-size: 0.6875rem;
}

.flow-catalog-source.tower {
  background: color-mix(in srgb, var(--p-primary-color) 15%, transparent);
  color: var(--p-primary-color);
}
</style>
