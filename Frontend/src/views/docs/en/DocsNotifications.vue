<script setup lang="ts">
import CodeBlock from '../../../components/CodeBlock.vue'
import type { DocPage } from '../pages'

defineEmits<{ open: [page: DocPage] }>()

const keys = `
php do app:push-keys
# VAPID_PUBLIC_KEY=BAgT…
# VAPID_PRIVATE_KEY=VTyN…
`

const env = `
VAPID_PUBLIC_KEY=BAgT…
VAPID_PRIVATE_KEY=VTyN…
VAPID_SUBJECT=mailto:you@example.com
`
</script>

<template>
  <h2>Notifications</h2>
  <p class="lead">Get a notification on your phone or your computer when a chosen event happens, without a connector.</p>

  <h3>Enable a browser</h3>
  <ul>
    <li>
      In <strong>Automation → Notifications</strong>, click <em>Enable notifications</em> and accept the request of the browser.
      Do it in each workspace, on each device and each browser where you want them.
    </li>
    <li>The send button next to each browser sends a test notification.</li>
    <li>
      A browser only receives the notifications of the workspaces where you enabled it: your personal workspace can stay on
      your phone and off your work computer. It belongs to the last user logged in on it: what someone else enabled there
      is removed.
    </li>
  </ul>

  <h3>iPhone and iPad</h3>
  <p>
    Safari (iOS and iPadOS 16.4 or later) only receives notifications in Tower <strong>added to the home screen</strong>: Share
    button, then <em>Add to Home Screen</em>. Open Tower from that icon, then enable the notifications.
  </p>

  <h3>Sending a notification</h3>
  <p>
    A notification is sent by the <strong>Notify</strong> block of a flow, to the browsers of the flow's author. Its title and
    body take the same values as the other blocks (<code>{event}</code>, <code>{workspace}</code>, the linked outputs). A
    click on the notification opens Tower on the event's line, in the History.
  </p>

  <h3>Server setup</h3>
  <p>Notifications go through Web Push: without VAPID keys, the Notifications tab does not show.</p>
  <CodeBlock :code="keys" language="bash" filename="generate the keys, once" />
  <CodeBlock :code="env" language="bash" filename=".env" />
  <ul>
    <li>Changing the keys invalidates every enabled browser: each one must be enabled again.</li>
    <li>
      Web Push requires HTTPS, except on <code>localhost</code>. A notification older than an hour is no longer delivered.
    </li>
  </ul>
</template>
