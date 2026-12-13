<script setup lang="ts">
import { computed, inject, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { Handle, Position, useVueFlow, type NodeProps } from '@vue-flow/core'
import Checkbox from 'primevue/checkbox'
import InputNumber from 'primevue/inputnumber'
import InputText from 'primevue/inputtext'
import Select from 'primevue/select'
import Textarea from 'primevue/textarea'
import Button from 'primevue/button'
import AppIcon from './AppIcon.vue'
import { FLOW_CATALOG, FLOW_SECRETS, FLOW_VARIABLES, MAX_COMMENT_LENGTH, WEBHOOK_TRIGGER, flowHookUrl, nodeIconOf, type EditorNodeData, type PinDescriptor } from '../utils/flows'

const props = defineProps<NodeProps<EditorNodeData>>()

const { t, te } = useI18n()
const { edges, updateNodeData, removeEdges } = useVueFlow()
const catalog = inject(FLOW_CATALOG)!
const secrets = inject(FLOW_SECRETS)!
const variables = inject(FLOW_VARIABLES)!

const variableOptions = computed(() => variables.value.map(({ name }) => name))

// A secret of the flow hides the secret of the workspace of the same name, as on the server
const secretOptions = computed(() => {
  const seen = new Set<string>()
  return secrets.value
    .filter(({ name }) => !seen.has(name) && seen.add(name))
    .map((secret) => ({ value: secret.name, label: secret.flow === null ? secret.name : `${secret.name} · ${t('flows.secrets.ofFlow')}` }))
})

const descriptor = computed(() => catalog.value.find(({ type }) => type === props.data.kind))
const connected = computed(() => new Set(edges.value.filter((edge) => edge.target === props.id).map((edge) => edge.targetHandle)))

// The text being typed in a json pin, kept while it does not parse
const jsonDrafts = ref<Record<string, string>>({})
const jsonErrors = ref<Record<string, boolean>>({})

const commentShown = ref(props.data.comment.trim() !== '')

const title = computed(() => labelOr(`flows.nodes.${props.data.kind.replaceAll('.', '_')}`, descriptor.value?.title ?? props.data.kind))

function labelOr(key: string, fallback: string): string {
  return te(key) ? t(key) : fallback
}

function pinLabel(pin: PinDescriptor): string {
  return labelOr(`flows.pins.${pin.name}`, pin.name)
}

function valueOf(pin: PinDescriptor): unknown {
  return pin.name in props.data.inputs ? props.data.inputs[pin.name] : pin.default
}

function setValue(pin: PinDescriptor, value: unknown) {
  updateNodeData(props.id, { inputs: { ...props.data.inputs, [pin.name]: value } })
}

function jsonText(pin: PinDescriptor): string {
  return jsonDrafts.value[pin.name] ?? JSON.stringify(valueOf(pin) ?? null, null, 2)
}

function editJson(pin: PinDescriptor, text: string) {
  jsonDrafts.value[pin.name] = text
  try {
    setValue(pin, text.trim() === '' ? null : JSON.parse(text))
    jsonErrors.value[pin.name] = false
  } catch {
    // Plain text is a string value; an object or a list being typed stays an error until it parses
    const structured = /^\s*[[{]/.test(text)
    if (!structured) setValue(pin, text)
    jsonErrors.value[pin.name] = structured
  }
}

// The key of a webhook trigger is written by the server when the flow is saved: the node shows its URL instead
const isHookKey = (pin: PinDescriptor) => props.data.kind === WEBHOOK_TRIGGER && pin.name === 'key'
const hookUrl = computed(() => (typeof props.data.inputs.key === 'string' && props.data.inputs.key ? flowHookUrl(props.data.inputs.key) : null))

function copyHookUrl() {
  if (hookUrl.value) void navigator.clipboard.writeText(hookUrl.value)
}

// Alt+click on a pin breaks its links, as in Unreal
function breakLinks(side: 'source' | 'target', pin: string) {
  removeEdges(edges.value.filter((edge) => (side === 'target' ? edge.target === props.id && edge.targetHandle === pin : edge.source === props.id && edge.sourceHandle === pin)))
}

function isInline(pin: PinDescriptor): boolean {
  return pin.type !== 'exec' && pin.inline && (!pin.connectable || !connected.value.has(pin.name))
}

function setComment(comment: string) {
  updateNodeData(props.id, { comment })
}

function toggleDebug() {
  updateNodeData(props.id, { debug: !props.data.debug })
}
</script>

<template>
  <div :class="['flow-node', `category-${descriptor?.category}`, { selected, [`status-${data.status}`]: data.status }]">
    <header class="flow-node-header">
      <AppIcon :icon="nodeIconOf(data.kind)" class="flow-node-icon" />
      <span class="flow-node-title" :title="descriptor?.description ?? undefined">{{ title }}</span>
      <i v-if="data.status === 'failed'" class="pi pi-times-circle" aria-hidden="true" />
      <i v-else-if="data.status === 'ran'" class="pi pi-check-circle" aria-hidden="true" />
      <button
        type="button"
        :class="['flow-node-comment-toggle', 'nodrag', { filled: data.debug }]"
        :aria-label="t(data.debug ? 'flows.debugMode.off' : 'flows.debugMode.on')"
        :title="t(data.debug ? 'flows.debugMode.off' : 'flows.debugMode.on')"
        :aria-pressed="data.debug"
        @click.stop="toggleDebug"
      >
        <i :class="['pi', data.debug ? 'pi-eye' : 'pi-eye-slash']" aria-hidden="true" />
      </button>
      <button
        type="button"
        :class="['flow-node-comment-toggle', 'nodrag', { filled: data.comment.trim() }]"
        :aria-label="t(commentShown ? 'flows.comment.hide' : 'flows.comment.show')"
        :title="t(commentShown ? 'flows.comment.hide' : 'flows.comment.show')"
        :aria-pressed="commentShown"
        @click.stop="commentShown = !commentShown"
      >
        <i :class="['pi', data.comment.trim() ? 'pi-comment' : 'pi-comments']" aria-hidden="true" />
      </button>
    </header>

    <div class="flow-node-body">
      <div class="flow-node-pins">
        <div v-for="pin in descriptor?.inputs ?? []" :key="pin.name" class="flow-pin flow-pin-in">
          <Handle
            v-if="pin.connectable"
            :id="pin.name"
            type="target"
            :position="Position.Left"
            :class="['flow-handle', `pin-${pin.type}`]"
            :title="t('flows.breakLinksHint')"
            @click.alt.stop="breakLinks('target', pin.name)"
          />
          <span class="flow-pin-label">{{ pin.type === 'exec' ? '' : pinLabel(pin) }}</span>
          <template v-if="isHookKey(pin)">
            <span v-if="hookUrl" class="flow-hook-url nodrag" :title="hookUrl">{{ hookUrl }}</span>
            <Button v-if="hookUrl" class="nodrag" icon="pi pi-copy" text rounded size="small" :aria-label="t('flows.copyUrl')" @click="copyHookUrl" />
            <span v-else class="flow-pin-label">{{ t('flows.urlOnSave') }}</span>
          </template>
          <template v-else-if="isInline(pin)">
            <Select
              v-if="pin.type === 'secret'"
              class="nodrag flow-pin-editor"
              size="small"
              :options="secretOptions"
              option-label="label"
              option-value="value"
              show-clear
              :placeholder="t('flows.secrets.none')"
              :title="t(`flows.secrets.hint_${data.kind.replaceAll('.', '_')}`)"
              :model-value="valueOf(pin) || null"
              @update:model-value="setValue(pin, $event ?? '')"
            />
            <Select
              v-else-if="pin.type === 'variable'"
              class="nodrag flow-pin-editor"
              size="small"
              :options="variableOptions"
              :placeholder="t('flows.variables.none')"
              :invalid="Boolean(valueOf(pin)) && !variableOptions.includes(String(valueOf(pin)))"
              :model-value="valueOf(pin) || null"
              @update:model-value="setValue(pin, $event ?? '')"
            />
            <Select
              v-else-if="pin.options"
              class="nodrag flow-pin-editor"
              size="small"
              :options="pin.options"
              :model-value="valueOf(pin)"
              @update:model-value="setValue(pin, $event)"
            />
            <Checkbox
              v-else-if="pin.type === 'boolean'"
              class="nodrag"
              binary
              :model-value="Boolean(valueOf(pin))"
              @update:model-value="setValue(pin, $event)"
            />
            <InputNumber
              v-else-if="pin.type === 'number'"
              class="nodrag flow-pin-editor"
              size="small"
              :model-value="Number(valueOf(pin) ?? 0)"
              @update:model-value="setValue(pin, $event)"
            />
            <Textarea
              v-else-if="pin.multiline"
              class="nodrag nowheel flow-pin-editor flow-pin-code"
              rows="6"
              :model-value="String(valueOf(pin) ?? '')"
              @update:model-value="setValue(pin, $event)"
            />
            <Textarea
              v-else-if="pin.type === 'json'"
              :class="['nodrag', 'nowheel', 'flow-pin-editor', 'flow-pin-json', { invalid: jsonErrors[pin.name] }]"
              rows="3"
              :model-value="jsonText(pin)"
              :invalid="jsonErrors[pin.name]"
              @update:model-value="editJson(pin, $event)"
            />
            <InputText
              v-else
              class="nodrag flow-pin-editor"
              size="small"
              :model-value="String(valueOf(pin) ?? '')"
              @update:model-value="setValue(pin, $event)"
            />
          </template>
        </div>
      </div>

      <div class="flow-node-pins flow-node-outputs">
        <div v-for="pin in descriptor?.outputs ?? []" :key="pin.name" class="flow-pin flow-pin-out">
          <span class="flow-pin-label">{{ pin.type === 'exec' && pin.name === 'then' ? '' : pinLabel(pin) }}</span>
          <Handle
            :id="pin.name"
            type="source"
            :position="Position.Right"
            :class="['flow-handle', `pin-${pin.type}`]"
            :title="t('flows.breakLinksHint')"
            @click.alt.stop="breakLinks('source', pin.name)"
          />
        </div>
      </div>
    </div>

    <Textarea
      v-if="commentShown"
      :model-value="data.comment"
      :placeholder="t('flows.comment.placeholder')"
      :aria-label="t('flows.comment.label')"
      :maxlength="MAX_COMMENT_LENGTH"
      class="nodrag nowheel flow-node-comment"
      rows="2"
      auto-resize
      @update:model-value="setComment($event ?? '')"
    />

    <footer v-if="data.message" class="flow-node-message" :title="data.message">{{ data.message }}</footer>
    <footer v-if="data.debugLine" class="flow-node-message flow-node-debug" :title="data.debugLine">{{ data.debugLine }}</footer>
  </div>
</template>

<style scoped>
.flow-node {
  --category: var(--p-surface-500);
  min-width: 13rem;
  max-width: 20rem;
  background: var(--p-content-background);
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
  box-shadow: 0 2px 6px rgb(0 0 0 / 0.12);
  font-size: 0.8125rem;
}

.flow-node.selected {
  border-color: var(--p-primary-color);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--p-primary-color) 35%, transparent);
}

.flow-node.status-ran {
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--p-green-500) 60%, transparent);
}

