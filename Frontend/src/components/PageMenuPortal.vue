<script setup lang="ts">
import { PAGE_MENU_TARGET } from '../utils/navigation'

// `fill` gives the content the height the navigation leaves, for a content that scrolls on its own
defineProps<{ label: string; inline?: boolean; fill?: boolean }>()
</script>

<template>
  <!-- defer : on the first render, the navigation holding the target is not in the document yet -->
  <Teleport defer :to="`#${PAGE_MENU_TARGET}`" :disabled="inline">
    <section :class="['page-menu-portal', { inline, fill }]" :aria-label="label">
      <h2 v-if="!inline" class="page-menu-portal-title">{{ label }}</h2>
      <slot />
    </section>
  </Teleport>
</template>

<style scoped>
.page-menu-portal:not(.inline) {
  display: flex;
  flex-direction: column;
  gap: 0.5rem;
}

.page-menu-portal.fill:not(.inline) {
  height: 100%;
  min-height: 0;
}

/* Left in the screen : its content takes the place it had there, as if the portal were not there */
.page-menu-portal.inline {
  display: contents;
}

.page-menu-portal-title {
  margin: 0;
  padding: 0 0.75rem;
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
  font-weight: 600;
  text-transform: uppercase;
  letter-spacing: 0.04em;
}

/* The row of pills of a phone has no room for it */
@media (max-width: 48rem) {
  .page-menu-portal-title {
    display: none;
  }
}
</style>
