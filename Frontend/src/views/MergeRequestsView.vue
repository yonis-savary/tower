<script setup lang="ts">
import { storeToRefs } from 'pinia'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink } from 'vue-router'
import Button from 'primevue/button'
import Tag from 'primevue/tag'
import { useToast } from 'primevue/usetoast'
import { syncBitbucketIntegration } from '../client'
import { PULL_REQUEST_ICON } from '../components/AppIcon.vue'
import EmptyState from '../components/EmptyState.vue'
import IssueKeyDot from '../components/IssueKeyDot.vue'
import PageMenu from '../components/PageMenu.vue'
import PageTitle from '../components/PageTitle.vue'
import PullRequestTree from '../components/PullRequestTree.vue'
import { usePullRequestsStore, type PullRequest } from '../stores/pullRequests'
import { useWorkspaceStore } from '../stores/workspace'
import { syncGitHubIntegration } from '../utils/github'

type Row = { pullRequest: PullRequest; depth: number }

const pipelineIcons: Record<string, string> = {
  success: 'pi-check-circle',
  failed: 'pi-times-circle',
  running: 'pi-spin pi-spinner',
  pending: 'pi-clock',
}

const { t } = useI18n()
const toast = useToast()
const workspace = useWorkspaceStore()

const store = usePullRequestsStore()
const { pullRequests, approvals, loaded } = storeToRefs(store)

watch(() => workspace.current?.id, (id) => { if (id) void store.load() }, { immediate: true })

const syncing = ref(false)

async function synchronize() {
  syncing.value = true
  // Each forge answers 404 when it is not set up
  const results = await Promise.all([syncBitbucketIntegration(), syncGitHubIntegration()])
  await store.load()
  syncing.value = false

  const synced = results.flatMap(({ data }) => (data ? [data] : []))
  if (!synced.length) toast.add({ severity: 'error', summary: t('mergeRequests.syncError'), life: 5000 })
  synced.forEach(({ last_error }) => { if (last_error) toast.add({ severity: 'warn', summary: last_error, life: 8000 }) })
}

/** A pull request is the child of the open one whose source branch it targets. */
function toRows(open: PullRequest[]): Row[] {
  const sources = new Set(open.map(({ source_branch }) => source_branch))
  const rows: Row[] = []
  const visited = new Set<number>()

  function visit(pullRequest: PullRequest, depth: number) {
    if (visited.has(pullRequest.id)) return

    visited.add(pullRequest.id)
    rows.push({ pullRequest, depth })
    open
      .filter(({ target_branch }) => target_branch === pullRequest.source_branch)
      .forEach((child) => visit(child, depth + 1))
  }

  open.filter(({ target_branch }) => !sources.has(target_branch)).forEach((root) => visit(root, 0))
  // Branches targeting each other have no root : they must still be listed
  open.forEach((pullRequest) => visit(pullRequest, 0))

  return rows
}

const repositories = computed(() => {
  const names = [...new Set(pullRequests.value.map(({ repository }) => repository))].sort()

  return names.map((name) => {
    const ofRepository = pullRequests.value.filter(({ repository }) => repository === name)
    const open = ofRepository.filter(({ state }) => state === 'open')
    return { name, open, rows: toRows(open), closed: ofRepository.filter(({ state }) => state !== 'open') }
  })
})

const selectedRepository = ref<string>('')
// Keeps the open tab across reloads, and falls back to the first one when it disappears
watch(repositories, (list) => {
  if (!list.some(({ name }) => name === selectedRepository.value)) selectedRepository.value = list[0]?.name ?? ''
}, { immediate: true })

const repository = computed(() => repositories.value.find(({ name }) => name === selectedRepository.value))
const REPOSITORY_ICON = 'pi pi-box'
// The menu names a repository without its owner unless another owner has one of the same name, the title in full
const menu = computed(() => {
  const shortName = (name: string) => name.split('/').pop() ?? name
  const shortNames = repositories.value.map(({ name }) => shortName(name))
  return repositories.value.map(({ name, open }) => ({
    value: name,
    icon: REPOSITORY_ICON,
    label: shortNames.filter((short) => short === shortName(name)).length > 1 ? name : shortName(name),
    count: open.length,
  }))
})

function reviewersOf(id: number) {
  return approvals.value.filter(({ pull_request }) => pull_request === id)
}

function approvedCount(id: number): number {
  return reviewersOf(id).filter(({ status }) => status === 'approved').length
}

function reviewersTitle(id: number): string {
  return reviewersOf(id)
    .map(({ display_name, status }) => `${display_name} : ${t(`mergeRequests.review.${status}`)}`)
    .join('\n')
}
</script>

