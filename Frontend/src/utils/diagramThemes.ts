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
  expectedBorder: string
  expectedFill: string
  expectedMark: string
  actualBorder: string
  actualFill: string
  actualMark: string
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
    expectedBorder: '#22A06B',
    expectedFill: '#DCFFF1',
    expectedMark: '#216E4E',
    actualBorder: '#E2483D',
    actualFill: '#FFECEB',
    actualMark: '#AE2E24',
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
    expectedBorder: '#2ABB7F',
    expectedFill: '#164B35',
    expectedMark: '#7EE2B8',
    actualBorder: '#F15B50',
    actualFill: '#5D1F1A',
    actualMark: '#FD9891',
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
    expectedBorder: '#1F883D',
    expectedFill: '#DAFBE1',
    expectedMark: '#1A7F37',
    actualBorder: '#CF222E',
    actualFill: '#FFEBE9',
    actualMark: '#D1242F',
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
    expectedBorder: '#238636',
    expectedFill: '#12261E',
    expectedMark: '#3FB950',
    actualBorder: '#DA3633',
    actualFill: '#25171C',
    actualMark: '#F85149',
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
    '--diagram-expected-border': palette.expectedBorder,
    '--diagram-expected-fill': palette.expectedFill,
    '--diagram-expected-mark': palette.expectedMark,
    '--diagram-actual-border': palette.actualBorder,
    '--diagram-actual-fill': palette.actualFill,
    '--diagram-actual-mark': palette.actualMark,
    '--diagram-font': palette.font,
    '--diagram-font-mono': palette.fontMono,
  }
}
