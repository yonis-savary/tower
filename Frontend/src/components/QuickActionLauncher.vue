<script setup lang="ts">
import { ref, useId } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import { triggerQuickAction, type ListQuickActionsResponse } from '../client'

type QuickAction = ListQuickActionsResponse[number]
export type LaunchOutcome = 'launched' | 'failed' | 'cancelled'

const { t } = useI18n()
const id = useId()

const visible = ref(false)
const action = ref<QuickAction | null>(null)
const values = ref<Record<string, string>>({})
const sending = ref(false)
const invalid = ref(false)
let settle: ((outcome: LaunchOutcome) => void) | null = null

async function trigger(target: QuickAction, given: Record<string, string>): Promise<boolean> {
  const { response } = await triggerQuickAction({ path: { action: target.id }, body: { values: given } })

  return response?.ok ?? false
}

async function launch(target: QuickAction): Promise<LaunchOutcome> {
  if (!target.parameters.length) return (await trigger(target, {})) ? 'launched' : 'failed'

  action.value = target
  values.value = Object.fromEntries(target.parameters.map((parameter) => [parameter.name, parameter.default ?? '']))
  invalid.value = false
  visible.value = true

  return new Promise((resolve) => { settle = resolve })
}

function finish(outcome: LaunchOutcome) {
  settle?.(outcome)
  settle = null
  visible.value = false
}

async function submit() {
  if (!action.value) return

  sending.value = true
  const launched = await trigger(action.value, values.value)
  sending.value = false

  if (launched) finish('launched')
  else invalid.value = true
}

defineExpose({ launch })
</script>

<template>
  <Dialog
    v-model:visible="visible"
    modal
    :header="action?.name"
    :style="{ width: '28rem', maxWidth: 'calc(100vw - 2rem)' }"
    @hide="finish('cancelled')"
  >
    <form v-if="action" class="launch-form" @submit.prevent="submit">
      <p v-if="action.description" class="launch-description">{{ action.description }}</p>
      <Message v-if="invalid" severity="error" :closable="false">{{ t('events.valuesInvalid') }}</Message>
      <div v-for="(parameter, index) in action.parameters" :key="parameter.name" class="launch-field">
        <label :for="`${id}-${parameter.name}`"><code>{{ parameter.name }}</code></label>
        <InputText
          :id="`${id}-${parameter.name}`"
          v-model="values[parameter.name]"
          :required="null === parameter.default"
          :autofocus="0 === index"
          fluid
        />
      </div>
      <Button class="launch-submit" type="submit" :label="t('events.launchButton')" icon="pi pi-bolt" :loading="sending" />
    </form>
  </Dialog>
</template>

<style scoped>
.launch-form {
  display: flex;
  flex-direction: column;
  gap: 1rem;
}

.launch-description {
  margin: 0;
  color: var(--p-text-muted-color);
}

.launch-field {
  display: flex;
  flex-direction: column;
  gap: 0.375rem;
}

.launch-submit {
  align-self: flex-end;
}
</style>