<template>
  <header class="page-header">
    <PageTitle :icon="repository && REPOSITORY_ICON" :label="repository?.name ?? t('nav.mergeRequests')" />
    <Button :label="t('mergeRequests.sync')" icon="pi pi-refresh" severity="secondary" size="small" :loading="syncing" @click="synchronize" />
  </header>

  <EmptyState v-if="loaded && !pullRequests.length" :icon="PULL_REQUEST_ICON" :title="t('mergeRequests.emptyTitle')" :hint="t('mergeRequests.emptyHint')">
    <RouterLink v-slot="{ navigate }" :to="{ name: 'settings', query: { tab: 'bitbucket' } }" custom>
      <Button :label="t('mergeRequests.emptyAction')" icon="pi pi-cog" @click="navigate" />
    </RouterLink>
  </EmptyState>

  <PageMenu v-if="repositories.length" v-model="selectedRepository" :items="menu" :label="t('nav.mergeRequests')" />
  <template v-if="repository">
    <section v-if="repository.open.length" class="panel">
      <PullRequestTree :pull-requests="repository.open" :approvals="approvals" />
    </section>

    <section v-if="repository.open.length" class="panel">
      <ul class="pull-requests">
        <li
          v-for="{ pullRequest, depth } in repository.rows"
          :key="pullRequest.id"
          class="pull-request"
          :data-depth="depth"
          :style="{ '--depth': depth }"
        >
          <i v-if="depth" class="pi pi-angle-right pull-request-branch" aria-hidden="true" />
          <div class="pull-request-main">
            <a :href="pullRequest.url" target="_blank" rel="noopener noreferrer"><IssueKeyDot v-if="store.issueKeyOf(pullRequest)" :issue-key="store.issueKeyOf(pullRequest)!" />{{ pullRequest.title }}</a>
            <small>
              <code>{{ pullRequest.source_branch }}</code> → <code>{{ pullRequest.target_branch }}</code>
              · {{ pullRequest.author }}
            </small>
          </div>
          <div class="pull-request-meta">
            <Tag v-if="pullRequest.draft" :value="t('mergeRequests.draft')" severity="secondary" />
            <span v-if="reviewersOf(pullRequest.id).length" class="meta-item" :title="reviewersTitle(pullRequest.id)">
              <i class="pi pi-thumbs-up" aria-hidden="true" />
              {{ approvedCount(pullRequest.id) }}/{{ reviewersOf(pullRequest.id).length }}
            </span>
            <span class="meta-item" :title="t('mergeRequests.comments')">
              <i class="pi pi-comment" aria-hidden="true" /> {{ pullRequest.comment_count }}
            </span>
            <i
              v-if="pipelineIcons[pullRequest.pipeline_status]"
              :class="['pi', pipelineIcons[pullRequest.pipeline_status], `pipeline-${pullRequest.pipeline_status}`]"
              role="img"
              :aria-label="t(`mergeRequests.pipeline.${pullRequest.pipeline_status}`)"
              :title="t(`mergeRequests.pipeline.${pullRequest.pipeline_status}`)"
            />
          </div>
        </li>
      </ul>
    </section>
    <p v-else class="empty">{{ t('mergeRequests.noOpen') }}</p>

    <section v-if="repository.closed.length" class="panel">
      <h2>{{ t('mergeRequests.closedTitle') }}</h2>
      <ul class="pull-requests">
        <li v-for="pullRequest in repository.closed" :key="pullRequest.id" class="pull-request closed-pull-request">
          <div class="pull-request-main">
            <a :href="pullRequest.url" target="_blank" rel="noopener noreferrer"><IssueKeyDot v-if="store.issueKeyOf(pullRequest)" :issue-key="store.issueKeyOf(pullRequest)!" />{{ pullRequest.title }}</a>
            <small>{{ pullRequest.author }}</small>
          </div>
          <Tag :value="t(`mergeRequests.state.${pullRequest.state}`)" :severity="pullRequest.state === 'merged' ? 'success' : 'secondary'" />
        </li>
      </ul>
    </section>
  </template>
</template>

<style scoped>
.page-header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.75rem;
  margin-bottom: 1.25rem;
}

.page-header .page-title {
  flex: 1 1 auto;
  margin: 0;
}

.panel {
  margin-bottom: 1.25rem;
  padding: var(--panel-padding);
  background: var(--p-content-background);
  border: 1px solid var(--p-content-border-color);
  border-radius: var(--p-content-border-radius);
}

.panel h2 {
  margin: 0 0 0.75rem;
  font-size: 1.0625rem;
  font-weight: 600;
  overflow-wrap: anywhere;
}

.empty {
  margin: 0;
  color: var(--p-text-muted-color);
}

.pull-requests {
  margin: 0;
  padding: 0;
  list-style: none;
}

.pull-request {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.25rem 0.75rem;
  /* Bounded : a deep stack must not push the text out of a narrow screen */
  padding: 0.625rem 0 0.625rem calc(min(var(--depth, 0), 4) * 1.25rem);
  border-top: 1px solid var(--p-content-border-color);
}

.pull-request:first-child {
  border-top: 0;
}

.pull-request-branch {
  color: var(--p-text-muted-color);
}

.pull-request-main {
  flex: 1 1 14rem;
  display: flex;
  flex-direction: column;
  gap: 0.125rem;
  min-width: 0;
  overflow-wrap: anywhere;
}

.pull-request-main small {
  color: var(--p-text-muted-color);
}

.pull-request-main code {
  font-size: 0.8125rem;
}

.pull-request-meta {
  display: flex;
  align-items: center;
  gap: 0.75rem;
  margin-left: auto;
  color: var(--p-text-muted-color);
  font-size: 0.875rem;
}

.meta-item {
  white-space: nowrap;
}

.pipeline-success {
  color: light-dark(var(--p-green-600), var(--p-green-400));
}

.pipeline-failed {
  color: light-dark(var(--p-red-600), var(--p-red-400));
}

.pipeline-running,
.pipeline-pending {
  color: light-dark(var(--p-blue-600), var(--p-blue-400));
}
</style>
