<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import AutomationDevices from '../components/AutomationDevices.vue'
import AutomationFlows from '../components/AutomationFlows.vue'
import AutomationLaunch from '../components/AutomationLaunch.vue'
import AutomationNotifications from '../components/AutomationNotifications.vue'
import AutomationQuickActions from '../components/AutomationQuickActions.vue'
import ConnectDevicePanel from '../components/ConnectDevicePanel.vue'
import PageMenu from '../components/PageMenu.vue'
import PageTitle from '../components/PageTitle.vue'
import { useDeviceSocketStore } from '../stores/deviceSocket'
import { usePushStore } from '../stores/push'

const TABS = ['devices', 'configurations', 'notifications', 'flows', 'quick-actions', 'launch'] as const
type AutomationTab = (typeof TABS)[number]

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const push = usePushStore()
const deviceSocket = useDeviceSocketStore()

const quickActionCount = ref<number | undefined>(undefined)

// In the address, so that a tab can be linked to and survives a reload
const tab = computed<AutomationTab>({
  get: () => TABS.find((value) => value === route.query.tab) ?? 'devices',
  set: (value) => void router.replace({ query: { ...route.query, tab: value } }),
})

const menu = computed(() => {
  const connectivity = t('automation.groups.connectivity')
  const events = t('automation.groups.events')

  return [
    { value: 'devices' as const, icon: 'pi pi-desktop', label: t('automation.tabs.devices'), count: deviceSocket.activeDevices, group: connectivity },
    { value: 'configurations' as const, icon: 'pi pi-download', label: t('automation.tabs.configurations'), group: connectivity },
    ...(push.configured ? [{ value: 'notifications' as const, icon: 'pi pi-bell', label: t('automation.tabs.notifications'), group: connectivity }] : []),
    { value: 'flows' as const, icon: 'pi pi-sitemap', label: t('automation.tabs.flows'), group: connectivity },
    { value: 'quick-actions' as const, icon: 'pi pi-bolt', label: t('events.quickActionsTitle'), count: quickActionCount.value, group: events },
    { value: 'launch' as const, icon: 'pi pi-send', label: t('events.manualTitle'), group: events },
  ]
})

const entry = computed(() => menu.value.find(({ value }) => value === tab.value))

// Without VAPID keys on the server, there is nothing to configure here
watch(
  () => [tab.value, push.configured] as const,
  ([value, configured]) => {
    if (value === 'notifications' && configured === false) tab.value = 'devices'
  },
  { immediate: true },
)
</script>

<template>
  <PageTitle :icon="entry?.icon" :label="entry?.label ?? t('automation.title')" />

  <PageMenu v-model="tab" :items="menu" :label="t('automation.title')" />
  <div v-show="tab === 'devices'" class="page-section">
    <AutomationDevices />
  </div>
  <div v-show="tab === 'configurations'" class="page-section">
    <section class="panel">
      <ConnectDevicePanel />
    </section>
  </div>
  <div v-if="push.configured" v-show="tab === 'notifications'" class="page-section">
    <AutomationNotifications />
  </div>
  <div v-show="tab === 'flows'" class="page-section">
    <AutomationFlows />
  </div>
  <div v-show="tab === 'quick-actions'" class="page-section">
    <AutomationQuickActions @count="quickActionCount = $event" />
  </div>
  <div v-show="tab === 'launch'" class="page-section">
    <AutomationLaunch />
  </div>
</template>

<style scoped>
.panel {
  margin-bottom: 1.25rem;
  padding: var(--panel-padding);
  background: var(--p-content-background);
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
}
</style>
