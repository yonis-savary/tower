<script setup lang="ts">
import { useId } from 'vue'

// The parent opens one section at a time: in a column of bounded height, the open one takes what the headers leave
defineProps<{ title: string; icon: string; open: boolean; count?: number }>()
const emit = defineEmits<{ toggle: [] }>()

const bodyId = useId()
</script>

<template>
  <section :class="['collapsible', { open }]">
    <header class="collapsible-header">
      <button type="button" class="collapsible-toggle" :aria-expanded="open" :aria-controls="bodyId" @click="emit('toggle')">
        <i :class="['pi', open ? 'pi-chevron-down' : 'pi-chevron-right', 'collapsible-chevron']" aria-hidden="true" />
        <i :class="icon" aria-hidden="true" />
        <span class="collapsible-title">{{ title }}</span>
        <span v-if="count" class="collapsible-count">{{ count }}</span>
      </button>
      <slot v-if="open" name="actions" />
    </header>
    <div v-show="open" :id="bodyId" class="collapsible-body">
      <slot />
    </div>
  </section>
</template>

<style scoped>
.collapsible {
  display: flex;
  flex: none;
  flex-direction: column;
  min-height: 0;
  border-top: 1px solid var(--p-content-border-color);
}

.collapsible.open {
  flex: 1;
}

.collapsible-header {
  display: flex;
  flex: none;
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
  font-size: 0.8125rem;
  font-weight: 600;
  text-transform: uppercase;
  letter-spacing: 0.03em;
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
  text-transform: none;
}

.collapsible-body {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 0.375rem;
  min-height: 0;
  padding: 0.25rem 0.25rem 0.5rem;
  overflow-y: auto;
}
</style>
