<script setup lang="ts">
import AgentKitDownloads from '../../../components/AgentKitDownloads.vue'
import CodeBlock from '../../../components/CodeBlock.vue'
import type { DocPage } from '../pages'

defineEmits<{ open: [page: DocPage] }>()

const install = `
unzip tower-agent-kit.zip -d tower-agent-kit
mkdir -p ~/.claude/skills ~/tower
cp tower-agent-kit/tower_guidelines.md ~/.claude/
cp -r tower-agent-kit/skills/tower-* ~/.claude/skills/
cp tower-agent-kit/tower-connector.pyz ~/tower/
`

const once = 'python3 tower-connector.pyz config.json --once --event "probe.*" --timeout 1800'
</script>

<template>
  <h2>Agent Skills</h2>
  <p class="lead">
    Guidelines and skills that prepare an agent to work with Tower: how events and connectors work, and how to wire a
    beacon end to end.
  </p>

  <h3>The kit</h3>
  <ul>
    <li>
      <strong>Guidelines</strong> (<code>tower_*.md</code>): always loaded. What Tower is, how to reach it through MCP, and
      how a connector connects, receives events and runs its handlers. An agent can then write its own handlers on the
      fly: Tower no longer ships one.
    </li>
    <li>
      <strong>Skills</strong> (<code>skills/tower-*/SKILL.md</code>): loaded by the agent when the task calls for them.
      <code>tower-beacons</code> opens a beacon, places the probe in the application, listens, reads the history and
      expires the beacon.
    </li>
    <li>The zip also holds the <strong>connector</strong>, which the agent needs to listen.</li>
  </ul>
  <p>Everything is prefixed with <code>tower</code>, so that it does not mix with your other skills.</p>

  <AgentKitDownloads />

  <h3>Install for Claude Code</h3>
  <p>The simplest: the <em>Command</em> button above, to run again to update. By hand:</p>
  <CodeBlock :code="install" language="bash" />
  <p>Then load the guidelines by adding the line <code>@tower_guidelines.md</code> to <code>~/.claude/CLAUDE.md</code>.</p>
  <p>
    For a single project, put them in its <code>.claude/</code> directory instead. An agent connected through MCP can also
    read them by itself, with nothing installed: <code>list_agent_kit</code> and <code>get_agent_kit_file</code>
    (see <a href="#" @click.prevent="$emit('open', 'agents')">AI agents</a>).
  </p>

  <h3>Waiting for a single event</h3>
  <p>
    With <code>--once</code>, the connector waits for the first event matching <code>--event</code> (any event without
    it), writes it as one JSON line on its standard output, acknowledges it and exits with code <code>0</code>. With no
    event before <code>--timeout</code> seconds, it exits with code <code>124</code>. No handler runs.
  </p>
  <CodeBlock :code="once" language="bash" />
  <p>
    Run in the background by an agent, its end wakes the agent with the event. An event sent while it is not running is
    lost for it, not for the history: the agent catches up with <code>list_history</code>.
  </p>
</template>
