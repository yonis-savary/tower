<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Checkbox from 'primevue/checkbox'
import InputNumber from 'primevue/inputnumber'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Textarea from 'primevue/textarea'
import { importFlow } from '../client'
import { variablesOfCode, withVariableValues } from '../utils/flows'

const visible = defineModel<boolean>('visible', { required: true })
const emit = defineEmits<{ imported: [id: number] }>()

const { t } = useI18n()
const code = ref('')
const name = ref('')
const error = ref<string | null>(null)
const importing = ref(false)

// The variables the code carries, shown to be set before the flow arrives; a json value is typed as text
const variables = computed(() => variablesOfCode(code.value.trim()) ?? [])
const values = ref<Record<string, unknown>>({})
const jsonErrors = ref<Record<string, boolean>>({})
watch(variables, (found) => {
  values.value = Object.fromEntries(found.map(({ name, type, value }) => [name, type === 'json' ? JSON.stringify(value ?? null) : value]))
  jsonErrors.value = {}
})

function editJson(name: string, text: string) {
  values.value[name] = text
  try {
    JSON.parse(text)
    jsonErrors.value[name] = false
  } catch {
    jsonErrors.value[name] = true
  }
}

function filledCode(): string {
  const given = Object.fromEntries(variables.value.map(({ name, type }) => [name, type === 'json' ? JSON.parse(String(values.value[name])) : values.value[name]]))
  return withVariableValues(code.value.trim(), given)
}

watch(visible, (open) => {
  if (!open) return
  code.value = ''
  name.value = ''
  error.value = null
})

async function submit() {
  if (Object.values(jsonErrors.value).some(Boolean)) return
  importing.value = true
  error.value = null
  const { data, error: refusal } = await importFlow({ body: { code: variables.value.length > 0 ? filledCode() : code.value.trim(), name: name.value.trim() || undefined } })
  importing.value = false
  if (!data) {
    error.value = refusal?.error ?? t('flows.share.importError')
    return
  }

  visible.value = false
  emit('imported', data.id)
}
</script>

<template>
  <Dialog v-model:visible="visible" modal :header="t('flows.share.importTitle')" :style="{ width: 'min(36rem, calc(100vw - 2rem))' }">
    <form class="share" @submit.prevent="submit">
      <p>{{ t('flows.share.importHint') }}</p>
      <Message v-if="error" severity="error" :closable="false">{{ error }}</Message>
      <div class="field">
        <label for="flow-import-code">{{ t('flows.share.code') }}</label>
        <Textarea id="flow-import-code" v-model="code" rows="6" class="code" required autofocus fluid />
      </div>
      <div class="field">
        <label for="flow-import-name">{{ t('flows.share.name') }}</label>
        <InputText id="flow-import-name" v-model="name" maxlength="100" fluid />
        <small>{{ t('flows.share.nameHint') }}</small>
      </div>
      <fieldset v-if="variables.length > 0" class="variables">
        <legend>{{ t('flows.variables.importTitle') }}</legend>
        <small>{{ t('flows.variables.importHint') }}</small>
        <div v-for="variable in variables" :key="variable.name" class="variable">
          <label :for="`flow-import-variable-${variable.name}`"><code>{{ variable.name }}</code></label>
          <InputNumber
            v-if="variable.type === 'number'"
            :input-id="`flow-import-variable-${variable.name}`"
            :max-fraction-digits="10"
            :use-grouping="false"
            fluid
            :model-value="Number(values[variable.name] ?? 0)"
            @update:model-value="values[variable.name] = $event ?? 0"
          />
          <Checkbox
            v-else-if="variable.type === 'boolean'"
            :input-id="`flow-import-variable-${variable.name}`"
            binary
            :model-value="Boolean(values[variable.name])"
            @update:model-value="values[variable.name] = $event"
          />
          <Textarea
            v-else-if="variable.type === 'json'"
            :id="`flow-import-variable-${variable.name}`"
            rows="2"
            class="code"
            fluid
            :invalid="jsonErrors[variable.name]"
            :model-value="String(values[variable.name] ?? 'null')"
            @update:model-value="editJson(variable.name, $event)"
          />
          <InputText
            v-else
            :id="`flow-import-variable-${variable.name}`"
            fluid
            :model-value="String(values[variable.name] ?? '')"
            @update:model-value="values[variable.name] = $event ?? ''"
          />
        </div>
      </fieldset>
      <div class="actions">
        <Button type="submit" icon="pi pi-download" :label="t('flows.share.import')" :loading="importing" :disabled="!code.trim()" />
      </div>
    </form>
  </Dialog>
</template>

<style scoped>
.share,
.field {
  display: flex;
  flex-direction: column;
}

.share {
  gap: 1rem;
}

.share p {
  margin: 0;
  color: var(--p-text-muted-color);
}

.field {
  gap: 0.375rem;
}

.field small {
  color: var(--p-text-muted-color);
}

.code {
  font-family: var(--font-mono, monospace);
  font-size: 0.8125rem;
  word-break: break-all;
}

.variables {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
  margin: 0;
  padding: 0.75rem;
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
}

.variables small {
  color: var(--p-text-muted-color);
}

.variable {
  display: flex;
  flex-direction: column;
  gap: 0.25rem;
}

.actions {
  display: flex;
  justify-content: flex-end;
}
</style>
