<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Password from 'primevue/password'
import { useToast } from 'primevue/usetoast'
import { useAuthStore } from '../stores/auth'
import { createSecret, deleteSecret, listSecrets, updateSecret, type FlowSecret, type SecretOwner } from '../utils/flows'

const props = defineProps<{ owner: SecretOwner; compact?: boolean }>()
const emit = defineEmits<{ change: [secrets: FlowSecret[]] }>()

const { t, d } = useI18n()
const toast = useToast()
const auth = useAuthStore()

const secrets = ref<FlowSecret[]>([])
const error = ref<string | null>(null)
const editing = ref<FlowSecret | null>(null)
const formVisible = ref(false)
const name = ref('')
const value = ref('')
const sending = ref(false)

async function load() {
  error.value = null
  const { data } = await listSecrets(props.owner)
  if (!data) {
    error.value = t('flows.secrets.loadError')
    return
  }

  secrets.value = data
  emit('change', data)
}

watch(() => props.owner, () => void load(), { immediate: true, deep: true })

const isMine = (secret: FlowSecret) => secret.user === auth.user?.id

function openForm(secret: FlowSecret | null) {
  editing.value = secret
  name.value = secret?.name ?? ''
  value.value = ''
  error.value = null
  formVisible.value = true
}

// 32 bytes in hex: as strong as an HMAC-SHA256 key, and safe in a header, a URL or a JSON body unescaped
function generate() {
  const bytes = crypto.getRandomValues(new Uint8Array(32))
  value.value = Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join('')
}

async function copyValue() {
  try {
    await navigator.clipboard.writeText(value.value)
    toast.add({ severity: 'success', summary: t('flows.secrets.valueCopied'), life: 3000 })
  } catch {
    toast.add({ severity: 'error', summary: t('flows.secrets.copyError'), life: 4000 })
  }
}

async function submit() {
  sending.value = true
  const { data, error: refusal } = editing.value
    ? await updateSecret(editing.value.id, { name: name.value.trim(), ...(value.value ? { value: value.value } : {}) })
    : await createSecret(props.owner, { name: name.value.trim(), value: value.value })
  sending.value = false
  if (!data) {
    error.value = refusal?.error ?? t('flows.secrets.saveError')
    return
  }

  formVisible.value = false
  value.value = ''
  await load()
}

async function remove(secret: FlowSecret) {
  if (!window.confirm(t('flows.secrets.deleteConfirm', { name: secret.name }))) return
  const { error: refusal } = await deleteSecret(secret.id)
  if (refusal) error.value = refusal.error ?? t('flows.secrets.deleteError')
  else await load()
}
</script>

<template>
  <div :class="['secrets', { compact }]">
    <div class="secrets-intro">
      <p>{{ 'flow' in owner ? t('flows.secrets.flowDescription') : t('flows.secrets.workspaceDescription') }}</p>
      <Button v-if="!formVisible" icon="pi pi-plus" :label="t('flows.secrets.new')" size="small" @click="openForm(null)" />
    </div>

    <Message v-if="error" severity="error" :closable="false">{{ error }}</Message>

    <form v-if="formVisible" class="secrets-form" @submit.prevent="submit">
      <InputText v-model="name" :placeholder="t('flows.secrets.name')" :aria-label="t('flows.secrets.name')" maxlength="100" autocomplete="off" />
      <Password
        v-model="value"
        :placeholder="editing ? t('flows.secrets.keepValue') : t('flows.secrets.value')"
        :aria-label="t('flows.secrets.value')"
        :feedback="false"
        toggle-mask
        :input-props="{ autocomplete: 'new-password' }"
      />
      <Button type="button" icon="pi pi-refresh" severity="secondary" text rounded :aria-label="t('flows.secrets.generate')" :title="t('flows.secrets.generate')" @click="generate" />
      <Button type="button" icon="pi pi-copy" severity="secondary" text rounded :disabled="!value" :aria-label="t('flows.secrets.copyValue')" :title="t('flows.secrets.copyValue')" @click="copyValue" />
      <Button type="submit" :label="editing ? t('flows.save') : t('flows.secrets.add')" :loading="sending" :disabled="!name.trim() || (!editing && !value)" />
      <Button type="button" :label="t('flows.cancel')" severity="secondary" text @click="formVisible = false" />
    </form>

    <p v-if="secrets.length === 0 && !formVisible" class="secrets-empty">{{ t('flows.secrets.empty') }}</p>

    <ul v-else class="secrets-list">
      <li v-for="secret in secrets" :key="secret.id" class="secrets-item">
        <i class="pi pi-key" aria-hidden="true" />
        <code class="secrets-name">{{ secret.name }}</code>
        <span class="secrets-meta">{{ t('flows.secrets.by', { author: secret.author ?? '?', date: d(new Date(secret.updated_at), 'short') }) }}</span>
        <template v-if="isMine(secret)">
          <Button icon="pi pi-pencil" severity="secondary" text rounded size="small" :aria-label="t('flows.secrets.edit')" :title="t('flows.secrets.edit')" @click="openForm(secret)" />
          <Button icon="pi pi-trash" severity="secondary" text rounded size="small" :aria-label="t('flows.delete')" :title="t('flows.delete')" @click="remove(secret)" />
        </template>
        <i v-else class="pi pi-lock secrets-locked" :title="t('flows.secrets.notMine')" :aria-label="t('flows.secrets.notMine')" />
      </li>
    </ul>
  </div>
</template>

<style scoped>
.secrets.compact .secrets-intro,
.secrets.compact .secrets-form {
  flex-direction: column;
  align-items: stretch;
}

.secrets.compact .secrets-intro p {
  font-size: 0.8125rem;
}

.secrets.compact .secrets-item {
  flex-wrap: wrap;
  padding: 0.25rem 0.5rem;
}

.secrets.compact .secrets-meta {
  order: 1;
  width: 100%;
  margin-left: 0;
  font-size: 0.75rem;
}

.secrets {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
}

.secrets-intro {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 1rem;
}

.secrets-intro p,
.secrets-empty {
  margin: 0;
  max-width: 48rem;
  color: var(--p-text-muted-color);
}

.secrets-form {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.5rem;
}

.secrets-list {
  display: flex;
  flex-direction: column;
  gap: 0.375rem;
  margin: 0;
  padding: 0;
  list-style: none;
}

.secrets-item {
  display: flex;
  align-items: center;
  gap: 0.625rem;
  padding: 0.375rem 0.75rem;
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
  background: var(--p-content-background);
}

.secrets-name {
  font-weight: 600;
}

.secrets-meta {
  margin-left: auto;
  color: var(--p-text-muted-color);
  font-size: 0.8125rem;
}

.secrets-locked {
  padding: 0 0.625rem;
  color: var(--p-text-muted-color);
}
</style>