.flow-node.status-failed {
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--p-red-500) 70%, transparent);
}

.category-trigger { --category: var(--p-red-500); }
.category-control { --category: var(--p-surface-500); }
.category-value { --category: var(--p-green-600); }
.category-action { --category: var(--p-blue-500); }
.category-tower { --category: var(--p-purple-500); }

.flow-node-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.5rem;
  padding: 0.375rem 0.625rem;
  color: white;
  background: var(--category);
  border-radius: calc(var(--p-content-border-radius) - 1px) calc(var(--p-content-border-radius) - 1px) 0 0;
  font-weight: 600;
}

.flow-node-icon {
  flex: none;
  font-size: 0.8125rem;
  opacity: 0.9;
}

.flow-node-title {
  flex: 1;
  min-width: 0;
}

.flow-node-comment-toggle {
  display: inline-flex;
  flex: none;
  align-items: center;
  padding: 0;
  color: inherit;
  font-size: 0.75rem;
  background: none;
  border: none;
  opacity: 0.55;
  cursor: pointer;
}

.flow-node-comment-toggle.filled,
.flow-node-comment-toggle:hover,
.flow-node-comment-toggle:focus-visible {
  opacity: 1;
}

.flow-node-comment {
  display: block;
  width: 100%;
  font-size: 0.75rem;
  font-style: italic;
  border-width: 1px 0 0;
  border-radius: 0 0 calc(var(--p-content-border-radius) - 1px) calc(var(--p-content-border-radius) - 1px);
  resize: none;
}

