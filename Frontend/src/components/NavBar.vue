<script setup lang="ts">
import { computed, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink } from 'vue-router'
import Badge from 'primevue/badge'
import Menu from 'primevue/menu'
import AppIcon from './AppIcon.vue'
import DegradedModeNotice from './DegradedModeNotice.vue'
import WorkspaceIcon from './WorkspaceIcon.vue'
import WorkspaceMenu from './WorkspaceMenu.vue'
import { useAuthStore } from '../stores/auth'
import { useDeviceSocketStore } from '../stores/deviceSocket'
import { useWorkspaceStore } from '../stores/workspace'
import { PAGE_MENU_TARGET, useNavigation, type NavItem } from '../utils/navigation'
import { storedNumber } from '../utils/storedNumber'

// The navigation of a wide screen : the phones have MobileNav
const auth = useAuthStore()
const workspace = useWorkspaceStore()
const deviceSocket = useDeviceSocketStore()
const { t } = useI18n()
const { workspaceLabel, home, groups, accountMenuItems, socketIndicator } = useNavigation()

const screens = computed<NavItem[]>(() => [home.value, ...groups.value.flatMap(({ items }) => items)])

const workspaceMenu = useTemplateRef<InstanceType<typeof WorkspaceMenu>>('workspaceMenu')
const accountMenu = useTemplateRef<InstanceType<typeof Menu>>('accountMenu')

const DEFAULT_WIDTH = 256
const MIN_WIDTH = 224
const MAX_WIDTH = 560
const KEYBOARD_STEP = 16

const width = storedNumber('tower.navbar.width', DEFAULT_WIDTH, MIN_WIDTH, MAX_WIDTH)

function startResize(event: PointerEvent) {
  const handle = event.currentTarget as HTMLElement
  const startX = event.clientX
  const startWidth = width.value
  handle.setPointerCapture(event.pointerId)

  const move = (moved: PointerEvent) => (width.value = startWidth + moved.clientX - startX)
  const stop = () => {
    handle.removeEventListener('pointermove', move)
    handle.removeEventListener('pointerup', stop)
    handle.removeEventListener('pointercancel', stop)
  }
  handle.addEventListener('pointermove', move)
  handle.addEventListener('pointerup', stop)
  handle.addEventListener('pointercancel', stop)
}
</script>

<template>
  <nav class="navbar" :style="{ width: `${width}px` }" :aria-label="t('nav.label')">
    <button
      type="button"
      class="navbar-workspace"
      aria-haspopup="true"
      :title="workspaceLabel"
      @click="workspaceMenu?.toggle($event)"
    >
      <WorkspaceIcon :icon="workspace.current?.icon" :color="workspace.current?.accent_color" />
      <span class="navbar-workspace-name">{{ workspaceLabel }}</span>
      <i class="pi pi-angle-down" aria-hidden="true" />
    </button>
    <WorkspaceMenu ref="workspaceMenu" />

    <ul class="navbar-screens">
      <li v-for="item in screens" :key="item.name">
        <RouterLink
          v-if="item.name === 'automation'"
          :to="item.to"
          class="navbar-screen"
          :title="`${item.label} · ${socketIndicator.label}`"
          :aria-label="`${item.label} · ${socketIndicator.label}`"
        >
          <AppIcon :icon="item.icon" even />
          <Badge v-if="deviceSocket.activeDevices" :value="deviceSocket.activeDevices" severity="secondary" size="small" class="navbar-count" />
          <span :class="['navbar-socket', `navbar-socket-${deviceSocket.status}`]" :data-socket-status="deviceSocket.status" aria-hidden="true" />
        </RouterLink>
        <RouterLink v-else :to="item.to" class="navbar-screen" :title="item.label" :aria-label="item.label">
          <AppIcon :icon="item.icon" even />
          <Badge v-if="item.count" :value="item.count" severity="secondary" size="small" class="navbar-count" />
        </RouterLink>
      </li>
    </ul>

    <div :id="PAGE_MENU_TARGET" class="navbar-page-menu" />

    <DegradedModeNotice />

    <button
      type="button"
      class="navbar-account"
      aria-haspopup="true"
      :aria-label="t('nav.account')"
      :title="auth.user?.email"
      @click="accountMenu?.toggle($event)"
    >
      <i class="pi pi-user" aria-hidden="true" />
      <span class="navbar-email">{{ auth.user?.email }}</span>
      <i class="pi pi-angle-up" aria-hidden="true" />
    </button>
    <Menu ref="accountMenu" :model="accountMenuItems" popup />

    <div
      class="navbar-resize"
      role="separator"
      tabindex="0"
      aria-orientation="vertical"
      :aria-label="t('nav.resize')"
      :title="t('nav.resize')"
      :aria-valuenow="width"
      :aria-valuemin="MIN_WIDTH"
      :aria-valuemax="MAX_WIDTH"
      @pointerdown.prevent="startResize"
      @dblclick="width = DEFAULT_WIDTH"
      @keydown.left.prevent="width -= KEYBOARD_STEP"
      @keydown.right.prevent="width += KEYBOARD_STEP"
    />
  </nav>
