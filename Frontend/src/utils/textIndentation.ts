import { ref } from 'vue'

// Shift+Tab also undoes an indentation pasted as spaces, up to the width of one tab
const SPACES_PER_TAB = 4

export function indentLines(block: string, unit = '\t'): string {
  return block
    .split('\n')
    .map((line) => (line === '' ? line : `${unit}${line}`))
    .join('\n')
}

export function dedentLines(block: string): string {
  return block
    .split('\n')
    .map((line) => (line.startsWith('\t') ? line.slice(1) : line.replace(new RegExp(`^ {1,${SPACES_PER_TAB}}`), '')))
    .join('\n')
}

export function useIndentedTextarea(onFallbackEdit: (value: string) => void, unit = '\t') {
  const tabIndents = ref(true)

  function replaceSelection(area: HTMLTextAreaElement, start: number, end: number, replacement: string, selectStart: number, selectEnd: number) {
    area.setSelectionRange(start, end)
    // execCommand keeps the edit in the browser undo history, setRangeText does not
    if (!document.execCommand('insertText', false, replacement)) {
      area.setRangeText(replacement, start, end, 'end')
      onFallbackEdit(area.value)
    }
    area.setSelectionRange(selectStart, selectEnd)
  }

  function continueIndentation(event: KeyboardEvent) {
    const area = event.target as HTMLTextAreaElement
    const { selectionStart, selectionEnd, value } = area
    const lineStart = value.lastIndexOf('\n', selectionStart - 1) + 1
    const indentation = /^[ \t]*/.exec(value.slice(lineStart, selectionStart))![0]
    if (indentation === '') return

    event.preventDefault()
    const caret = selectionStart + 1 + indentation.length
    replaceSelection(area, selectionStart, selectionEnd, `\n${indentation}`, caret, caret)
  }

  function onKeydown(event: KeyboardEvent) {
    if (event.key === 'Enter' && !event.shiftKey && !event.ctrlKey && !event.metaKey && !event.altKey && !event.isComposing) {
      continueIndentation(event)
      return
    }
    if (event.key === 'Escape' && tabIndents.value) {
      tabIndents.value = false
      event.stopPropagation()
      return
    }
    if (event.key !== 'Tab' || !tabIndents.value) return

    event.preventDefault()
    const area = event.target as HTMLTextAreaElement
    const { selectionStart, selectionEnd, value } = area

    if (!event.shiftKey && selectionStart === selectionEnd) {
      replaceSelection(area, selectionStart, selectionEnd, unit, selectionStart + unit.length, selectionStart + unit.length)
      return
    }

    const lineStart = value.lastIndexOf('\n', selectionStart - 1) + 1
    const block = value.slice(lineStart, selectionEnd)
    const changed = event.shiftKey ? dedentLines(block) : indentLines(block, unit)
    replaceSelection(area, lineStart, selectionEnd, changed, lineStart, lineStart + changed.length)
  }

  return { tabIndents, onKeydown }
}
