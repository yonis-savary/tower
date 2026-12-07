<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Message from 'primevue/message'
import { useToast } from 'primevue/usetoast'
import { triggerEvent } from '../client'
import EventFields from './EventFields.vue'

const { t } = useI18n()
const toast = useToast()

const type = ref('')
const payload = ref('')
const sending = ref(false)
const sendError = ref<string | null>(null)

async function send() {
  sending.value = true
  sendError.value = null

  const { response } = await triggerEvent({ body: { type: type.value.trim(), payload: payload.value.trim() || '{}' } })
  sending.value = false

  if (!response?.ok) {
    sendError.value = t('events.invalid')
    return
  }

  toast.add({ severity: 'success', summary: t('events.sent', { type: type.value.trim() }), life: 3000 })
}
</script>

<template>
  <section class="panel">
    <p class="description">{{ t('events.manualDescription') }}</p>

    <form class="event-form" @submit.prevent="send">
      <Message v-if="sendError" severity="error" :closable="false">{{ sendError }}</Message>
      <EventFields v-model:type="type" v-model:payload="payload" />
      <Button class="event-submit" type="submit" :label="t('events.launchButton')" icon="pi pi-bolt" :loading="sending" />
    </form>
  </section>
</template>

<style scoped>
.panel {
  display: flex;
  flex-direction: column;
  min-width: 0;
  padding: var(--panel-padding);
  background: var(--p-content-background);
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
}

.description {
  margin: 0 0 1rem;
  color: var(--p-text-muted-color);
}

.event-form {
  display: flex;
  flex-direction: column;
  gap: 1rem;
}

.event-submit {
  align-self: flex-end;
}
</style>
