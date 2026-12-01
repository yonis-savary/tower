<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import Textarea from 'primevue/textarea'
import { useIndentedTextarea } from '../utils/textIndentation'

const code = defineModel<string>({ required: true })
defineProps<{ inputId: string; rows?: number; placeholder?: string }>()

const { t } = useI18n()
// Spaces : Python refuses a block indented with tabs and spaces mixed, and a pasted snippet brings spaces
const { tabIndents, onKeydown } = useIndentedTextarea((value) => (code.value = value), '    ')
</script>

<template>
  <div class="code-editor">
    <Textarea
      :id="inputId"
      v-model="code"
      class="code"
      :rows="rows ?? 12"
      :placeholder="placeholder"
      spellcheck="false"
      autocapitalize="off"
      autocomplete="off"
      fluid
      @keydown="onKeydown"
      @focus="tabIndents = true"
    />
    <small class="hint">{{ tabIndents ? t('codeEditor.tabIndents') : t('codeEditor.tabReleased') }}</small>
  </div>
</template>

<style scoped>
.code-editor {
  display: flex;
  flex-direction: column;
  gap: 0.25rem;
}

.code {
  font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
  font-size: 0.8125rem;
  line-height: 1.45;
  tab-size: 4;
  white-space: pre;
  overflow-x: auto;
}

.hint {
  color: var(--p-text-muted-color);
  font-size: 0.75rem;
}
</style>
