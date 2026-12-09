<script setup lang="ts">
import type { DocPage } from '../pages'

defineEmits<{ open: [page: DocPage] }>()
</script>

<template>
  <h2>Aide</h2>
  <p class="lead">Comment brancher tes appareils sur Tower, et comment les faire réagir à ce qui se passe dans tes workspaces.</p>

  <h3>En deux mots</h3>
  <p>
    Tower centralise tes tâches, tes tickets Jira et tes merge requests, et envoie des <strong>événements</strong> aux
    appareils connectés. Chaque appareil fait tourner le <strong>connecteur</strong>, un petit programme Python qui ouvre
    lui-même la connexion vers Tower : aucun port n'est à ouvrir côté appareil.
  </p>
  <p>
    Quand un événement arrive, le connecteur lance un <strong>handler</strong>, une commande de ton choix : une
    notification, un script, ou un handler qu'un agent t'écrit à la volée.
  </p>

  <h3>Pour commencer</h3>
  <ol>
    <li>Ouvre <strong>Automatisations</strong>, onglet <em>Configurations</em>.</li>
    <li>Télécharge le connecteur.</li>
    <li>Crée une configuration : elle donne le fichier qui identifie l'appareil auprès de Tower.</li>
    <li>Lance le connecteur avec ce fichier, à la main ou <a href="#" @click.prevent="$emit('open', 'linux-service')">en service</a>.</li>
  </ol>

  <h3>Pages</h3>
  <ul>
    <li>
      <a href="#" @click.prevent="$emit('open', 'connector')">Connecteur</a> : le lancer, choisir les événements reçus, écrire
      ses handlers et ce qu'ils reçoivent.
    </li>
    <li>
      <a href="#" @click.prevent="$emit('open', 'events')">Événements</a> : tout ce que Tower envoie aux appareils, quand, et
      avec quelles données.
    </li>
    <li>
      <strong>Automatisations</strong> : des flows en graphe, déclenchés par un événement, un webhook (GitHub, Bitbucket, ta
      CI, un script) ou une planification, qui lancent des événements, des scripts, des appels HTTP ou des notifications.
    </li>
    <li>
      <a href="#" @click.prevent="$emit('open', 'integrations')">Intégrations</a> : brancher Jira, Bitbucket et GitHub, quel token
      créer et ce que Tower en lit.
    </li>
    <li>
      <a href="#" @click.prevent="$emit('open', 'linux-service')">Lancer le connecteur en service sous Linux</a> : le relancer
      automatiquement à chaque session, avec systemd.
    </li>
    <li>
      <a href="#" @click.prevent="$emit('open', 'linux-server')">Le connecteur sur un serveur sans écran</a> : le démarrer au
      boot et le garder en marche après la fermeture de tes sessions SSH, avec ses handlers et les commandes qui demandent root.
    </li>
  </ul>
</template>
