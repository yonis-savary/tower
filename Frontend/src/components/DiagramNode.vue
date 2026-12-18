<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { Handle, Position, type NodeProps } from '@vue-flow/core'
import { attributeLine, methodLine, resultStatus, sectionOf, type DiagramNodeData } from '../utils/diagrams'

const props = defineProps<NodeProps<DiagramNodeData>>()

const { t } = useI18n()

const section = computed(() => sectionOf(props.data.type))
const stereotype = computed(() => ({ interface: '«interface»', enum: '«enumeration»' })[props.data.type as string] ?? null)
const label = computed(() => props.data.label || (section.value === 'states' ? '' : t(`diagrams.nodes.${props.data.type}`)))
const status = computed(() => (props.data.type === 'result' ? resultStatus(props.data) : null))
const STATUS_ICONS = { matches: 'pi pi-check-circle', diverges: 'pi pi-times-circle', challenge: 'pi pi-question-circle' }

// Every side takes and gives links: the editor connects in loose mode
const HANDLES = [
  { id: 'top', position: Position.Top },
  { id: 'right', position: Position.Right },
  { id: 'bottom', position: Position.Bottom },
  { id: 'left', position: Position.Left },
]
</script>

<template>
  <div :class="['diagram-node', `section-${section}`, `type-${data.type}`, status && `status-${status}`, { selected }]" :title="data.description || undefined">
    <Handle v-for="handle in HANDLES" :id="handle.id" :key="handle.id" type="source" :position="handle.position" class="diagram-handle" />

    <template v-if="section === 'classes'">
      <header class="diagram-class-header">
        <span v-if="stereotype" class="diagram-stereotype">{{ stereotype }}</span>
        <strong :class="{ abstract: data.abstract }">{{ label }}</strong>
      </header>
      <ul v-if="data.type === 'enum'" class="diagram-members">
        <li v-for="value in data.values" :key="value">{{ value }}</li>
      </ul>
      <template v-else>
        <ul class="diagram-members">
          <li v-for="(attribute, index) in data.attributes" :key="index" :class="{ static: attribute.static }">{{ attributeLine(attribute) }}</li>
        </ul>
        <ul class="diagram-members">
          <li v-for="(method, index) in data.methods" :key="index" :class="{ static: method.static, abstract: method.abstract }">{{ methodLine(method) }}</li>
        </ul>
      </template>
    </template>

    <template v-else-if="data.type === 'decision'">
      <svg class="diagram-diamond" viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true">
        <polygon points="50,1 99,50 50,99 1,50" />
      </svg>
      <span class="diagram-label">{{ label }}</span>
    </template>

    <template v-else-if="data.type === 'initial' || data.type === 'final'">
      <span class="diagram-dot" />
      <span v-if="data.label" class="diagram-dot-label">{{ data.label }}</span>
    </template>

    <template v-else-if="status">
      <i :class="[STATUS_ICONS[status], 'diagram-mark']" aria-hidden="true" />
      <div class="diagram-result">
        <strong v-if="data.label" class="diagram-result-title">{{ data.label }}</strong>
        <span v-if="status === 'challenge'" class="diagram-result-tag">{{ t('diagrams.result.challenge') }}</span>
        <p class="diagram-result-line">
          <span class="diagram-result-key">{{ t('diagrams.result.expected') }}</span>
          <span class="diagram-label">{{ data.expected || '—' }}</span>
        </p>
        <p v-if="status === 'diverges' || (status === 'challenge' && data.actual)" class="diagram-result-line">
          <span class="diagram-result-key">{{ t('diagrams.result.actual') }}</span>
          <span class="diagram-label">{{ data.actual }}</span>
        </p>
      </div>
      <i v-if="data.description" class="pi pi-align-left diagram-has-description" aria-hidden="true" />
    </template>

    <template v-else>
      <span class="diagram-label">{{ label }}</span>
      <i v-if="data.description" class="pi pi-align-left diagram-has-description" aria-hidden="true" />
    </template>
  </div>
</template>

