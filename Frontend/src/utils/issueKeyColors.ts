import { ref, watch } from 'vue'

const STORAGE_KEY = 'tower.issueKeyColors'

function storedChoice(): boolean {
  try {
    return localStorage.getItem(STORAGE_KEY) !== 'off'
  } catch {
    return true
  }
}

export const issueKeyColors = ref(storedChoice())

watch(issueKeyColors, (shown) => {
  try {
    localStorage.setItem(STORAGE_KEY, shown ? 'on' : 'off')
  } catch {
    // Private browsing or blocked storage : the choice only lasts for this page
  }
})

// FNV-1a, so that neighbouring keys (SCRUM-12, SCRUM-13) land far apart on the wheel
export function issueKeyHue(key: string): number {
  let hash = 0x811c9dc5
  for (let index = 0; index < key.length; index++) hash = Math.imul(hash ^ key.charCodeAt(index), 0x01000193)

  return (hash >>> 0) % 360
}
