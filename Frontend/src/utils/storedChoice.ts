import { ref, watch, type Ref } from 'vue'

// null is a choice too: nothing chosen
export function storedChoice<T extends string>(key: string, choices: readonly T[], fallback: T | null): Ref<T | null> {
  const read = (): T | null => {
    try {
      const stored = localStorage.getItem(key)
      if (stored === '') return null
      return choices.find((choice) => choice === stored) ?? fallback
    } catch {
      return fallback
    }
  }

  const choice = ref(read()) as Ref<T | null>
  watch(choice, (value) => {
    try {
      localStorage.setItem(key, value ?? '')
    } catch {
      // Private browsing or blocked storage : the choice only lasts for this page
    }
  })

  return choice
}
