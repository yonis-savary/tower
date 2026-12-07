<script setup lang="ts">
import { computed, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import AutomationNotifications from '../components/AutomationNotifications.vue'
import AutomationSchedules from '../components/AutomationSchedules.vue'
import AutomationWebhooks from '../components/AutomationWebhooks.vue'
import PageMenu from '../components/PageMenu.vue'
import PageTitle from '../components/PageTitle.vue'
import { usePushStore } from '../stores/push'

const TABS = ['schedules', 'webhooks', 'notifications'] as const
type AutomationTab = (typeof TABS)[number]

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const push = usePushStore()

// In the address, so that a tab can be linked to and survives a reload
const tab = computed<AutomationTab>({
  get: () => TABS.find((value) => value === route.query.tab) ?? 'schedules',
  set: (value) => void router.replace({ query: { ...route.query, tab: value } }),
})

const menu = computed(() => [
  { value: 'schedules' as const, icon: 'pi pi-clock', label: t('automation.tabs.schedules') },
  { value: 'webhooks' as const, icon: 'pi pi-globe', label: t('automation.tabs.webhooks') },
  ...(push.configured ? [{ value: 'notifications' as const, icon: 'pi pi-bell', label: t('automation.tabs.notifications') }] : []),
])

const entry = computed(() => menu.value.find(({ value }) => value === tab.value))

// Without VAPID keys on the server, there is nothing to configure here
watch(
  () => [tab.value, push.configured] as const,
  ([value, configured]) => {
    if (value === 'notifications' && configured === false) tab.value = 'schedules'
  },
  { immediate: true },
)
</script>

<template>
  <PageTitle :icon="entry?.icon" :label="entry?.label ?? t('automation.title')" />

  <PageMenu v-model="tab" :items="menu" :label="t('automation.title')" />
  <div v-show="tab === 'schedules'" class="page-section">
    <AutomationSchedules />
  </div>
  <div v-show="tab === 'webhooks'" class="page-section">
    <AutomationWebhooks />
  </div>
  <div v-if="push.configured" v-show="tab === 'notifications'" class="page-section">
    <AutomationNotifications />
  </div>
</template>

