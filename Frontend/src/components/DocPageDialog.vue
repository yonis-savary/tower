<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import Dialog from 'primevue/dialog'
import Message from 'primevue/message'
import Tree from 'primevue/tree'
import type { TreeNode } from 'primevue/treenode'
import { listDocPages, readDocPage, type ListDocPagesResponse, type ReadDocPageResponse } from '../client'
import MarkdownView from './MarkdownView.vue'

const props = defineProps<{ page: number; title: string }>()
const visible = defineModel<boolean>('visible', { required: true })

const { t } = useI18n()

const pages = ref<ListDocPagesResponse>([])
const selected = ref(props.page)
const current = ref<ReadDocPageResponse | null>(null)
const failed = ref(false)

// The linked page is the root even when archived : the list leaves archived pages out
const root = computed<TreeNode>(() => {
  const nodeOf = (id: number, label: string): TreeNode => ({
    key: String(id),
    label,
    icon: 'pi pi-file',
    children: pages.value.filter(({ parent }) => parent === id).map((child) => nodeOf(child.id, child.title)),
  })
  return nodeOf(props.page, pages.value.find(({ id }) => id === props.page)?.title ?? props.title)
})

const expandedKeys = ref<Record<string, boolean>>({})
const selectionKeys = computed(() => ({ [String(selected.value)]: true }))

async function loadPages() {
  const { data } = await listDocPages()
  pages.value = data ?? []
  expandedKeys.value = Object.fromEntries([props.page, ...pages.value.map(({ id }) => id)].map((id) => [String(id), true]))
}

async function loadCurrent() {
  failed.value = false
  const { data } = await readDocPage({ path: { page: selected.value } })
  failed.value = !data
  current.value = data ?? null
}

watch(visible, (open) => {
  if (!open) return
  selected.value = props.page
  void loadPages()
  void loadCurrent()
}, { immediate: true })

watch(selected, loadCurrent)
</script>

<template>
  <Dialog v-model:visible="visible" modal :header="title" class="doc-dialog" :style="{ width: 'min(80rem, calc(100vw - 2rem))', height: 'calc(100vh - 4rem)' }" :content-style="{ flex: '1', minHeight: '0' }">
    <div class="doc-layout">
      <Tree
        :value="[root]"
        v-model:expanded-keys="expandedKeys"
        :selection-keys="selectionKeys"
        selection-mode="single"
        class="doc-tree"
        @node-select="(node: TreeNode) => (selected = Number(node.key))"
      />

      <article class="doc-page">
        <Message v-if="failed" severity="error" :closable="false">{{ t('documentation.loadError') }}</Message>
        <template v-else-if="current">
          <h2>{{ current.title }}</h2>
          <MarkdownView :source="current.content" />
        </template>
      </article>
    </div>
  </Dialog>
</template>

<style scoped>
.doc-layout {
  display: grid;
  grid-template-columns: minmax(12rem, 18rem) minmax(0, 1fr);
  gap: 1.5rem;
  height: 100%;
}

.doc-tree,
.doc-page {
  min-height: 0;
  overflow-y: auto;
}

.doc-tree {
  padding: 0;
  background: none;
}

/* PrimeVue only hides the toggle of a page without sub-pages : it would still take its width */
.doc-tree :deep(.p-tree-node-leaf > .p-tree-node-content .p-tree-node-toggle-button) {
  display: none;
}

.doc-page h2 {
  margin: 0 0 1rem;
}

@media (max-width: 48rem) {
  .doc-layout {
    grid-template-columns: minmax(0, 1fr);
    grid-template-rows: auto minmax(0, 1fr);
  }

  .doc-tree {
    max-height: 30vh;
  }
}
</style>
