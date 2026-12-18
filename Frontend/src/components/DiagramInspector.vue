<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Checkbox from 'primevue/checkbox'
import InputText from 'primevue/inputtext'
import Select from 'primevue/select'
import Textarea from 'primevue/textarea'
import {
  CARDINAL_EDGES,
  EDGE_TYPES,
  LABEL_OPTIONAL,
  MAX_DESCRIPTION_LENGTH,
  MAX_LABEL_LENGTH,
  attributeLine,
  methodLine,
  parseAttributes,
  parseMethods,
  sectionOf,
  type DiagramEdgeData,
  type DiagramNodeData,
  type EditorEdge,
  type EditorNode,
} from '../utils/diagrams'

const props = defineProps<{ node: EditorNode | null; edge: EditorEdge | null; readonly?: boolean }>()
const emit = defineEmits<{
  'update-node': [id: string, data: Partial<DiagramNodeData>]
  'update-edge': [id: string, data: Partial<DiagramEdgeData>]
  remove: []
}>()

const { t } = useI18n()

// The members are typed as text and parsed on every change: kept apart so that a line being typed is not rewritten
const attributesText = ref('')
const methodsText = ref('')
const valuesText = ref('')

watch(
  () => props.node?.id,
  () => {
    attributesText.value = (props.node?.data?.attributes ?? []).map(attributeLine).join('\n')
    methodsText.value = (props.node?.data?.methods ?? []).map(methodLine).join('\n')
    valuesText.value = (props.node?.data?.values ?? []).join('\n')
  },
  { immediate: true },
)

const nodeType = computed(() => props.node?.data?.type)
const isClassLike = computed(() => nodeType.value === 'class' || nodeType.value === 'interface')
const edgeTypes = computed(() => EDGE_TYPES.map((type) => ({ value: type, label: t(`diagrams.edges.${type}`) })))

function updateNode(data: Partial<DiagramNodeData>) {
  if (props.node) emit('update-node', props.node.id, data)
}

function updateEdge(data: Partial<DiagramEdgeData>) {
  if (props.edge) emit('update-edge', props.edge.id, data)
}

function changeEdgeType(type: DiagramEdgeData['type']) {
  updateEdge(CARDINAL_EDGES.includes(type) ? { type } : { type, from_cardinality: undefined, to_cardinality: undefined })
}
</script>

