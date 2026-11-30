<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import { downloadAgentKit, getAgentKitFile, listAgentKit, type ListAgentKitResponse } from '../client'
import { saveFile } from '../utils/saveFile'
import CodeBlock from './CodeBlock.vue'

const { t } = useI18n()

const files = ref<ListAgentKitResponse>([])
const downloading = ref<string | null>(null)
const error = ref<string | null>(null)
const commandShown = ref(false)

// Replaces the tower files only : the other skills and the CLAUDE.md of the user stay untouched
const command = computed(() =>
  [
    'tmp=$(mktemp)',
    `curl -fsSL ${window.location.origin}/api/agent-kit/archive -o "$tmp"`,
    'mkdir -p ~/.claude/skills ~/tower',
    'rm -rf ~/.claude/skills/tower-* ~/.claude/tower_*.md',
    'unzip -oq "$tmp" -x tower-connector.pyz -d ~/.claude',
    'unzip -oq "$tmp" tower-connector.pyz -d ~/tower',
  ].join(' && ') + '; rm -f "$tmp"',
)

onMounted(async () => {
  const { data } = await listAgentKit()
  if (!data) error.value = t('docs.agentKit.loadError')
  files.value = data ?? []
})

async function download(name: string, filename: string, request: () => Promise<{ data?: unknown }>) {
  downloading.value = name
  error.value = null
  const { data } = await request()
  downloading.value = null

  if (data instanceof Blob) saveFile(data, filename)
  else error.value = t('docs.agentKit.downloadError')
}

function downloadArchive() {
  return download('archive', 'tower-agent-kit.zip', () => downloadAgentKit({ parseAs: 'blob' }))
}

function downloadFile(file: ListAgentKitResponse[number]) {
  const name = file.name ?? ''
  return download(name, (file.path ?? name).split('/').at(-1) ?? name, () => getAgentKitFile({ path: { name }, parseAs: 'blob' }))
}
</script>

<template>
  <Message v-if="error" class="kit-error" severity="error" :closable="false">{{ error }}</Message>

  <div class="kit-actions">
    <Button :label="t('docs.agentKit.downloadAll')" icon="pi pi-download" :loading="downloading === 'archive'" @click="downloadArchive" />
    <Button
      :label="t('docs.agentKit.command')"
      icon="pi pi-code"
      severity="secondary"
      outlined
      :aria-expanded="commandShown"
      @click="commandShown = !commandShown"
    />
  </div>

  <div v-if="commandShown" class="kit-command">
    <p>{{ t('docs.agentKit.commandHint') }}</p>
    <CodeBlock :code="command" language="bash" />
  </div>

  <ul class="kit-files">
    <li v-for="file in files" :key="file.name">
      <div class="kit-file-main">
        <code>{{ file.path }}</code>
        <Tag :value="t(`docs.agentKit.kind.${file.kind}`)" severity="secondary" />
      </div>
      <small>{{ file.description }}</small>
      <Button
        icon="pi pi-download"
        severity="secondary"
        text
        rounded
        size="small"
        class="kit-file-download"
        :loading="downloading === file.name"
        :aria-label="t('docs.agentKit.download', { name: file.name })"
        :title="t('docs.agentKit.download', { name: file.name })"
        @click="downloadFile(file)"
      />
    </li>
  </ul>
</template>

<style scoped>
.kit-error {
  margin-bottom: 0.75rem;
}

.kit-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
}

.kit-command p {
  margin: 0.75rem 0 0.5rem;
  color: var(--p-text-muted-color);
}

.kit-files {
  display: flex;
  flex-direction: column;
  margin: 1rem 0 0;
  padding: 0;
  list-style: none;
}

.kit-files li {
  display: grid;
  grid-template-columns: 1fr auto;
  align-items: center;
  gap: 0.25rem 0.75rem;
  padding: 0.625rem 0;
  border-bottom: 1px solid var(--p-content-border-color);
}

.kit-files li:last-child {
  border-bottom: 0;
}

.kit-file-main {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.5rem;
}

.kit-files small {
  grid-column: 1;
  color: var(--p-text-muted-color);
}

.kit-file-download {
  grid-column: 2;
  grid-row: 1 / span 2;
}
</style>
