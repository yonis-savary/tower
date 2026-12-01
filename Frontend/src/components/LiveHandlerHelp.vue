<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import CodeBlock from './CodeBlock.vue'
import type { LiveHandlerLanguage } from '../utils/liveHandlers'

defineProps<{ language: LiveHandlerLanguage }>()

const { t } = useI18n()

// vue-i18n reads braces as its own placeholders : what shows them is given to the messages as parameters
const PLACEHOLDERS = '{event}, {id}, {workspace}, {payload.branch}, {payload.author.name}'
const RESULT_PLACEHOLDERS = '{stdout}, {stderr}, {exit_code}, {status}'

const JSON_FORMS = `{
    "task.created": "echo {payload.title}",
    "deploy.*": ["curl -fsS https://example.com/hook", "echo deployed"],
    "pr.pipeline.failed": {
        "run": "jq -r .payload.branch",
        "response": { "branch": "{stdout}", "ok": "{status}" },
        "next": { "type": "pipeline.reported", "payload": { "branch": "{payload.branch}" } }
    }
}`

const PYTHON_MESSAGE = `{
    "id": 4176,
    "event": "pr.pipeline.failed",
    "payload": { "branch": "main" },
    "workspace": 3,
    "config": { "announce": true },
    "handler": { "id": 12, "name": "Pipelines", "version": 4 },
    "manual": false
}`

const PYTHON_SDK = `from tower import tower

tower.message      # the message above
tower.config       # its "config"
tower.call("list_tasks")
tower.call("search_workspace", q="login")
tower.tools()      # what tower.call() reaches
tower.emit("report.ready", {"todo": 3})`
</script>

<template>
  <aside class="help">
    <template v-if="language === 'json'">
      <h3>{{ t('liveHandlers.help.jsonTitle') }}</h3>
      <p>{{ t('liveHandlers.help.jsonIntro') }}</p>
      <CodeBlock :code="JSON_FORMS" language="json" />
      <ul>
        <li>{{ t('liveHandlers.help.jsonForms') }}</li>
        <li>{{ t('liveHandlers.help.jsonPlaceholders', { placeholders: PLACEHOLDERS }) }}</li>
        <li>{{ t('liveHandlers.help.jsonResult', { placeholders: RESULT_PLACEHOLDERS }) }}</li>
        <li>{{ t('liveHandlers.help.jsonCommands') }}</li>
        <li>{{ t('liveHandlers.help.next') }}</li>
      </ul>
    </template>

    <template v-else>
      <h3>{{ t('liveHandlers.help.pythonTitle') }}</h3>
      <p>{{ t('liveHandlers.help.pythonIntro') }}</p>
      <CodeBlock :code="PYTHON_MESSAGE" language="python" />
      <p>{{ t('liveHandlers.help.sdkIntro') }}</p>
      <CodeBlock :code="PYTHON_SDK" language="python" />
      <ul>
        <li>{{ t('liveHandlers.help.pythonOutput') }}</li>
        <li>{{ t('liveHandlers.help.pythonData') }}</li>
        <li>{{ t('liveHandlers.help.pythonAccess') }}</li>
        <li>{{ t('liveHandlers.help.next') }}</li>
      </ul>
    </template>

    <p class="limits">{{ t('liveHandlers.help.limits') }}</p>
  </aside>
</template>

<style scoped>
.help {
  display: flex;
  flex-direction: column;
  gap: 0.625rem;
  min-width: 0;
  font-size: 0.8125rem;
}

.help h3 {
  margin: 0;
  font-size: 0.9375rem;
  font-weight: 600;
}

.help p,
.help ul {
  margin: 0;
}

.help ul {
  display: flex;
  flex-direction: column;
  gap: 0.375rem;
  padding-left: 1.125rem;
}

.limits {
  color: var(--p-text-muted-color);
}
</style>
