<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { BaseEdge, EdgeLabelRenderer, getSmoothStepPath, useVueFlow, type EdgeProps } from '@vue-flow/core'

const props = defineProps<EdgeProps>()

const { t } = useI18n()
const { removeEdges, onEdgeMouseEnter, onEdgeMouseLeave } = useVueFlow()

// The button is rendered out of the edge, in the label layer: CSS cannot see the edge being hovered
const hovered = ref(false)
const enter = onEdgeMouseEnter(({ edge }) => { if (edge.id === props.id) hovered.value = true })
const leave = onEdgeMouseLeave(({ edge }) => { if (edge.id === props.id) hovered.value = false })
onBeforeUnmount(() => {
  enter.off()
  leave.off()
})

const path = computed(() => getSmoothStepPath(props))
</script>

<template>
  <BaseEdge :id="id" :path="path[0]" :marker-end="markerEnd" :style="style" :interaction-width="24" />
  <EdgeLabelRenderer>
    <button
      type="button"
      :class="['flow-edge-delete', 'nodrag', 'nopan', { shown: selected || hovered }]"
      :style="{ transform: `translate(-50%, -50%) translate(${path[1]}px, ${path[2]}px)` }"
      :aria-label="t('flows.deleteLink')"
      :title="t('flows.deleteLink')"
      @click="removeEdges(id)"
    >
      <i class="pi pi-times" aria-hidden="true" />
    </button>
  </EdgeLabelRenderer>
</template>

<style scoped>
.flow-edge-delete {
  position: absolute;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 1.375rem;
  height: 1.375rem;
  padding: 0;
  color: var(--p-text-color);
  background: var(--p-content-background);
  border: 1px solid var(--p-content-border-color);
  border-radius: 50%;
  font-size: 0.625rem;
  opacity: 0;
  pointer-events: all;
  cursor: pointer;
  transition: opacity 0.15s;
}

.flow-edge-delete:hover,
.flow-edge-delete:focus-visible,
.flow-edge-delete.shown {
  opacity: 1;
}

.flow-edge-delete:hover {
  color: var(--p-red-500);
  border-color: var(--p-red-500);
}
</style>