</template>

<style scoped>
.navbar {
  position: sticky;
  top: 0;
  flex: none;
  height: 100dvh;
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
  padding: 0.75rem;
  box-sizing: border-box;
  background: var(--p-content-background);
  border-right: 1px solid var(--p-content-border-color);
}

.navbar-workspace,
.navbar-account {
  width: 100%;
  display: flex;
  align-items: center;
  gap: 0.75rem;
  padding: 0.5rem;
  box-sizing: border-box;
  border: 0;
  border-radius: var(--p-content-border-radius);
  background: transparent;
  color: var(--p-text-color);
  font: inherit;
  text-align: left;
  cursor: pointer;
}

.navbar-workspace {
  font-weight: 600;
}

.navbar-workspace .pi,
.navbar-account .pi {
  flex: none;
  color: var(--p-text-muted-color);
}

.navbar-workspace-name,
.navbar-email {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.navbar-email {
  color: var(--p-text-muted-color);
  font-size: 0.875rem;
}

.navbar-workspace:hover,
.navbar-account:hover,
.navbar-screen:hover {
  background: var(--p-content-hover-background);
}

.navbar-workspace:focus-visible,
.navbar-account:focus-visible,
.navbar-screen:focus-visible {
  outline: 2px solid var(--p-primary-color);
  outline-offset: -2px;
}

.navbar-screens {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 0.25rem;
  margin: 0;
  padding: 0 0 0.75rem;
  list-style: none;
  border-bottom: 1px solid var(--p-content-border-color);
}

.navbar-screen {
  position: relative;
  display: grid;
  place-items: center;
  height: 3rem;
  border-radius: var(--p-content-border-radius);
  color: var(--p-text-color);
  font-size: 1.375rem;
  text-decoration: none;
}

.navbar-screen.router-link-exact-active {
  background: var(--p-highlight-background);
  color: var(--p-highlight-color);
}

.navbar-count {
  position: absolute;
  top: -0.125rem;
  right: -0.125rem;
}

.navbar-socket {
  position: absolute;
  bottom: 0.3rem;
  right: 0.3rem;
  width: 0.5rem;
  height: 0.5rem;
  border-radius: 50%;
  background: var(--p-text-muted-color);
  box-shadow: 0 0 0 2px var(--p-content-background);
}

.navbar-socket-connected {
  background: light-dark(var(--p-green-600), var(--p-green-400));
}

.navbar-socket-disconnected {
  background: light-dark(var(--p-red-600), var(--p-red-400));
}

.navbar-socket-connecting {
  animation: pulse 1s ease-in-out infinite alternate;
}

@keyframes pulse {
  to {
    opacity: 0.3;
  }
}

.navbar-page-menu {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
}

.navbar-resize {
  position: absolute;
  top: 0;
  right: -0.25rem;
  bottom: 0;
  z-index: 1;
  width: 0.5rem;
  cursor: col-resize;
  touch-action: none;
}

.navbar-resize:hover,
.navbar-resize:focus-visible,
.navbar-resize:active {
  outline: none;
  background: linear-gradient(to right, transparent 0.1875rem, var(--p-primary-color) 0.1875rem, var(--p-primary-color) 0.3125rem, transparent 0.3125rem);
}

.navbar-account {
  padding-top: 0.75rem;
  border-top: 1px solid var(--p-content-border-color);
  border-radius: 0;
}
</style>
