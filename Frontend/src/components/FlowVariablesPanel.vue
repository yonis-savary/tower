<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Checkbox from 'primevue/checkbox'
import InputNumber from 'primevue/inputnumber'
import InputText from 'primevue/inputtext'
import Select from 'primevue/select'
import Textarea from 'primevue/textarea'
import { MAX_VARIABLES, VARIABLE_NAME, VARIABLE_TYPES, variableDefault, type FlowVariable, type VariableType } from '../utils/flows'

// The variables of the flow being edited: they are saved with its graph
const variables = defineModel<FlowVariable[]>({ required: true })

const { t } = useI18n()

// The text being typed in a json value, kept while it does not parse
const jsonDrafts = ref<Record<number, string>>({})
const jsonErrors = ref<Record<number, boolean>>({})

const typeOptions = VARIABLE_TYPES.map((type) => ({ value: type, label: t(`flows.variables.types.${type}`) }))

// Built here: a }} written in the template would close its interpolation
const usageOf = (name: string) => `{var.${name}}`

function nameError(index: number): string | null {
  const name = variables.value[index]!.name
  if (!VARIABLE_NAME.test(name)) return t('flows.variables.invalidName')
  return variables.value.some((other, at) => at !== index && other.name === name) ? t('flows.variables.takenName') : null
}

function update(index: number, change: Partial<FlowVariable>) {
  variables.value = variables.value.map((variable, at) => (at === index ? { ...variable, ...change } : variable))
}

function setType(index: number, type: VariableType) {
  delete jsonDrafts.value[index]
  jsonErrors.value[index] = false
  update(index, { type, value: variableDefault(type) })
}

function jsonText(index: number): string {
  return jsonDrafts.value[index] ?? JSON.stringify(variables.value[index]!.value ?? null, null, 2)
}

function editJson(index: number, text: string) {
  jsonDrafts.value[index] = text
  try {
    update(index, { value: text.trim() === '' ? null : JSON.parse(text) })
    jsonErrors.value[index] = false
  } catch {
    jsonErrors.value[index] = true
  }
}

function add() {
  const taken = new Set(variables.value.map(({ name }) => name))
  let index = variables.value.length + 1
  while (taken.has(`variable_${index}`)) index++
  variables.value = [...variables.value, { name: `variable_${index}`, type: 'text', value: '' }]
}

function remove(index: number) {
  jsonDrafts.value = {}
  jsonErrors.value = {}
  variables.value = variables.value.filter((_, at) => at !== index)
}
</script>

<template>
  <div class="variables">
    <p class="hint">{{ t('flows.variables.description') }}</p>
    <p v-if="variables.length === 0" class="hint">{{ t('flows.variables.empty') }}</p>
    <div v-for="(variable, index) in variables" :key="index" class="variable">
      <div class="variable-head">
        <InputText
          class="variable-name"
          size="small"
          maxlength="64"
          :aria-label="t('flows.variables.name')"
          :placeholder="t('flows.variables.name')"
          :invalid="nameError(index) !== null"
          :model-value="variable.name"
          @update:model-value="update(index, { name: ($event ?? '').trim() })"
        />
        <Select
          class="variable-type"
          size="small"
          :aria-label="t('flows.variables.type')"
          :options="typeOptions"
          option-label="label"
          option-value="value"
          :model-value="variable.type"
          @update:model-value="setType(index, $event)"
        />
        <Button icon="pi pi-trash" severity="secondary" text rounded size="small" :aria-label="t('flows.variables.delete')" :title="t('flows.variables.delete')" @click="remove(index)" />
      </div>
      <small v-if="nameError(index)" class="error">{{ nameError(index) }}</small>
      <InputText
        v-if="variable.type === 'text'"
        size="small"
        fluid
        :aria-label="t('flows.variables.value')"
        :model-value="String(variable.value ?? '')"
        @update:model-value="update(index, { value: $event ?? '' })"
      />
      <InputNumber
        v-else-if="variable.type === 'number'"
        size="small"
        fluid
        :max-fraction-digits="10"
        :use-grouping="false"
        :aria-label="t('flows.variables.value')"
        :model-value="Number(variable.value ?? 0)"
        @update:model-value="update(index, { value: $event ?? 0 })"
      />
      <label v-else-if="variable.type === 'boolean'" class="variable-boolean">
        <Checkbox binary :model-value="Boolean(variable.value)" @update:model-value="update(index, { value: $event })" />
        {{ variable.value ? t('flows.pins.true') : t('flows.pins.false') }}
      </label>
      <Textarea
        v-else
        class="variable-json"
        rows="3"
        fluid
        :aria-label="t('flows.variables.value')"
        :invalid="jsonErrors[index]"
        :model-value="jsonText(index)"
        @update:model-value="editJson(index, $event)"
      />
      <code class="variable-usage" :title="t('flows.variables.usageHint')">{{ usageOf(variable.name) }}</code>
    </div>
    <Button icon="pi pi-plus" :label="t('flows.variables.add')" severity="secondary" size="small" :disabled="variables.length >= MAX_VARIABLES" @click="add" />
  </div>
</template>

<style scoped>
.variables,
.variable {
  display: flex;
  flex-direction: column;
}

.variables {
  gap: 0.75rem;
}

.variable {
  gap: 0.375rem;
  padding-bottom: 0.75rem;
  border-bottom: 1px solid var(--p-content-border-color);
}

.variable-head {
  display: flex;
  align-items: center;
  gap: 0.375rem;
}

.variable-name {
  flex: 1;
  min-width: 0;
  font-family: var(--font-mono, monospace);
}

.variable-type {
  width: 7rem;
}

.variable-boolean {
  display: inline-flex;
  align-items: center;
  gap: 0.5rem;
  font-size: 0.875rem;
}

.variable-json {
  font-family: var(--font-mono, monospace);
  font-size: 0.8125rem;
}

.variable-usage {
  align-self: flex-start;
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
}

.hint {
  margin: 0;
  color: var(--p-text-muted-color);
  font-size: 0.8125rem;
}

.error {
  color: var(--p-red-500);
}
</style>
