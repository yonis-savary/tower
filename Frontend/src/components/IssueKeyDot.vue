<script setup lang="ts">
import { computed } from 'vue'
import { issueKeyColors, issueKeyHue } from '../utils/issueKeyColors'

const props = defineProps<{ issueKey: string }>()

const hue = computed(() => issueKeyHue(props.issueKey))
</script>

<template>
  <span v-if="issueKeyColors" class="issue-key-dot" :style="{ '--hue': hue }" aria-hidden="true" />
</template>

<style scoped>
.issue-key-dot {
  display: inline-block;
  flex: none;
  width: 0.5rem;
  height: 0.5rem;
  margin-right: 0.3rem;
  border-radius: 50%;
  vertical-align: 0.05em;
  background: light-dark(hsl(var(--hue) 70% 45%), hsl(var(--hue) 75% 62%));
}
</style>
