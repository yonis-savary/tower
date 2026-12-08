<script setup lang="ts">
import { computed, ref } from 'vue'
import CodeBlock from './CodeBlock.vue'
import { exampleOf } from '../utils/eventExamples'

const props = defineProps<{ types: string[] }>()

const selected = ref(props.types[0]!)
const example = computed(() => exampleOf(selected.value) ?? '{}')
</script>

<template>
  <div class="event-examples">
    <div class="event-examples-types" role="tablist">
      <button
        v-for="type in types"
        :key="type"
        type="button"
        role="tab"
        :aria-selected="type === selected"
        :class="{ active: type === selected }"
        @click="selected = type"
      >
        {{ type }}
      </button>
    </div>
    <CodeBlock :code="example" language="json" :filename="selected" />
  </div>
</template>

<style scoped>
.event-examples-types {
  display: flex;
  flex-wrap: wrap;
  gap: 0.25rem;
  margin-top: 0.75rem;
}

.event-examples-types button {
  padding: 0.125rem 0.5rem;
  border: 1px solid var(--p-content-border-color);
  border-radius: 999px;
  background: none;
  color: var(--p-text-muted-color);
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 0.75rem;
  cursor: pointer;
}

.event-examples-types button:hover {
  background: var(--p-content-hover-background);
}

.event-examples-types button.active {
  border-color: var(--p-primary-color);
  background: color-mix(in srgb, var(--p-primary-color) 15%, transparent);
  color: var(--p-primary-color);
}

.event-examples-types + :deep(.code-block) {
  margin-top: 0.5rem;
}
</style>