<template>
  <div class="diagram-inspector">
    <p v-if="!node && !edge" class="diagram-inspector-hint">{{ t('diagrams.inspector.empty') }}</p>

    <fieldset v-if="node" class="diagram-inspector-fields" :disabled="readonly">
      <p class="diagram-inspector-kind">{{ t(`diagrams.sections.${sectionOf(node.data!.type)}`) }} · {{ t(`diagrams.nodes.${node.data!.type}`) }}</p>
      <label class="diagram-inspector-field">
        <span>{{ LABEL_OPTIONAL.includes(node.data!.type) ? t('diagrams.inspector.labelOptional') : t('diagrams.inspector.label') }}</span>
        <InputText :model-value="node.data!.label ?? ''" :maxlength="MAX_LABEL_LENGTH" fluid @update:model-value="updateNode({ label: $event ?? '' })" />
      </label>

      <template v-if="nodeType === 'result'">
        <label class="diagram-inspector-field">
          <span>{{ t('diagrams.inspector.expected') }}</span>
          <Textarea :model-value="node.data!.expected ?? ''" rows="2" :maxlength="MAX_DESCRIPTION_LENGTH" auto-resize fluid @update:model-value="updateNode({ expected: $event })" />
        </label>
        <label class="diagram-inspector-field">
          <span>{{ t('diagrams.inspector.actual') }}</span>
          <Textarea :model-value="node.data!.actual ?? ''" rows="2" :maxlength="MAX_DESCRIPTION_LENGTH" auto-resize fluid @update:model-value="updateNode({ actual: $event })" />
        </label>
        <p class="diagram-inspector-hint">{{ t('diagrams.inspector.actualHint') }}</p>
        <label class="diagram-inspector-check">
          <Checkbox :model-value="node.data!.challenge ?? false" binary @update:model-value="updateNode({ challenge: $event })" />
          {{ t('diagrams.inspector.challenge') }}
        </label>
      </template>

      <label v-if="nodeType === 'class'" class="diagram-inspector-check">
        <Checkbox :model-value="node.data!.abstract ?? false" binary @update:model-value="updateNode({ abstract: $event })" />
        {{ t('diagrams.inspector.abstract') }}
      </label>

      <template v-if="isClassLike">
        <label class="diagram-inspector-field">
          <span>{{ t('diagrams.inspector.attributes') }}</span>
          <Textarea v-model="attributesText" rows="4" class="diagram-inspector-code" fluid @update:model-value="updateNode({ attributes: parseAttributes($event) })" />
        </label>
        <label class="diagram-inspector-field">
          <span>{{ t('diagrams.inspector.methods') }}</span>
          <Textarea v-model="methodsText" rows="4" class="diagram-inspector-code" fluid @update:model-value="updateNode({ methods: parseMethods($event) })" />
        </label>
        <p class="diagram-inspector-hint">{{ t('diagrams.inspector.membersHint') }}</p>
      </template>

      <label v-if="nodeType === 'enum'" class="diagram-inspector-field">
        <span>{{ t('diagrams.inspector.values') }}</span>
        <Textarea
          v-model="valuesText"
          rows="4"
          class="diagram-inspector-code"
          fluid
          @update:model-value="updateNode({ values: $event.split('\n').map((value: string) => value.trim()).filter(Boolean) })"
        />
      </label>

      <label class="diagram-inspector-field">
        <span>{{ t('diagrams.inspector.description') }}</span>
        <Textarea :model-value="node.data!.description ?? ''" rows="3" :maxlength="MAX_DESCRIPTION_LENGTH" auto-resize fluid @update:model-value="updateNode({ description: $event })" />
      </label>
    </fieldset>

    <fieldset v-if="edge" class="diagram-inspector-fields" :disabled="readonly">
      <label class="diagram-inspector-field">
        <span>{{ t('diagrams.inspector.edgeType') }}</span>
        <Select :model-value="edge.data!.type" :options="edgeTypes" option-label="label" option-value="value" fluid @update:model-value="changeEdgeType" />
      </label>
      <label class="diagram-inspector-field">
        <span>{{ t('diagrams.inspector.labelOptional') }}</span>
        <InputText :model-value="edge.data!.label ?? ''" :maxlength="MAX_LABEL_LENGTH" fluid @update:model-value="updateEdge({ label: $event ?? '' })" />
      </label>
      <div v-if="CARDINAL_EDGES.includes(edge.data!.type)" class="diagram-inspector-row">
        <label class="diagram-inspector-field">
          <span>{{ t('diagrams.inspector.fromCardinality') }}</span>
          <InputText :model-value="edge.data!.from_cardinality ?? ''" maxlength="20" placeholder="1" fluid @update:model-value="updateEdge({ from_cardinality: $event ?? '' })" />
        </label>
        <label class="diagram-inspector-field">
          <span>{{ t('diagrams.inspector.toCardinality') }}</span>
          <InputText :model-value="edge.data!.to_cardinality ?? ''" maxlength="20" placeholder="0..*" fluid @update:model-value="updateEdge({ to_cardinality: $event ?? '' })" />
        </label>
      </div>
      <p class="diagram-inspector-hint">{{ t(`diagrams.edgeHints.${edge.data!.type}`) }}</p>
    </fieldset>

    <Button
      v-if="(node || edge) && !readonly"
      icon="pi pi-trash"
      :label="node ? t('diagrams.inspector.removeNode') : t('diagrams.inspector.removeEdge')"
      severity="danger"
      text
      size="small"
      @click="emit('remove')"
    />
  </div>
</template>

<style scoped>
.diagram-inspector {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
  padding: 0.5rem 0.75rem;
  overflow-y: auto;
}

.diagram-inspector-fields {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
  margin: 0;
  padding: 0;
  border: 0;
}

.diagram-inspector-kind {
  margin: 0;
  color: var(--p-text-muted-color);
  font-size: 0.8125rem;
  font-weight: 600;
}

.diagram-inspector-field {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 0.25rem;
  font-size: 0.8125rem;
}

.diagram-inspector-row {
  display: flex;
  gap: 0.5rem;
}

.diagram-inspector-check {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  font-size: 0.8125rem;
}

.diagram-inspector-code {
  font-family: var(--p-font-family-mono, ui-monospace, monospace);
  font-size: 0.8125rem;
  white-space: pre;
}

.diagram-inspector-hint {
  margin: 0;
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
}
</style>
