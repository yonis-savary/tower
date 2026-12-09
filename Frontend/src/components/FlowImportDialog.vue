<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Textarea from 'primevue/textarea'
import { importFlow } from '../client'

const visible = defineModel<boolean>('visible', { required: true })
const emit = defineEmits<{ imported: [id: number] }>()

const { t } = useI18n()
const code = ref('')
const name = ref('')
const error = ref<string | null>(null)
const importing = ref(false)

watch(visible, (open) => {
  if (!open) return
  code.value = ''
  name.value = ''
  error.value = null
})

async function submit() {
  importing.value = true
  error.value = null
  const { data, error: refusal } = await importFlow({ body: { code: code.value.trim(), name: name.value.trim() || undefined } })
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

.actions {
  display: flex;
  justify-content: flex-end;
}
</style>
