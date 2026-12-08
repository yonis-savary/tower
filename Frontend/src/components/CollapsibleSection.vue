<script setup lang="ts">
import { computed, useId } from 'vue'
import { storedFlag } from '../utils/storedFlag'

// `storageKey` keeps the section open or closed from one visit to the next
const props = defineProps<{ title: string; icon: string; storageKey: string; count?: number }>()

const closed = storedFlag(computed(() => `tower.collapsed.${props.storageKey}`))
const bodyId = useId()
</script>

<template>
  <section class="collapsible">
    <header class="collapsible-header">
      <button type="button" class="collapsible-toggle" :aria-expanded="!closed" :aria-controls="bodyId" @click="closed = !closed">
        <i :class="['pi', closed ? 'pi-chevron-right' : 'pi-chevron-down', 'collapsible-chevron']" aria-hidden="true" />
        <i :class="icon" aria-hidden="true" />
        <span class="collapsible-title">{{ title }}</span>
        <span v-if="count" class="collapsible-count">{{ count }}</span>
      </button>
      <slot v-if="!closed" name="actions" />
    </header>
    <div v-show="!closed" :id="bodyId" class="collapsible-body">
      <slot />
    </div>
  </section>
</template>

<style scoped>
.collapsible {
  display: flex;
  flex-direction: column;
  gap: 0.375rem;
}

.collapsible-header {
  display: flex;
  align-items: center;
  gap: 0.25rem;
}

.collapsible-toggle {
  display: flex;
  flex: 1;
  align-items: center;
  gap: 0.5rem;
  min-width: 0;
  padding: 0.375rem 0.5rem;
  border: 0;
  border-radius: var(--p-content-border-radius);
  background: none;
  color: var(--p-text-color);
  font: inherit;
  font-size: 0.875rem;
  font-weight: 600;
  cursor: pointer;
}

.collapsible-toggle:hover {
  background: var(--p-content-hover-background);
}

.collapsible-chevron {
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
}

.collapsible-title {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.collapsible-count {
  padding: 0 0.375rem;
  border-radius: 1rem;
  background: var(--p-content-hover-background);
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
  font-weight: 500;
}

.collapsible-body {
  display: flex;
  flex-direction: column;
  gap: 0.375rem;
  padding: 0 0.25rem;
}
</style>