<style scoped>
.diagram-node {
  --node-border: var(--diagram-border);
  --node-fill: var(--diagram-surface);
  position: relative;
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 0.5rem;
  min-width: 8rem;
  max-width: 18rem;
  padding: 0.625rem 0.875rem;
  color: var(--diagram-text);
  background: var(--node-fill);
  border: 1.5px solid var(--node-border);
  border-radius: 4px;
  font-family: var(--diagram-font);
  font-size: 0.875rem;
  text-align: center;
}

.diagram-node.selected {
  outline: 2px solid var(--p-primary-color);
  outline-offset: 2px;
}

.diagram-label {
  position: relative;
  overflow-wrap: anywhere;
  white-space: pre-wrap;
}

.status-matches {
  --node-border: var(--diagram-success-border);
  --node-fill: var(--diagram-success-fill);
  --node-mark: var(--diagram-success-mark);
}

.status-diverges {
  --node-border: var(--diagram-failure-border);
  --node-fill: var(--diagram-failure-fill);
  --node-mark: var(--diagram-failure-mark);
}

.status-challenge {
  --node-border: var(--diagram-challenge-border);
  --node-fill: var(--diagram-challenge-fill);
  --node-mark: var(--diagram-challenge-mark);
}

.type-result {
  align-items: flex-start;
  text-align: left;
}

.type-result .diagram-mark {
  margin-top: 0.125rem;
  color: var(--node-mark);
}

.diagram-result {
  display: flex;
  flex-direction: column;
  gap: 0.25rem;
  min-width: 0;
}

.diagram-result-line {
  display: flex;
  flex-direction: column;
  margin: 0;
}

.diagram-result-key,
.diagram-result-tag {
  color: var(--diagram-text-muted);
  font-size: 0.6875rem;
  font-weight: 600;
  text-transform: uppercase;
  letter-spacing: 0.02em;
}

.diagram-result-tag {
  color: var(--node-mark);
}

.diagram-has-description {
  color: var(--diagram-text-muted);
  font-size: 0.75rem;
}

.type-decision {
  min-width: 9rem;
  min-height: 5rem;
  padding: 1rem 1.75rem;
  background: transparent;
  border: 0;
}

.diagram-diamond {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  overflow: visible;
}

.diagram-diamond polygon {
  fill: var(--node-fill);
  stroke: var(--node-border);
  stroke-width: 1.5px;
  vector-effect: non-scaling-stroke;
}

.type-state {
  border-radius: 1rem;
}

.type-initial,
.type-final {
  min-width: 0;
  padding: 0;
  background: transparent;
  border: 0;
}

.diagram-dot {
  width: 1.5rem;
  height: 1.5rem;
  background: var(--diagram-text);
  border-radius: 50%;
}

.type-final .diagram-dot {
  background: var(--diagram-text);
  box-shadow: 0 0 0 3px var(--diagram-canvas), 0 0 0 5px var(--diagram-text);
}

.diagram-dot-label {
  position: absolute;
  top: 100%;
  margin-top: 0.375rem;
  color: var(--diagram-text-muted);
  font-size: 0.75rem;
  white-space: nowrap;
}

.section-classes {
  flex-direction: column;
  align-items: stretch;
  gap: 0;
  padding: 0;
  text-align: left;
}

.diagram-class-header {
  display: flex;
  flex-direction: column;
  align-items: center;
  padding: 0.5rem 0.75rem;
}

.diagram-stereotype {
  color: var(--diagram-text-muted);
  font-size: 0.75rem;
}

.abstract {
  font-style: italic;
}

.diagram-members {
  min-height: 0.75rem;
  margin: 0;
  padding: 0.375rem 0.75rem;
  border-top: 1.5px solid var(--node-border);
  font-family: var(--diagram-font-mono);
  font-size: 0.8125rem;
  list-style: none;
  white-space: pre;
}

.diagram-members .static {
  text-decoration: underline;
}

.diagram-handle {
  width: 8px;
  height: 8px;
  background: var(--p-primary-color);
  border: 0;
  opacity: 0;
}

.diagram-node:hover .diagram-handle,
.diagram-node.selected .diagram-handle {
  opacity: 1;
}
</style>
