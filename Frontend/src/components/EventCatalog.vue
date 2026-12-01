<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Checkbox from 'primevue/checkbox'
import InputText from 'primevue/inputtext'
import Tag from 'primevue/tag'
import { useDeviceSocketStore, type WorkspaceSignal } from '../stores/deviceSocket'
import { SUGGESTION_SOURCES, useEventSuggestionsStore } from '../stores/eventSuggestions'
import { useWorkspaceStore } from '../stores/workspace'
import { TOWER_EVENT_TYPES, sectionOf } from '../utils/eventTypes'
import { historyLabel } from '../utils/historyLine'

type Entry = { type: string; label: string | null; sources: string[] }

const { t, te } = useI18n()
const workspace = useWorkspaceStore()
const store = useEventSuggestionsStore()
const socket = useDeviceSocketStore()

const filter = ref('')
const hideTowerOnly = ref(true)

onMounted(() => void store.load())
watch(() => workspace.current?.id, () => void store.load())

// What declares an event type changed : a webhook, a schedule, a quick action, a configuration, a live handler or a launched event
const stopListening = socket.onSignal((signal: WorkspaceSignal) => {
  if (signal.type === 'history.created' && /^(webhook|schedule|key|live_handler|event)\./.test(signal.history_type)) void store.load()
})
onBeforeUnmount(stopListening)

const entries = computed<Entry[]>(() => {
  const sourcesByType = new Map<string, string[]>()
  const add = (type: string, source: string) => sourcesByType.set(type, [...new Set([...(sourcesByType.get(type) ?? []), source])])

  for (const type of TOWER_EVENT_TYPES) {
    const section = sectionOf(type)
    if (!section || workspace.hasSection(section)) add(type, 'tower')
  }
  for (const source of SUGGESTION_SOURCES)
    for (const type of store.bySource[source] ?? []) add(type, source)

  return [...sourcesByType.entries()]
    .map(([type, sources]) => {
      const label = historyLabel({ t, te }, type)
      return { type, label: label === type ? null : label, sources }
    })
    .sort((a, b) => a.type.localeCompare(b.type))
})

const shown = computed(() => {
  const search = filter.value.trim().toLowerCase()
  return entries.value
    .filter(({ sources }) => !hideTowerOnly.value || sources.some((source) => source !== 'tower'))
    .filter(({ type, label }) => !search || type.includes(search) || label?.toLowerCase().includes(search))
})
</script>

<template>
  <section class="panel catalog">
    <header class="panel-header">
      <div>
        <h2>{{ t('events.catalog.title') }}</h2>
        <p class="description">{{ t('events.catalog.description', { count: entries.length }) }}</p>
      </div>
      <div class="controls">
        <InputText v-model="filter" class="filter" :placeholder="t('events.catalog.filter')" :aria-label="t('events.catalog.filter')" size="small" />
        <label class="tower-only">
          <Checkbox v-model="hideTowerOnly" binary input-id="catalog-hide-tower" />
          <span>{{ t('events.catalog.hideTowerOnly') }}</span>
        </label>
      </div>
    </header>

    <p v-if="!shown.length" class="description">{{ hideTowerOnly && !filter.trim() ? t('events.catalog.emptyWithoutTower') : t('events.catalog.empty') }}</p>
    <div v-else class="table-wrapper">
      <table class="list">
        <thead>
          <tr>
            <th>{{ t('events.catalog.type') }}</th>
            <th>{{ t('events.catalog.meaning') }}</th>
            <th>{{ t('events.catalog.sources') }}</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="entry in shown" :key="entry.type">
            <td><code>{{ entry.type }}</code></td>
            <td :class="{ muted: !entry.label }">{{ entry.label ?? '—' }}</td>
            <td>
              <span class="sources">
                <Tag v-for="source in entry.sources" :key="source" :value="t(`eventSuggestions.${source}`)" :severity="source === 'tower' ? 'info' : 'secondary'" />
              </span>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </section>
</template>

<style scoped>
.catalog {
  max-width: 72rem;
  margin-top: 1.25rem;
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
  margin-bottom: 0.75rem;
}

.panel-header h2 {
  margin: 0 0 0.25rem;
  font-size: 1.0625rem;
  font-weight: 600;
}

.description,
.muted {
  margin: 0;
  color: var(--p-text-muted-color);
}

.controls {
  display: flex;
  flex: none;
  flex-direction: column;
  align-items: flex-end;
  gap: 0.5rem;
}

.filter {
  width: 14rem;
}

.tower-only {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  font-size: 0.875rem;
  cursor: pointer;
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

.sources {
  display: flex;
  flex-wrap: wrap;
  gap: 0.25rem;
}

@media (max-width: 40rem) {
  .panel-header {
    flex-direction: column;
  }

  .controls {
    align-items: stretch;
  }

  .filter {
    width: 100%;
  }
}
</style>
