<script setup lang="ts">
import AppIcon from './AppIcon.vue'

defineProps<{ label: string; icon?: string }>()
</script>

<template>
  <h1 class="page-title">
    <AppIcon v-if="icon" :icon="icon" class="page-title-icon" />
    {{ label }}
  </h1>
</template>

<style scoped>
.page-title {
  display: flex;
  align-items: center;
  gap: 0.625rem;
  min-width: 0;
  overflow-wrap: anywhere;
}

.page-title-icon {
  flex: none;
  color: var(--p-text-muted-color);
  font-size: 0.875em;
}
</style>
