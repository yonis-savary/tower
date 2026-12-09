<script setup lang="ts">
import type { DocPage } from '../pages'

defineEmits<{ open: [page: DocPage] }>()
</script>

<template>
  <h2>Help</h2>
  <p class="lead">How to connect your devices to Tower, and how to make them react to what happens in your workspaces.</p>

  <h3>In a nutshell</h3>
  <p>
    Tower gathers your tasks, your Jira tickets and your merge requests, and sends <strong>events</strong> to the connected
    devices. Each device runs the <strong>connector</strong>, a small Python program that opens the connection to Tower
    itself: no port needs to be opened on the device.
  </p>
  <p>
    When an event arrives, the connector runs a <strong>handler</strong>, a command of your choice: a notification, a
    script, or a handler an agent writes for you on the fly.
  </p>

  <h3>Getting started</h3>
  <ol>
    <li>Open <strong>Automation</strong>, <em>Configurations</em> tab.</li>
    <li>Download the connector.</li>
    <li>Create a configuration: it gives the file that identifies the device to Tower.</li>
    <li>Run the connector with this file, by hand or <a href="#" @click.prevent="$emit('open', 'linux-service')">as a service</a>.</li>
  </ol>

  <h3>Pages</h3>
  <ul>
    <li>
      <a href="#" @click.prevent="$emit('open', 'connector')">Connector</a>: running it, choosing the events it receives,
      writing handlers and what they receive.
    </li>
    <li>
      <a href="#" @click.prevent="$emit('open', 'events')">Events</a>: everything Tower sends to the devices, when, and with
      which data.
    </li>
    <li>
      <strong>Automation</strong>: graph flows, triggered by an event, a webhook (GitHub, Bitbucket, your CI, a script) or a
      schedule, that launch events, scripts, HTTP calls or notifications.
    </li>
    <li>
      <a href="#" @click.prevent="$emit('open', 'integrations')">Integrations</a>: plugging in Jira, Bitbucket and GitHub, which token
      to create and what Tower reads.
    </li>
    <li>
      <a href="#" @click.prevent="$emit('open', 'linux-service')">Run the connector as a Linux service</a>: restart it
      automatically with each session, with systemd.
    </li>
    <li>
      <a href="#" @click.prevent="$emit('open', 'linux-server')">The connector on a headless server</a>: start it at boot and
      keep it running once your SSH sessions close, with its handlers and the commands that need root.
    </li>
  </ul>
</template>
