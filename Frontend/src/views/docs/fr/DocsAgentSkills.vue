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
    Des guidelines et des skills qui préparent un agent à travailler avec Tower : comment marchent les événements et les
    connecteurs, et comment ouvrir un beacon de bout en bout.
  </p>

  <h3>Le kit</h3>
  <ul>
    <li>
      <strong>Guidelines</strong> (<code>tower_*.md</code>) : à charger en permanence. Ce qu'est Tower, comment s'y connecter
      en MCP, et comment un connecteur se connecte, reçoit les événements et lance ses handlers. Un agent peut ainsi écrire
      ses propres handlers à la volée : Tower n'en fournit plus.
    </li>
    <li>
      <strong>Skills</strong> (<code>skills/tower-*/SKILL.md</code>) : chargés par l'agent quand la tâche s'y prête.
      <code>tower-beacons</code> ouvre un beacon, pose la sonde dans l'application, écoute, lit l'historique et expire le
      beacon.
    </li>
    <li>Le zip contient aussi le <strong>connecteur</strong>, dont l'agent a besoin pour écouter.</li>
  </ul>
  <p>Tout est préfixé par <code>tower</code>, pour ne pas se mélanger avec tes autres skills.</p>

  <AgentKitDownloads />

  <h3>Installer pour Claude Code</h3>
  <p>Le plus simple : le bouton <em>Commande</em> ci-dessus, à relancer pour mettre à jour. À la main :</p>
  <CodeBlock :code="install" language="bash" />
  <p>Puis charge les guidelines en ajoutant la ligne <code>@tower_guidelines.md</code> à <code>~/.claude/CLAUDE.md</code>.</p>
  <p>
    Pour un seul projet, mets-les plutôt dans son dossier <code>.claude/</code>. Un agent branché en MCP peut aussi les lire
    lui-même, sans rien installer : <code>list_agent_kit</code> et <code>get_agent_kit_file</code>
    (voir <a href="#" @click.prevent="$emit('open', 'agents')">Agents IA</a>).
  </p>

  <h3>Écouter un seul événement</h3>
  <p>
    Avec <code>--once</code>, le connecteur attend le premier événement qui correspond à <code>--event</code> (n'importe
    lequel sans), l'écrit en JSON sur une ligne sur sa sortie standard, en accuse réception et s'arrête avec le code
    <code>0</code>. Sans événement avant <code>--timeout</code> secondes, il s'arrête avec le code <code>124</code>. Aucun
    handler ne tourne.
  </p>
  <CodeBlock :code="once" language="bash" />
  <p>
    Lancé en tâche de fond par un agent, sa fin réveille l'agent avec l'événement. Un événement envoyé pendant qu'il ne
    tourne pas est perdu pour lui, pas pour l'historique : l'agent le rattrape avec <code>list_history</code>.
  </p>
</template>
