import { ref, watch, type Ref } from 'vue'

export function storedNumber(key: string, fallback: number, min: number, max: number): Ref<number> {
  const clamp = (value: number) => Math.min(max, Math.max(min, value))

  const read = (): number => {
    try {
      const stored = Number(localStorage.getItem(key))
      return stored ? clamp(stored) : fallback
    } catch {
      return fallback
    }
  }

  const value = ref(read())
  watch(value, (current) => {
    value.value = clamp(current)
    try {
      localStorage.setItem(key, String(value.value))
    } catch {
      // Private browsing or blocked storage : the value only lasts for this page
    }
  })

  return value
}
