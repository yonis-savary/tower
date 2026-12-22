import { defineStore } from 'pinia'
import { ref, shallowRef } from 'vue'
import { watchWorkspace } from '../client'
import { themeRoot } from '../utils/theme'

export type WatchState = 'working' | 'waiting' | 'blocked' | 'done'
export type WatchPullRequest = { id: number; number: string; repository: string; url: string; pipeline_status: string; approvals: number }
// The OpenAPI document reads this answer from an example, and cannot type its nulls
export type WatchTicket = {
  task: number
  key: string | null
  title: string
  url: string | null
  jira_status: string | null
  agent_status: string | null
  agent_state: WatchState | null
  agent_status_at: string | null
  pull_requests: WatchPullRequest[]
}
type WatchedWorkspace = { name: string; socket: string; tickets: WatchTicket[] }

// Missing from the DOM types of TypeScript : only some browsers have it
type DocumentPictureInPicture = { requestWindow: (options: { width: number; height: number }) => Promise<Window> }
declare global {
  interface Window {
    documentPictureInPicture?: DocumentPictureInPicture
  }
}

const SIZE = { width: 320, height: 260 }
// The forges and Jira are synchronized every minute, and a pipeline that starts sends no signal
const REFRESH_MS = 60_000
// A synchronization sends its signals in a burst : one reading answers them all
const SIGNAL_DELAY_MS = 200

function copyStyles(target: Document): void {
  document.querySelectorAll<HTMLStyleElement | HTMLLinkElement>('style, link[rel="stylesheet"]').forEach((source) => {
    const copy = target.importNode(source, true)
    if (source instanceof HTMLLinkElement) (copy as HTMLLinkElement).href = source.href
    target.head.append(copy)
  })
}

/** The Watch window : it keeps the workspace it was opened for, whatever the page selects afterwards */
export const useWatchStore = defineStore('watch', () => {
  const supported = !!window.documentPictureInPicture
  const container = shallowRef<HTMLElement | null>(null)
  const tickets = ref<WatchTicket[] | null>(null)
  const failed = ref(false)
  const refreshedAt = ref(Date.now())

  let stop: (() => void) | null = null

  function follow(workspace: number, opened: Window): () => void {
    let socket: WebSocket | null = null
    let stopped = false
    let latest = 0
    let pending: ReturnType<typeof setTimeout> | undefined

    function connect(path: string): void {
      if (socket && socket.readyState <= WebSocket.OPEN) return

      socket = new WebSocket(`${window.location.protocol === 'https:' ? 'wss' : 'ws'}://${window.location.host}${path}`)
      socket.onmessage = ({ data }) => {
        if (JSON.parse(data).type !== 'history.created') return
        clearTimeout(pending)
        pending = setTimeout(refresh, SIGNAL_DELAY_MS)
      }
    }

    async function refresh(): Promise<void> {
      const reading = ++latest
      const answer = await watchWorkspace({ path: { workspace } }).catch(() => null)
      if (stopped || reading !== latest) return

      refreshedAt.value = Date.now()
      failed.value = !answer?.data
      if (!answer?.data) return

      const watched = answer.data as WatchedWorkspace
      tickets.value = watched.tickets
      opened.document.title = `${watched.name} - Watch`
      connect(watched.socket)
    }

    const timer = setInterval(refresh, REFRESH_MS)
    void refresh()

    return () => {
      stopped = true
      clearInterval(timer)
      clearTimeout(pending)
      socket?.close()
    }
  }

  async function open(workspace: number): Promise<void> {
    const opened = await window.documentPictureInPicture!.requestWindow(SIZE)
    stop?.()

    copyStyles(opened.document)
    opened.document.documentElement.lang = document.documentElement.lang
    const leaveTheme = themeRoot(opened.document.documentElement)
    tickets.value = null
    failed.value = false
    container.value = opened.document.body
    const unfollow = follow(workspace, opened)

    const release = () => {
      if (stop !== release) return
      stop = null
      unfollow()
      leaveTheme()
      container.value = null
      opened.close()
    }
    stop = release
    opened.addEventListener('pagehide', release)
  }

  function close(): void {
    stop?.()
  }

  return { supported, container, tickets, failed, refreshedAt, open, close }
})
