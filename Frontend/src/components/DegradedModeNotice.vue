<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Tooltip from 'primevue/tooltip'
import { getRelease, type GetReleaseResponse } from '../client'

const vTooltip = Tooltip
const { t, d } = useI18n()

const release = ref<GetReleaseResponse>()
const explanation = computed(() => t('degradedMode.explanation', {
  since: release.value?.since ? d(new Date(release.value.since), 'short') : '',
  failing: release.value?.failing ?? '',
}))

onMounted(async () => {
  const { data } = await getRelease()
  release.value = data
})
</script>

<template>
  <div
    v-if="release?.degraded"
    v-tooltip.right="{ value: explanation, class: 'degraded-mode-tooltip' }"
    class="degraded-mode"
    role="status"
    tabindex="0"
  >
    <i class="pi pi-exclamation-triangle" aria-hidden="true" />
    <span>{{ t('degradedMode.label') }}</span>
  </div>
</template>

<style scoped>
.degraded-mode {
  display: flex;
  align-items: center;
  gap: 0.75rem;
  padding: 0.625rem 0.75rem;
  border: 1px solid light-dark(var(--p-orange-200), var(--p-orange-800));
  border-radius: var(--p-content-border-radius);
  background: light-dark(var(--p-orange-50), color-mix(in srgb, var(--p-orange-500) 16%, transparent));
  color: light-dark(var(--p-orange-700), var(--p-orange-200));
  font-weight: 600;
  cursor: help;
}

.degraded-mode:focus-visible {
  outline: 2px solid var(--p-primary-color);
  outline-offset: -2px;
}
</style>

<style>
/* The tooltip is appended to the body, out of reach of the scoped styles */
.p-tooltip.degraded-mode-tooltip {
  max-width: min(24rem, calc(100vw - 2rem));
}
</style>
