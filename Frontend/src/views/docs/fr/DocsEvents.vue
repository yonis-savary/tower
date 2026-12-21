<script setup lang="ts">
import CodeBlock from '../../../components/CodeBlock.vue'
import EventPayloadExamples from '../../../components/EventPayloadExamples.vue'
import type { DocPage } from '../pages'

defineEmits<{ open: [page: DocPage] }>()

const quickActionExample = `
{
  "title": "Déploiement {{env=prod}}",
  "ticket": {{ticket}},
  "env": "{{env}}"
}
`
</script>

<template>
  <h2>Événements</h2>
  <p class="lead">Ce que Tower envoie aux appareils connectés, quand, et avec quelles données.</p>

  <h3>Recevoir un événement</h3>
  <p>
    Un appareil reçoit les événements que sa configuration <strong>écoute</strong>, et le connecteur lance pour chacun les
    commandes de ses handlers, avec le message complet en JSON sur leur entrée standard :
    <code>type</code>, <code>id</code> (ligne d'historique), <code>delivery</code>, <code>workspace</code>,
    <code>event</code> et <code>payload</code>. Tout est détaillé dans
    <a href="#" @click.prevent="$emit('open', 'connector')">Connecteur</a> ; cette page décrit le <code>payload</code> de
    chaque événement.
  </p>

  <p>
    Un flow reçoit le même <code>payload</code>, sur la sortie de son bloc <em>Évènement reçu</em>. Dans l'éditeur de
    flows, la section <em>Catalogue</em> montre l'exemple de chaque événement ci-dessous.
  </p>

  <h3>Tâches</h3>
  <p>
    Toujours présents : <code>task</code> (identifiant), <code>title</code>, <code>status</code> et <code>sprint</code>
    (identifiant, <code>null</code> dans le backlog). Les statuts sont <code>todo</code>, <code>in_progress</code>,
    <code>in_review</code>, <code>finalizing</code>, <code>done</code> et <code>cancelled</code>.
  </p>
  <table>
    <thead><tr><th>Événement</th><th>Quand</th><th>Champs en plus</th></tr></thead>
    <tbody>
      <tr><td><code>task.created</code></td><td>une tâche est créée</td><td></td></tr>
      <tr><td><code>task.updated</code></td><td>son titre ou sa description change</td><td><code>previous_title</code></td></tr>
      <tr><td><code>task.status_changed</code></td><td>son statut change</td><td><code>from</code>, <code>to</code></td></tr>
      <tr><td><code>task.sprint_changed</code></td><td>elle change de sprint</td><td><code>from</code>, <code>to</code> : noms des sprints, <code>null</code> pour le backlog</td></tr>
    </tbody>
  </table>
  <EventPayloadExamples :types="['task.created', 'task.updated', 'task.status_changed', 'task.sprint_changed']" />

  <h3>Sprints</h3>
  <p><code>sprint</code> (identifiant) et <code>name</code>.</p>
  <table>
    <thead><tr><th>Événement</th><th>Quand</th></tr></thead>
    <tbody>
      <tr><td><code>sprint.created</code></td><td>un sprint est planifié</td></tr>
      <tr><td><code>sprint.opened</code></td><td>il devient actif, à côté des autres sprints actifs</td></tr>
      <tr><td><code>sprint.closed</code></td><td>il est clôturé</td></tr>
      <tr><td><code>sprint.link_added</code>, <code>sprint.link_updated</code>, <code>sprint.link_removed</code></td><td>un lien du sprint est ajouté, modifié ou retiré ; <code>link</code> : son libellé, ou son adresse</td></tr>
      <tr><td><code>sprint.doc_page_added</code>, <code>sprint.doc_page_removed</code></td><td>une page de doc est liée au sprint ou retirée ; <code>page</code> : son titre</td></tr>
      <tr><td><code>sprint.diagram_added</code>, <code>sprint.diagram_removed</code></td><td>un diagramme est lié au sprint ou retiré ; <code>diagram</code> : son titre</td></tr>
    </tbody>
  </table>

<EventPayloadExamples :types="['sprint.created', 'sprint.opened', 'sprint.closed', 'sprint.link_added', 'sprint.link_updated', 'sprint.link_removed', 'sprint.doc_page_added', 'sprint.doc_page_removed', 'sprint.diagram_added', 'sprint.diagram_removed']" />

  <h3>Merge requests</h3>
  <p>
    Toujours présents : <code>source</code> (<code>bitbucket</code> ou <code>github</code>), <code>id</code>, <code>repository</code>,
    <code>title</code> et <code>url</code>. Ces événements viennent de la synchronisation, toutes les 5 minutes.
  </p>
  <table>
    <thead><tr><th>Événement</th><th>Quand</th><th>Champs en plus</th></tr></thead>
    <tbody>
      <tr><td><code>pr.opened</code></td><td>une merge request s'ouvre</td><td></td></tr>
      <tr><td><code>pr.merged</code></td><td>elle est fusionnée</td><td></td></tr>
      <tr><td><code>pr.declined</code></td><td>elle se ferme autrement : refusée, remplacée, introuvable</td><td><code>state</code>, <code>null</code> si introuvable</td></tr>
      <tr><td><code>pr.pipeline.failed</code></td><td>son pipeline passe en échec</td><td><code>from</code>, <code>to</code></td></tr>
      <tr><td><code>pr.pipeline.succeeded</code></td><td>son pipeline réussit</td><td><code>from</code>, <code>to</code></td></tr>
      <tr><td><code>pr.review.approved</code></td><td>un relecteur approuve</td><td><code>reviewer</code></td></tr>
      <tr><td><code>pr.review.changes_requested</code></td><td>un relecteur demande des changements</td><td><code>reviewer</code></td></tr>
      <tr><td><code>pr.commented</code></td><td>de nouveaux commentaires arrivent</td><td><code>count</code> (les nouveaux), <code>from</code>, <code>to</code></td></tr>
      <tr><td><code>pr.pushed</code></td><td>un nouveau commit arrive sur la branche source</td><td><code>branch</code>, <code>from</code>, <code>to</code> (commits)</td></tr>
      <tr><td><code>pr.ready</code></td><td>elle quitte l'état brouillon</td><td></td></tr>
      <tr><td><code>pr.retargeted</code></td><td>sa branche cible change</td><td><code>from</code>, <code>to</code></td></tr>
    </tbody>
  </table>

<EventPayloadExamples :types="['pr.opened', 'pr.merged', 'pr.declined', 'pr.pipeline.failed', 'pr.pipeline.succeeded', 'pr.review.approved', 'pr.review.changes_requested', 'pr.commented', 'pr.pushed', 'pr.ready', 'pr.retargeted']" />

  <h3>Tickets Jira</h3>
  <p>
    Toujours présents : <code>source</code> (<code>jira</code>), <code>key</code>, <code>summary</code> et
    <code>url</code>. Seuls <strong>tes</strong> tickets, ceux assignés au compte du token, émettent des événements : les
    autres tickets du board s'affichent sans rien envoyer. Synchronisation toutes les 5 minutes.
  </p>
  <table>
    <thead><tr><th>Événement</th><th>Quand</th><th>Champs en plus</th></tr></thead>
    <tbody>
      <tr><td><code>jira.issue.assigned</code></td><td>un ticket du board devient le tien</td><td></td></tr>
      <tr><td><code>jira.issue.done</code></td><td>un des tiens est terminé : catégorie « terminé » ou dernière colonne du board</td><td><code>status</code></td></tr>
      <tr><td><code>jira.issue.unassigned</code></td><td>un des tiens ne l'est plus : réassigné, sorti du board, supprimé</td><td><code>status</code>, <code>assignee</code></td></tr>
      <tr><td><code>jira.issue.status_changed</code></td><td>son statut change, dans Jira ou par un glisser-déposer dans Tower</td><td><code>from</code>, <code>to</code>, <code>from_category</code>, <code>to_category</code></td></tr>
      <tr><td><code>jira.issue.sprint_changed</code></td><td>il change de sprint</td><td><code>from</code>, <code>to</code> : noms, <code>null</code> sans sprint</td></tr>
      <tr><td><code>jira.issue.priority_changed</code></td><td>sa priorité change</td><td><code>from</code>, <code>to</code></td></tr>
      <tr><td><code>jira.issue.updated</code></td><td>son résumé ou son type change</td><td><code>fields</code>, <code>previous_summary</code></td></tr>
    </tbody>
  </table>
  <p>Les catégories valent <code>todo</code>, <code>in_progress</code> ou <code>done</code>.</p>
  <EventPayloadExamples :types="['jira.issue.assigned', 'jira.issue.done', 'jira.issue.unassigned', 'jira.issue.status_changed', 'jira.issue.sprint_changed', 'jira.issue.priority_changed', 'jira.issue.updated']" />

  <h3>Agenda</h3>
  <p>
    L'élément : <code>item</code> (identifiant), <code>title</code>, <code>starts_at</code>, <code>ends_at</code>,
    <code>all_day</code>, <code>link</code>, <code>color</code>, <code>recurrence</code> (<code>null</code> pour un
    élément unique) et <code>participants</code> (<code>id</code>, <code>email</code> ; vide s'il concerne tout le monde).
  </p>
  <table>
    <thead><tr><th>Événement</th><th>Quand</th><th>Champs en plus</th></tr></thead>
    <tbody>
      <tr><td><code>agenda.item.created</code></td><td>un élément est créé</td><td></td></tr>
      <tr><td><code>agenda.item.updated</code></td><td>il est modifié</td><td>pour une occurrence ou les suivantes d'une série : <code>series</code> (identifiant de la série), <code>occurrence</code> (jour), <code>scope</code></td></tr>
      <tr><td><code>agenda.item.deleted</code></td><td>il est supprimé</td><td>pour une occurrence ou les suivantes : <code>occurrence</code>, <code>scope</code></td></tr>
      <tr><td><code>agenda.item.upcoming</code></td><td>il commence bientôt, selon le rappel du workspace ; jamais pour un élément sur la journée</td><td><code>minutes</code>, et <code>occurrence</code> pour un élément récurrent</td></tr>
    </tbody>
  </table>
  <p>Les portées valent <code>occurrence</code> et <code>following</code>.</p>
<EventPayloadExamples :types="['agenda.item.created', 'agenda.item.updated', 'agenda.item.deleted', 'agenda.item.upcoming']" />

  <h3>Connexions</h3>
  <p>
    <code>user</code> (identifiant) et <code>email</code>, envoyés à chaque workspace du compte.
    <code>user.login_failed</code> n'est envoyé que si l'adresse est celle d'un compte.
  </p>
  <table>
    <thead><tr><th>Événement</th><th>Quand</th></tr></thead>
    <tbody>
      <tr><td><code>user.logged_in</code></td><td>quelqu'un se connecte</td></tr>
      <tr><td><code>user.login_failed</code></td><td>une connexion échoue sur un compte existant</td></tr>
    </tbody>
  </table>
<EventPayloadExamples :types="['user.logged_in', 'user.login_failed']" />

  <h3>Discussion IA</h3>
  <p>
    <code>ai.discuss</code> part quand tu cliques sur <em>Discuter</em>, sur un ticket Jira ou une tâche liée à un ticket.
    Le ticket est relu dans Jira à ce moment-là ; la description et les 20 derniers commentaires sont en texte wiki Jira.
    Un handler qui l'écoute peut par exemple ouvrir une session Claude Code avec ce contenu.
  </p>
  <EventPayloadExamples :types="['ai.discuss']" />

  <h3>Événements lancés à la main</h3>
  <p>
    Depuis l'écran Événements, ou par une quick-action : le type et le payload sont ceux que tu as saisis. Dans
    l'Historique, ils apparaissent comme <em>Évènement lancé</em>.
  </p>
  <p>
    Le payload d'une quick-action peut avoir des paramètres : <code v-pre>{{ticket}}</code>, ou
    <code v-pre>{{env=prod}}</code> avec une valeur par défaut. Chaque lancement demande leurs valeurs, la même valeur
    remplace toutes les occurrences d'un paramètre, puis Tower vérifie que le résultat est un objet JSON. Le
    remplacement se fait dans le texte : entre guillemets, la valeur reste une chaîne ; hors guillemets, elle doit être
    du JSON, si bien que <code>5</code> donne un nombre, <code>true</code> un booléen et <code>{"a": 1}</code> un objet.
  </p>
  <CodeBlock :code="quickActionExample" language="json" filename="deploy.start" />

  <h3>Ce qui n'est pas envoyé</h3>
  <p>
    Les connexions et déconnexions d'appareils, et la création ou la révocation des configurations, sont seulement écrites
    dans l'Historique.
  </p>
</template>

