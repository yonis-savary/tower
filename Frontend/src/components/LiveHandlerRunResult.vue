<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import Tag from 'primevue/tag'
import type { GetLiveHandlerRunResponse } from '../client'
import { RUN_SEVERITY } from '../utils/liveHandlers'

defineProps<{ run: GetLiveHandlerRunResponse }>()

const { t, d } = useI18n()
</script>

<template>
  <div class="run-result">
    <div class="run-summary">
      <Tag :value="t(`liveHandlers.status.${run.status}`)" :severity="RUN_SEVERITY[run.status] ?? 'secondary'" />
      <code>{{ run.event }}</code>
      <span class="muted">v{{ run.version }}</span>
      <span v-if="run.exit_code !== null" class="muted">{{ t('liveHandlers.exitCode', { code: run.exit_code }) }}</span>
      <span v-if="run.duration_ms !== null" class="muted">{{ t('liveHandlers.duration', { ms: run.duration_ms }) }}</span>
      <span class="muted">{{ d(new Date(run.created_at), 'short') }}</span>
      <Tag v-if="run.manual" :value="t('liveHandlers.manual')" severity="info" />
    </div>

    <section v-if="run.output" class="run-stream">
      <h4>{{ t('liveHandlers.output') }}</h4>
      <pre>{{ run.output }}</pre>
    </section>
    <section v-if="run.errors" class="run-stream">
      <h4>{{ t('liveHandlers.errors') }}</h4>
      <pre class="errors">{{ run.errors }}</pre>
    </section>
    <section v-if="run.next.length" class="run-stream">
      <h4>{{ run.manual ? t('liveHandlers.nextReported') : t('liveHandlers.nextSent') }}</h4>
      <pre>{{ JSON.stringify(run.next, null, 2) }}</pre>
    </section>
    <p v-if="!run.output && !run.errors && !run.next.length" class="muted">{{ t('liveHandlers.noOutput') }}</p>
  </div>
</template>

<style scoped>
.run-result {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
  min-width: 0;
}

.run-summary {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.5rem;
  font-size: 0.875rem;
}

.muted {
  color: var(--p-text-muted-color);
}

.run-stream h4 {
  margin: 0 0 0.25rem;
  font-size: 0.8125rem;
  font-weight: 600;
  color: var(--p-text-muted-color);
}

.run-stream pre {
  max-height: 18rem;
  margin: 0;
  padding: 0.5rem 0.75rem;
  overflow: auto;
  background: var(--p-content-hover-background);
  border-radius: var(--p-content-border-radius);
  font-size: 0.8125rem;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}

.run-stream pre.errors {
  color: var(--p-red-500);
}
</style>
