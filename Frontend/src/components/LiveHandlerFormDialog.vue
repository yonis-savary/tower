<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import SelectButton from 'primevue/selectbutton'
import { createLiveHandler, updateLiveHandler, type GetLiveHandlerResponse } from '../client'
import CodeEditor from './CodeEditor.vue'
import EventTypeInput from './EventTypeInput.vue'
import LiveHandlerHelp from './LiveHandlerHelp.vue'
import { parseListen, STARTERS, type LiveHandlerLanguage } from '../utils/liveHandlers'

const visible = defineModel<boolean>('visible', { required: true })
const props = defineProps<{ handler: GetLiveHandlerResponse | null }>()
const emit = defineEmits<{ saved: [handler: GetLiveHandlerResponse] }>()

const { t } = useI18n()

const LANGUAGES: { value: LiveHandlerLanguage; label: string }[] = [
  { value: 'json', label: 'HandlerJSON' },
  { value: 'python', label: 'Python' },
]

const form = ref({ name: '', language: 'python' as LiveHandlerLanguage, listen: '', source: '', config: '' })
const saving = ref(false)
const error = ref<string | null>(null)

watch(visible, (shown) => {
  if (!shown) return

  const handler = props.handler
  form.value = {
    name: handler?.name ?? '',
    language: (handler?.language as LiveHandlerLanguage | undefined) ?? 'python',
    listen: handler?.listen.join(' ') ?? '',
    source: handler?.source ?? STARTERS.python,
    config: JSON.stringify(handler?.config ?? {}, null, 4),
  }
  error.value = null
}, { immediate: true })

// A source left as the starter of the other language follows the switch ; a written one is never replaced
watch(() => form.value.language, (language, previous) => {
  const source = form.value.source.trim()
  if (previous && (source === '' || source === STARTERS[previous].trim())) form.value.source = STARTERS[language]
})

function parsedConfig(): Record<string, unknown> | null {
  const text = form.value.config.trim()
  if (text === '') return {}
  try {
    const config = JSON.parse(text)
    return config !== null && typeof config === 'object' && !Array.isArray(config) ? config : null
  } catch {
    return null
  }
}

async function save() {
  const config = parsedConfig()
  if (config === null) {
    error.value = t('liveHandlers.form.configInvalid')
    return
  }

  saving.value = true
  error.value = null
  const body = {
    name: form.value.name.trim(),
    language: form.value.language,
    listen: parseListen(form.value.listen),
    source: form.value.source,
    config,
  }
  const target = props.handler
  const { data, response, error: refused } = target
    ? await updateLiveHandler({ path: { handler: target.id }, body })
    : await createLiveHandler({ body })
  saving.value = false

  if (!data) {
    const reason = (refused as { error?: string } | undefined)?.error
    error.value = response?.status === 422 ? t('liveHandlers.form.invalid', { reason: reason ?? '' }) : t('liveHandlers.form.saveError')
    return
  }

  visible.value = false
  emit('saved', data)
}
</script>

<template>
  <Dialog
    v-model:visible="visible"
    modal
    :header="handler ? t('liveHandlers.form.editTitle', { name: handler.name }) : t('liveHandlers.form.newTitle')"
    :style="{ width: '72rem', maxWidth: 'calc(100vw - 2rem)' }"
  >
    <div class="layout">
      <form class="handler-form" @submit.prevent="save">
        <Message v-if="error" severity="error" :closable="false">{{ error }}</Message>

        <div class="row">
          <div class="field grow">
            <label for="handler-name">{{ t('liveHandlers.form.name') }}</label>
            <InputText id="handler-name" v-model="form.name" maxlength="100" required autofocus fluid />
          </div>
          <div class="field">
            <label id="handler-language">{{ t('liveHandlers.form.language') }}</label>
            <SelectButton v-model="form.language" :options="LANGUAGES" option-label="label" option-value="value" :allow-empty="false" aria-labelledby="handler-language" />
          </div>
        </div>

        <div class="field">
          <label for="handler-listen">{{ t('liveHandlers.form.listen') }}</label>
          <EventTypeInput v-model="form.listen" input-id="handler-listen" placeholder="pr.pipeline.* task.created" list suggest-patterns required />
          <small>{{ t('liveHandlers.form.listenHint') }}</small>
        </div>

        <div class="field">
          <label for="handler-source">{{ form.language === 'json' ? t('liveHandlers.form.sourceJson') : t('liveHandlers.form.sourcePython') }}</label>
          <CodeEditor v-model="form.source" input-id="handler-source" :rows="16" />
        </div>

        <div v-if="form.language === 'python'" class="field">
          <label for="handler-config">{{ t('liveHandlers.form.config') }}</label>
          <CodeEditor v-model="form.config" input-id="handler-config" :rows="4" placeholder='{ "announce": true }' />
          <small>{{ t('liveHandlers.form.configHint') }}</small>
        </div>

        <div class="actions">
          <small v-if="handler" class="muted">{{ t('liveHandlers.form.versionHint', { version: handler.version }) }}</small>
          <Button type="submit" :label="handler ? t('liveHandlers.form.save') : t('liveHandlers.form.create')" :loading="saving" />
        </div>
      </form>

      <LiveHandlerHelp :language="form.language" class="help" />
    </div>
  </Dialog>
</template>

<style scoped>
.layout {
  display: grid;
  grid-template-columns: minmax(0, 3fr) minmax(0, 2fr);
  gap: 1.5rem;
}

.handler-form,
.field {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.handler-form {
  gap: 1rem;
}

.field {
  gap: 0.375rem;
}

.field small,
.muted {
  color: var(--p-text-muted-color);
}

.row {
  display: flex;
  flex-wrap: wrap;
  gap: 1rem;
  align-items: flex-end;
}

.grow {
  flex: 1;
  min-width: 12rem;
}

.actions {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 1rem;
}

.help {
  padding-left: 1.5rem;
  border-left: 1px solid var(--p-content-border-color);
}

@media (max-width: 60rem) {
  .layout {
    grid-template-columns: minmax(0, 1fr);
  }

  .help {
    padding: 1rem 0 0;
    border-left: 0;
    border-top: 1px solid var(--p-content-border-color);
  }
}
</style>
