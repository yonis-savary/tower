<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Message from 'primevue/message'
import { runLiveHandler, type GetLiveHandlerRunResponse, type ListLiveHandlersResponse } from '../client'
import EventFields from './EventFields.vue'
import LiveHandlerRunResult from './LiveHandlerRunResult.vue'
import { exampleTypeOf } from '../utils/liveHandlers'

const visible = defineModel<boolean>('visible', { required: true })
const props = defineProps<{ handler: ListLiveHandlersResponse[number] | null }>()
const emit = defineEmits<{ ran: [] }>()

const { t } = useI18n()

const type = ref('')
const payload = ref('{}')
const running = ref(false)
const error = ref<string | null>(null)
const result = ref<GetLiveHandlerRunResponse | null>(null)

watch(visible, (shown) => {
  if (!shown || !props.handler) return
  type.value = exampleTypeOf(props.handler.listen)
  payload.value = '{}'
  error.value = null
  result.value = null
})

function parsedPayload(): Record<string, unknown> | null {
  try {
    const value = JSON.parse(payload.value.trim() || '{}')
    return value !== null && typeof value === 'object' && !Array.isArray(value) ? value : null
  } catch {
    return null
  }
}

async function run() {
  const handler = props.handler
  const body = parsedPayload()
  if (!handler) return
  if (body === null) {
    error.value = t('liveHandlers.test.payloadInvalid')
    return
  }

  running.value = true
  error.value = null
  const { data, response } = await runLiveHandler({ path: { handler: handler.id }, body: { type: type.value.trim(), payload: body } })
  running.value = false

  if (!data) {
    error.value = response?.status === 409 ? t('liveHandlers.test.busy') : t('liveHandlers.test.error')
    return
  }
  result.value = data
  emit('ran')
}
</script>

<template>
  <Dialog
    v-model:visible="visible"
    modal
    :header="t('liveHandlers.test.title', { name: handler?.name ?? '' })"
    :style="{ width: '44rem', maxWidth: 'calc(100vw - 2rem)' }"
  >
    <form class="test-form" @submit.prevent="run">
      <p class="muted">{{ t('liveHandlers.test.description') }}</p>
      <EventFields v-model:type="type" v-model:payload="payload" />
      <Message v-if="error" severity="error" :closable="false">{{ error }}</Message>
      <Button class="submit" type="submit" icon="pi pi-play" :label="t('liveHandlers.test.run')" :loading="running" />
    </form>

    <LiveHandlerRunResult v-if="result" :run="result" class="result" />
  </Dialog>
</template>

<style scoped>
.test-form {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
}

.muted {
  margin: 0;
  color: var(--p-text-muted-color);
  font-size: 0.875rem;
}

.submit {
  align-self: flex-end;
}

.result {
  margin-top: 1.25rem;
  padding-top: 1rem;
  border-top: 1px solid var(--p-content-border-color);
}
</style>
