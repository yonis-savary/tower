<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import Message from 'primevue/message'
import Textarea from 'primevue/textarea'
import { exportFlow } from '../client'

const props = defineProps<{ flow: { id: number; name: string } | null }>()
const emit = defineEmits<{ close: [] }>()

const { t } = useI18n()
const code = ref('')
const error = ref<string | null>(null)
const copied = ref(false)

watch(() => props.flow, async (flow) => {
  code.value = ''
  error.value = null
  copied.value = false
  if (!flow) return

  const { data } = await exportFlow({ path: { flow: flow.id } })
  if (data?.code) code.value = data.code
  else error.value = t('flows.share.exportError')
}, { immediate: true })

async function copy() {
  try {
    await navigator.clipboard.writeText(code.value)
    copied.value = true
  } catch {
    copied.value = false
  }
}
</script>

<template>
  <Dialog
    :visible="flow !== null"
    modal
    :header="t('flows.share.exportTitle', { name: flow?.name ?? '' })"
    :style="{ width: 'min(36rem, calc(100vw - 2rem))' }"
    @update:visible="emit('close')"
  >
    <div class="share">
      <p>{{ t('flows.share.exportHint') }}</p>
      <Message v-if="error" severity="error" :closable="false">{{ error }}</Message>
      <Textarea :model-value="code" :aria-label="t('flows.share.code')" readonly rows="6" class="code" fluid @focus="($event.target as HTMLTextAreaElement).select()" />
      <div class="actions">
        <Button :icon="copied ? 'pi pi-check' : 'pi pi-copy'" :label="t(copied ? 'flows.share.copied' : 'flows.share.copy')" :disabled="!code" @click="copy" />
      </div>
    </div>
  </Dialog>
</template>

<style scoped>
.share {
  display: flex;
  flex-direction: column;
  gap: 1rem;
}

.share p {
  margin: 0;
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