.flow-node-body {
  display: flex;
  justify-content: space-between;
  gap: 1rem;
  padding: 0.375rem 0;
}

.flow-node-pins {
  display: flex;
  flex-direction: column;
  gap: 0.375rem;
  min-width: 0;
}

.flow-node-outputs {
  align-items: flex-end;
}

.flow-pin {
  position: relative;
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 0.375rem;
  min-height: 1.25rem;
  padding: 0 0.75rem;
}

.flow-pin-label {
  color: var(--p-text-muted-color);
}

.flow-pin-editor {
  width: 9rem;
  font-size: 0.75rem;
}

.flow-pin-json {
  width: 12rem;
  font-family: var(--font-mono, monospace);
}

.flow-pin-code {
  width: 18rem;
  font-family: var(--font-mono, monospace);
  white-space: pre;
}

.flow-hook-url {
  max-width: 12rem;
  overflow: hidden;
  font-family: var(--font-mono, monospace);
  font-size: 0.6875rem;
  text-overflow: ellipsis;
  white-space: nowrap;
  user-select: all;
}

.flow-node-message {
  max-width: 20rem;
  padding: 0.25rem 0.625rem;
  overflow: hidden;
  color: var(--p-text-muted-color);
  border-top: 1px solid var(--p-content-border-color);
  font-size: 0.75rem;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.flow-node-debug {
  color: var(--p-text-color);
  font-family: var(--font-mono, monospace);
}

.flow-handle {
  width: 10px;
  height: 10px;
  border: 2px solid var(--p-content-background);
}

.flow-handle.pin-exec {
  width: 12px;
  height: 12px;
  background: light-dark(var(--p-surface-0), var(--p-surface-200));
  border: 2px solid light-dark(var(--p-surface-600), var(--p-surface-400));
  border-radius: 2px;
  transform: translate(-50%, -50%) rotate(45deg);
}

.flow-pin-out .flow-handle.pin-exec {
  transform: translate(50%, -50%) rotate(45deg);
}

.flow-handle.pin-text { background: var(--p-pink-500); }
.flow-handle.pin-boolean { background: var(--p-red-600); }
.flow-handle.pin-number { background: var(--p-green-500); }
.flow-handle.pin-json { background: var(--p-sky-500); }
</style>
