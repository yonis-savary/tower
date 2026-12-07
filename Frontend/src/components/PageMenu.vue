<script setup lang="ts" generic="T extends string">
import Badge from 'primevue/badge'
import AppIcon from './AppIcon.vue'
import PageMenuPortal from './PageMenuPortal.vue'

defineProps<{ items: { value: T; icon: string; label: string; count?: number; group?: string }[]; label: string }>()
const selected = defineModel<T>({ required: true })

// In the scrolling row of a phone, the chosen entry comes into view
function select(value: T, event: MouseEvent) {
  selected.value = value
  ;(event.currentTarget as HTMLElement).scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: 'smooth' })
}
</script>

<template>
  <PageMenuPortal :label="label">
    <nav class="page-menu" :aria-label="label">
      <template v-for="(item, index) in items" :key="item.value">
        <span v-if="item.group && item.group !== items[index - 1]?.group" class="page-menu-group">{{ item.group }}</span>
        <button
          type="button"
          :class="['page-menu-item', { selected: item.value === selected }]"
          :aria-current="item.value === selected ? 'page' : undefined"
          :title="item.label"
          @click="select(item.value, $event)"
        >
          <AppIcon :icon="item.icon" />
          <span class="page-menu-label">{{ item.label }}</span>
          <Badge v-if="item.count" :value="item.count" severity="secondary" size="small" />
        </button>
      </template>
    </nav>
  </PageMenuPortal>
</template>

<style scoped>
.page-menu {
  display: flex;
  flex-direction: column;
  gap: 0.125rem;
}

.page-menu-group {
  padding: 0.75rem 0.75rem 0.25rem;
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
  font-weight: 600;
  text-transform: uppercase;
  letter-spacing: 0.04em;
}

.page-menu-group:first-child {
  padding-top: 0;
}

.page-menu-item {
  display: flex;
  align-items: center;
  gap: 0.75rem;
  padding: 0.5rem 0.75rem;
  color: var(--p-text-color);
  background: transparent;
  border: 0;
  border-radius: var(--p-content-border-radius);
  font: inherit;
  text-align: left;
  cursor: pointer;
}

.page-menu-item:hover {
  background: var(--p-content-hover-background);
}

.page-menu-item.selected {
  background: var(--p-highlight-background);
  color: var(--p-highlight-color);
}

.page-menu-item:focus-visible {
  outline: 2px solid var(--p-primary-color);
  outline-offset: -2px;
}

.page-menu-item .app-icon {
  flex: none;
  width: 1.25rem;
  text-align: center;
}

.page-menu-label {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

/* A phone : one row of pills under the top bar, which scrolls it sideways */
@media (max-width: 48rem) {
  .page-menu-group {
    display: none;
  }

  .page-menu {
    flex-direction: row;
    gap: 0.375rem;
    width: max-content;
  }

  .page-menu-item {
    flex: none;
    gap: 0.5rem;
    padding: 0.375rem 0.875rem;
    border: 1px solid var(--p-content-border-color);
    border-radius: 999px;
    background: var(--p-content-background);
    font-size: 0.875rem;
  }

  .page-menu-item.selected {
    border-color: transparent;
  }

  .page-menu-label {
    flex: none;
    overflow: visible;
  }
}
</style>
