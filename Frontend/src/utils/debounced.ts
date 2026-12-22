const RELOAD_DELAY_MS = 300

/** A burst of signals (a sync, a task move) reloads once */
export function debounced(reload: () => void): () => void {
  let timer: ReturnType<typeof setTimeout> | undefined
  return () => {
    clearTimeout(timer)
    timer = setTimeout(reload, RELOAD_DELAY_MS)
  }
}
