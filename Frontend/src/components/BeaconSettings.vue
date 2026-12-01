<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Button from 'primevue/button'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import { expireBeacon, listBeacons, type ListBeaconsResponse } from '../client'
import { useWorkspaceStore } from '../stores/workspace'

type Beacon = ListBeaconsResponse[number]

const { t, d } = useI18n()
const workspace = useWorkspaceStore()

const beacons = ref<ListBeaconsResponse>([])
const error = ref<string | null>(null)
const expiring = ref<number | null>(null)

async function load() {
  const { data } = await listBeacons()
  error.value = data ? null : t('settings.beacons.loadError')
  beacons.value = data ?? []
}

watch(() => workspace.current?.id, (id) => { if (id) void load() }, { immediate: true })

async function expire(beacon: Beacon) {
  if (!window.confirm(t('settings.beacons.expireConfirm', { name: beacon.name }))) return

  expiring.value = beacon.id
  const { data } = await expireBeacon({ path: { beacon: beacon.id } })
  expiring.value = null
  if (!data) {
    error.value = t('settings.beacons.expireError')
    return
  }

  beacons.value = beacons.value.map((item) => (item.id === data.id ? data : item))
}
</script>

<template>
  <section class="panel">
    <h2>{{ t('settings.beacons.title') }}</h2>
    <p class="description">{{ t('settings.beacons.description') }}</p>

    <Message v-if="error" class="panel-message" severity="error" :closable="false">{{ error }}</Message>

    <p v-if="beacons.length === 0" class="description">{{ t('settings.beacons.empty') }}</p>
    <ul v-else class="beacons">
      <li v-for="beacon in beacons" :key="beacon.id">
        <div class="beacon-main">
          <strong>{{ beacon.name }}</strong>
          <Tag :value="t(beacon.active ? 'settings.beacons.active' : 'settings.beacons.expired')" :severity="beacon.active ? 'success' : 'secondary'" />
          <Tag v-if="beacon.receive_workspace" :value="t('settings.beacons.receives', { patterns: beacon.receive_workspace.join(' ') })" severity="info" />
          <Tag v-if="beacon.emit_to_workspace" :value="t('settings.beacons.emits')" severity="warn" />
        </div>
        <small>
          {{ t(beacon.active ? 'settings.beacons.expiresAt' : 'settings.beacons.expiredAt', { date: d(new Date(beacon.expired_at ?? beacon.expires_at), 'short') }) }}
          · {{ t('settings.beacons.events', { count: beacon.events }, beacon.events) }}
          ·
          <RouterLink :to="{ name: 'history', query: { parent: beacon.history } }">{{ t('settings.beacons.historyLink') }}</RouterLink>
        </small>
        <Button
          v-if="beacon.active"
          icon="pi pi-power-off"
          severity="danger"
          text
          rounded
          size="small"
          class="expire"
          :loading="expiring === beacon.id"
          :aria-label="t('settings.beacons.expire')"
          :title="t('settings.beacons.expire')"
          @click="expire(beacon)"
        />
      </li>
    </ul>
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

.panel h2 {
  margin: 0;
  font-size: 1.0625rem;
  font-weight: 600;
}

.description {
  margin: 0.25rem 0 1rem;
  color: var(--p-text-muted-color);
}

.panel-message {
  margin-bottom: 1rem;
}

.beacons {
  display: flex;
  flex-direction: column;
  margin: 1rem 0 0;
  padding: 0;
  list-style: none;
}

.beacons li {
  display: grid;
  grid-template-columns: 1fr auto;
  align-items: center;
  gap: 0.25rem 0.75rem;
  padding: 0.625rem 0;
  border-bottom: 1px solid var(--p-content-border-color);
}

.beacons li:last-child {
  border-bottom: 0;
}

.beacon-main {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.5rem;
}

.beacons small {
  grid-column: 1;
  color: var(--p-text-muted-color);
}

.expire {
  grid-column: 2;
  grid-row: 1 / span 2;
}
</style>
