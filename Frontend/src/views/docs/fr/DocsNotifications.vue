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
VAPID_SUBJECT=mailto:toi@example.com
`
</script>

<template>
  <h2>Notifications</h2>
  <p class="lead">Recevoir une notification sur ton téléphone ou ton ordinateur quand un événement choisi se produit, sans connecteur.</p>

  <h3>Activer un navigateur</h3>
  <ul>
    <li>
      Dans <strong>Automatisations → Notifications</strong>, clique sur <em>Activer les notifications</em> et accepte la demande du
      navigateur. À faire dans chaque workspace, sur chaque appareil et chaque navigateur où tu veux les recevoir.
    </li>
    <li>Le bouton d'envoi à côté de chaque navigateur envoie une notification de test.</li>
    <li>
      Un navigateur ne reçoit que les notifications des workspaces où tu l'as activé : ton workspace perso peut rester sur
      ton téléphone et hors de ton ordinateur pro. Il appartient au dernier utilisateur connecté dessus : ce qu'un autre y
      avait activé est retiré.
    </li>
  </ul>

  <h3>iPhone et iPad</h3>
  <p>
    Safari (iOS et iPadOS 16.4 ou plus) ne reçoit les notifications que dans Tower <strong>ajouté à l'écran d'accueil</strong> :
    bouton Partager, puis <em>Sur l'écran d'accueil</em>. Ouvre Tower depuis cette icône, puis active les notifications.
  </p>

  <h3>Envoyer une notification</h3>
  <p>
    Une notification part du bloc <strong>Notifier</strong> d'un flow, vers les navigateurs de l'auteur du flow. Son titre et
    son texte acceptent les mêmes valeurs que les autres blocs (<code>{event}</code>, <code>{workspace}</code>, les
    sorties reliées). Un clic sur la notification ouvre Tower sur la ligne de l'événement, dans l'Historique.
  </p>

  <h3>Mise en place du serveur</h3>
  <p>Les notifications passent par Web Push : sans clés VAPID, l'onglet Notifications n'apparaît pas.</p>
  <CodeBlock :code="keys" language="bash" filename="générer les clés, une seule fois" />
  <CodeBlock :code="env" language="bash" filename=".env" />
  <ul>
    <li>Changer les clés invalide tous les navigateurs activés : chacun devra être activé à nouveau.</li>
    <li>
      Web Push exige HTTPS, sauf sur <code>localhost</code>. Une notification vieille d'une heure n'est plus délivrée.
    </li>
  </ul>
</template>
