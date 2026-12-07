<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import { useToast } from 'primevue/usetoast'
import { deletePushSubscription, testPushSubscription, type ListPushSubscriptionsResponse } from '../client'
import { usePushStore } from '../stores/push'
import { useWorkspaceStore } from '../stores/workspace'
import { describeUserAgent } from '../utils/push'

type Subscription = ListPushSubscriptionsResponse[number]

const { t, d } = useI18n()
const toast = useToast()
const push = usePushStore()
const workspace = useWorkspaceStore()

const error = ref<string | null>(null)
const switching = ref(false)

watch(() => workspace.current?.id, (id) => { if (id) void push.loadSubscriptions() }, { immediate: true })

async function enable() {
  switching.value = true
  error.value = null
  const enabled = await push.enable().catch(() => false)
  switching.value = false
  if (!enabled && push.state !== 'denied') error.value = t('notifications.enableError')
}

async function disable() {
  switching.value = true
  await push.disable().catch(() => undefined)
  switching.value = false
}

function browserName(subscription: Subscription): string {
  return describeUserAgent(subscription.user_agent) ?? t('notifications.unknownBrowser')
}

async function test(subscription: Subscription) {
  error.value = null
  const { response } = await testPushSubscription({
    path: { subscription: subscription.id },
    body: { title: 'Tower', body: t('notifications.testBody') },
  })
  await push.loadSubscriptions()

  if (response?.ok) toast.add({ severity: 'success', summary: t('notifications.testSent'), life: 3000 })
  else error.value = t('notifications.testError')
}

async function forget(subscription: Subscription) {
  if (subscription.endpoint === push.endpoint) return disable()
  if (!window.confirm(t('notifications.forgetConfirm', { browser: browserName(subscription), workspace: workspace.current?.name }))) return

  await deletePushSubscription({ path: { subscription: subscription.id } })
  await push.loadSubscriptions()
}
</script>

<template>
  <Message v-if="error" class="panel-error" severity="error" :closable="false">{{ error }}</Message>

  <section class="panel">
    <header class="panel-header">
      <div>
        <h2 class="panel-title">{{ t('notifications.browserTitle') }}</h2>
        <p class="description">{{ t(`notifications.state.${push.state}`, { workspace: workspace.current?.name }) }}</p>
      </div>
      <Button
        v-if="push.state === 'disabled'"
        :label="t('notifications.enable')"
        icon="pi pi-bell"
        size="small"
        :loading="switching"
        @click="enable"
      />
      <Button
        v-else-if="push.state === 'enabled'"
        :label="t('notifications.disable')"
        icon="pi pi-bell-slash"
        severity="secondary"
        size="small"
        :loading="switching"
        @click="disable"
      />
    </header>

    <div v-if="push.subscriptions?.length" class="table-wrapper">
      <table class="list">
        <thead>
          <tr>
            <th>{{ t('notifications.browser') }}</th>
            <th>{{ t('notifications.lastSuccess') }}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          <tr v-for="subscription in push.subscriptions" :key="subscription.id">
            <td>
              {{ browserName(subscription) }}
              <Tag v-if="subscription.endpoint === push.endpoint" class="this-browser" :value="t('notifications.thisBrowser')" severity="info" />
            </td>
            <td class="muted">
              {{ subscription.last_success_at ? d(new Date(subscription.last_success_at), 'short') : t('notifications.never') }}
            </td>
            <td>
              <div class="buttons">
                <Button icon="pi pi-send" severity="secondary" text size="small" :aria-label="t('notifications.test')" :title="t('notifications.test')" @click="test(subscription)" />
                <Button icon="pi pi-trash" severity="secondary" text size="small" :aria-label="t('notifications.forget')" :title="t('notifications.forget')" @click="forget(subscription)" />
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </section>
</template>

<style scoped>
.panel {
  margin-bottom: 1.25rem;
  padding: var(--panel-padding);
  background: var(--p-content-background);
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
}

.panel-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 1rem;
  margin-bottom: 1rem;
}

.panel-header :deep(button) {
  flex: none;
}

.panel-title {
  margin: 0 0 0.25rem;
  font-size: 1.0625rem;
  font-weight: 600;
}

.panel-error {
  margin-bottom: 0.75rem;
}

.description,
.muted {
  margin: 0;
  color: var(--p-text-muted-color);
}

.table-wrapper {
  overflow-x: auto;
}

.list {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.875rem;
}

.list th,
.list td {
  padding: 0.375rem 0.5rem;
  border-bottom: 1px solid var(--p-content-border-color);
  text-align: left;
  vertical-align: middle;
}

.list th {
  color: var(--p-text-muted-color);
  font-weight: 500;
  white-space: nowrap;
}

.list tbody tr:last-child td {
  border-bottom: 0;
}

.this-browser {
  margin-left: 0.5rem;
}

.buttons {
  display: flex;
  justify-content: flex-end;
  gap: 0.125rem;
}
</style>
