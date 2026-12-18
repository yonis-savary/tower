export const EXPORT_THEMES = ['default', 'atlassian-light', 'atlassian-dark', 'github-light', 'github-dark'] as const

export type ExportTheme = (typeof EXPORT_THEMES)[number]

type Palette = {
  scheme: 'light' | 'dark'
  canvas: string
  surface: string
  text: string
  textMuted: string
  border: string
  line: string
  successBorder: string
  successFill: string
  successMark: string
  failureBorder: string
  failureFill: string
  failureMark: string
  challengeBorder: string
  challengeFill: string
  challengeMark: string
  font: string
  fontMono: string
}

const ATLASSIAN_FONT = '"Atlassian Sans", ui-sans-serif, -apple-system, BlinkMacSystemFont, "Segoe UI", Ubuntu, "Helvetica Neue", sans-serif'
const ATLASSIAN_FONT_MONO = '"Atlassian Mono", ui-monospace, Menlo, "Segoe UI Mono", "Ubuntu Mono", monospace'
const GITHUB_FONT = '-apple-system, BlinkMacSystemFont, "Segoe UI", "Noto Sans", Helvetica, Arial, sans-serif'
const GITHUB_FONT_MONO = 'ui-monospace, SFMono-Regular, "SF Mono", Menlo, Consolas, "Liberation Mono", monospace'

// Values of the Atlassian design tokens and of GitHub Primer, so that an image pasted in Bitbucket, Jira, Confluence or GitHub looks native
const PALETTES: Record<Exclude<ExportTheme, 'default'>, Palette> = {
  'atlassian-light': {
    scheme: 'light',
    canvas: '#FFFFFF',
    surface: '#F8F8F8',
    text: '#292A2E',
    textMuted: '#505258',
    border: '#7D818A',
    line: '#505258',
    successBorder: '#22A06B',
    successFill: '#DCFFF1',
    successMark: '#216E4E',
    failureBorder: '#E2483D',
    failureFill: '#FFECEB',
    failureMark: '#AE2E24',
    challengeBorder: '#1D7AFC',
    challengeFill: '#E9F2FF',
    challengeMark: '#0C66E4',
    font: ATLASSIAN_FONT,
    fontMono: ATLASSIAN_FONT_MONO,
  },
  'atlassian-dark': {
    scheme: 'dark',
    canvas: '#1F1F21',
    surface: '#242528',
    text: '#CECFD2',
    textMuted: '#A9ABAF',
    border: '#7E8188',
    line: '#A9ABAF',
    successBorder: '#2ABB7F',
    successFill: '#164B35',
    successMark: '#7EE2B8',
    failureBorder: '#F15B50',
    failureFill: '#5D1F1A',
    failureMark: '#FD9891',
    challengeBorder: '#4688EC',
    challengeFill: '#123263',
    challengeMark: '#8FB8F6',
    font: ATLASSIAN_FONT,
    fontMono: ATLASSIAN_FONT_MONO,
  },
  'github-light': {
    scheme: 'light',
    canvas: '#FFFFFF',
    surface: '#F6F8FA',
    text: '#1F2328',
    textMuted: '#59636E',
    border: '#818B98',
    line: '#59636E',
    successBorder: '#1F883D',
    successFill: '#DAFBE1',
    successMark: '#1A7F37',
    failureBorder: '#CF222E',
    failureFill: '#FFEBE9',
    failureMark: '#D1242F',
    challengeBorder: '#0969DA',
    challengeFill: '#DDF4FF',
    challengeMark: '#0969DA',
    font: GITHUB_FONT,
    fontMono: GITHUB_FONT_MONO,
  },
  'github-dark': {
    scheme: 'dark',
    canvas: '#0D1117',
    surface: '#151B23',
    text: '#F0F6FC',
    textMuted: '#9198A1',
    border: '#656C76',
    line: '#9198A1',
    successBorder: '#238636',
    successFill: '#12261E',
    successMark: '#3FB950',
    failureBorder: '#DA3633',
    failureFill: '#25171C',
    failureMark: '#F85149',
    challengeBorder: '#1F6FEB',
    challengeFill: '#121D2F',
    challengeMark: '#4493F8',
    font: GITHUB_FONT,
    fontMono: GITHUB_FONT_MONO,
  },
}

export function themeVariables(theme: ExportTheme): Record<string, string> {
  if (theme === 'default') return {}
  const palette = PALETTES[theme]
  return {
    'color-scheme': palette.scheme,
    '--diagram-canvas': palette.canvas,
    '--diagram-surface': palette.surface,
    '--diagram-text': palette.text,
    '--diagram-text-muted': palette.textMuted,
    '--diagram-border': palette.border,
    '--diagram-line': palette.line,
    '--diagram-success-border': palette.successBorder,
    '--diagram-success-fill': palette.successFill,
    '--diagram-success-mark': palette.successMark,
    '--diagram-failure-border': palette.failureBorder,
    '--diagram-failure-fill': palette.failureFill,
    '--diagram-failure-mark': palette.failureMark,
    '--diagram-challenge-border': palette.challengeBorder,
    '--diagram-challenge-fill': palette.challengeFill,
    '--diagram-challenge-mark': palette.challengeMark,
    '--diagram-font': palette.font,
    '--diagram-font-mono': palette.fontMono,
  }
}
