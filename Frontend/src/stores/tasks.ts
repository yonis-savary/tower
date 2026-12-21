import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import {
  addSprintDiagram,
  addSprintDocPage,
  addSprintLink,
  closeSprint,
  createSprint,
  listSprints,
  listTasks,
  moveTask,
  openSprint,
  removeSprintDiagram,
  removeSprintDocPage,
  removeSprintLink,
  updateSprintLink,
  type ListSprintsResponse,
  type ListTasksResponse,
} from '../client'

export type Task = Omit<ListTasksResponse[number], 'status'> & { status: TaskStatus }
export type Sprint = ListSprintsResponse[number]
export type SprintLink = Sprint['links'][number]
export type SprintDocPage = Sprint['doc_pages'][number]
export type SprintDiagram = Sprint['diagrams'][number]
export type SprintLinkContent = { url: string; label: string | null }
export type TaskStatus = 'todo' | 'in_progress' | 'in_review' | 'finalizing' | 'done' | 'cancelled'

/** The columns of the board : a cancelled task is kept apart */
export const BOARD_STATUSES: TaskStatus[] = ['todo', 'in_progress', 'in_review', 'finalizing', 'done']
export const TASK_STATUSES: TaskStatus[] = [...BOARD_STATUSES, 'cancelled']

export const useTasksStore = defineStore('tasks', () => {
  const tasks = ref<Task[]>([])
  const sprints = ref<Sprint[]>([])
  const failed = ref(false)
  const loaded = ref(false)

  const activeSprints = computed(() => sprints.value.filter(({ state }) => state === 'active'))

  async function load(): Promise<void> {
    const [taskList, sprintList] = await Promise.all([listTasks(), listSprints()])
    failed.value = !taskList.data || !sprintList.data
    if (taskList.data) tasks.value = taskList.data as Task[]
    if (sprintList.data) sprints.value = sprintList.data
    loaded.value = true
  }

  /** The server decides the final state : a refused move puts the task back too */
  async function move(id: number, sprint: number | null, status: TaskStatus, ordered?: number[]): Promise<boolean> {
    const { response } = await moveTask({ path: { task: id }, body: { sprint, status, ordered } })
    await load()
    return !!response?.ok
  }

  async function addSprint(name: string): Promise<boolean> {
    const { response } = await createSprint({ body: { name } })
    await load()
    return !!response?.ok
  }

  async function open(sprint: number): Promise<boolean> {
    const { response } = await openSprint({ path: { sprint } })
    await load()
    return !!response?.ok
  }

  async function close(sprint: number): Promise<boolean> {
    const { response } = await closeSprint({ path: { sprint } })
    await load()
    return !!response?.ok
  }

  async function addLink(sprint: number, body: SprintLinkContent): Promise<boolean> {
    const { response } = await addSprintLink({ path: { sprint }, body })
    await load()
    return !!response?.ok
  }

  async function updateLink(link: number, body: SprintLinkContent): Promise<boolean> {
    const { response } = await updateSprintLink({ path: { link }, body })
    await load()
    return !!response?.ok
  }

  async function removeLink(link: number): Promise<boolean> {
    const { response } = await removeSprintLink({ path: { link } })
    await load()
    return !!response?.ok
  }

  async function addDocPage(sprint: number, page: number): Promise<boolean> {
    const { response } = await addSprintDocPage({ path: { sprint }, body: { page } })
    await load()
    return !!response?.ok
  }

  async function removeDocPage(link: number): Promise<boolean> {
    const { response } = await removeSprintDocPage({ path: { link } })
    await load()
    return !!response?.ok
  }

  async function addDiagram(sprint: number, diagram: number): Promise<boolean> {
    const { response } = await addSprintDiagram({ path: { sprint }, body: { diagram } })
    await load()
    return !!response?.ok
  }

  async function removeDiagram(link: number): Promise<boolean> {
    const { response } = await removeSprintDiagram({ path: { link } })
    await load()
    return !!response?.ok
  }

  return { tasks, sprints, failed, loaded, activeSprints, load, move, addSprint, open, close, addLink, updateLink, removeLink, addDocPage, removeDocPage, addDiagram, removeDiagram }
})
