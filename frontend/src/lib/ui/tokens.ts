/**
 * Tevrin design tokens (SPEC §4.31, FR-202; 1.0.0 §7.3, FR-554): the single source of truth for the colours, type scale
 * and motion in `src/index.css` and the generated `auth.css` (FR-557, `auth-css.ts`). `tokens.test.ts` checks that
 * index.css declares exactly these values and that every text pair meets WCAG AA 4.5:1 and every UI pair 3:1 in both
 * themes. Change a value here and in index.css together, then run `npm run brand:assets`.
 *
 * Roles (FR-554, D-1.0.0-91): chrome is monochrome (warm stone neutrals, ink text, borders rather than shadows); indigo
 * is the one signal (`primary`, `signal` and `ring`: primary actions, "active", "Waiting for you", focus); status keeps
 * its semantic tones (success emerald, warning amber, destructive rose). Cyan and the brand gradient are retired.
 * Where a value differs from the §7.3 starting value, it is to pass the contrast tests (values may shift, roles may not):
 * - `destructive` (light) is rose-700 (`#BE123C`), as 0.6.0.
 * - `warning` (light) is amber-600 (`#D97706`) instead of amber-500: the status dot needs 3:1 on the surfaces (FR-554),
 *   and amber-500 gives about 2.1:1 on `#FAFAF9`.
 * - `sidebar-accent` (dark, the hovered sidebar row) is stone-900, not stone-800: indigo-400 avatar initials on their
 *   15% tint over stone-800 give 3.91:1.
 * - `field-border` is stone-500 in both themes: form-field outlines need 3:1 against their surroundings (WCAG 1.4.11);
 *   `border` / `input` (stone-200 / stone-800) are decorative.
 *
 * shadcn's `accent` keeps its meaning here (the neutral hover surface used by menus, buttons and rows). `warning` is
 * never text (only fills, borders and dots, with `warning-foreground` on top). The charts keep the 0.6.0 series colours
 * (data only, §7.3).
 */

export const TOKEN_NAMES = [
  'background',
  'foreground',
  'card',
  'card-foreground',
  'popover',
  'popover-foreground',
  'primary',
  'primary-foreground',
  'secondary',
  'secondary-foreground',
  'muted',
  'muted-foreground',
  'accent',
  'accent-foreground',
  'destructive',
  'destructive-foreground',
  'success',
  'success-foreground',
  'warning',
  'warning-foreground',
  'border',
  'input',
  'field-border',
  'ring',
  'signal',
  'chart-1',
  'chart-2',
  'chart-3',
  'chart-4',
  'chart-5',
  'sidebar',
  'sidebar-foreground',
  'sidebar-primary',
  'sidebar-primary-foreground',
  'sidebar-accent',
  'sidebar-accent-foreground',
  'sidebar-border',
  'sidebar-ring',
] as const

export type TokenName = (typeof TOKEN_NAMES)[number]
export type ThemeName = 'dark' | 'light'
export type ThemeTokens = Record<TokenName, string>

// Tailwind palette colours in oklch (converted from the hex §7.3 gives).
const white = 'oklch(1 0 0)'
const stone50 = 'oklch(0.985 0.001 106.4)' // #FAFAF9, the light page
const stone100 = 'oklch(0.97 0.001 106.4)' // #F5F5F4
const stone200 = 'oklch(0.923 0.003 48.7)' // #E7E5E4
const stone400 = 'oklch(0.716 0.009 56.3)' // #A8A29E
const stone500 = 'oklch(0.553 0.012 58.1)' // #78716C
const stone600 = 'oklch(0.444 0.01 73.6)' // #57534E
const stone800 = 'oklch(0.268 0.006 34.3)' // #292524
const stone900 = 'oklch(0.216 0.006 56)' // #1C1917, the light ink
const surfaceDark = 'oklch(0.193 0.005 67.5)' // #161412, dark cards
const stone950 = 'oklch(0.147 0.004 49.2)' // #0C0A09, the dark page
const indigo600 = 'oklch(0.511 0.23 277)' // #4F46E5, the light signal
const indigo400 = 'oklch(0.673 0.182 276.9)' // #7C86FF, the dark signal
// Chart series only (§7.3: charts as 0.6.0). Never an accent or focus colour.
const chartCyanLight = 'oklch(0.609 0.111 221.7)' // #0891B2
const chartCyanDark = 'oklch(0.797 0.134 211.5)' // #22D3EE
const chartIndigoDark = 'oklch(0.68 0.158 276.9)' // #818CF8

export const tokens: Record<ThemeName, ThemeTokens> = {
  light: {
    background: stone50,
    foreground: stone900,
    card: white,
    'card-foreground': stone900,
    popover: white,
    'popover-foreground': stone900,
    primary: indigo600,
    'primary-foreground': white,
    secondary: stone100,
    'secondary-foreground': stone900,
    muted: stone100,
    'muted-foreground': stone600,
    accent: stone100,
    'accent-foreground': stone900,
    destructive: 'oklch(0.514 0.198 16.9)', // rose-700 #BE123C
    'destructive-foreground': white,
    success: 'oklch(0.508 0.105 165.6)', // emerald-700 #047857
    'success-foreground': white,
    warning: 'oklch(0.666 0.157 58.3)', // amber-600 #D97706
    'warning-foreground': stone900,
    border: stone200,
    input: stone200,
    'field-border': stone500,
    ring: indigo600,
    signal: indigo600,
    'chart-1': indigo600,
    'chart-2': chartCyanLight,
    'chart-3': 'oklch(0.596 0.127 163.2)', // emerald-600
    'chart-4': 'oklch(0.666 0.157 58.3)', // amber-600
    'chart-5': 'oklch(0.541 0.247 293)', // violet-600
    sidebar: stone50,
    'sidebar-foreground': stone900,
    'sidebar-primary': indigo600,
    'sidebar-primary-foreground': white,
    'sidebar-accent': stone100,
    'sidebar-accent-foreground': stone900,
    'sidebar-border': stone200,
    'sidebar-ring': indigo600,
  },
  dark: {
    background: stone950,
    foreground: stone100,
    card: surfaceDark,
    'card-foreground': stone100,
    popover: surfaceDark,
    'popover-foreground': stone100,
    primary: indigo400,
    'primary-foreground': stone950,
    secondary: stone800,
    'secondary-foreground': stone100,
    muted: stone900,
    'muted-foreground': stone400,
    accent: stone800,
    'accent-foreground': stone100,
    destructive: 'oklch(0.719 0.169 13.4)', // rose-400 #FB7185
    'destructive-foreground': stone950,
    success: 'oklch(0.773 0.153 163.2)', // emerald-400 #34D399
    'success-foreground': stone950,
    warning: 'oklch(0.837 0.164 84.4)', // amber-400 #FBBF24
    'warning-foreground': stone950,
    border: stone800,
    input: stone800,
    'field-border': stone500,
    ring: indigo400,
    signal: indigo400,
    'chart-1': chartIndigoDark,
    'chart-2': chartCyanDark,
    'chart-3': 'oklch(0.773 0.153 163.2)', // emerald-400
    'chart-4': 'oklch(0.837 0.164 84.4)', // amber-400
    'chart-5': 'oklch(0.709 0.159 293.5)', // violet-400
    sidebar: surfaceDark,
    'sidebar-foreground': stone100,
    'sidebar-primary': indigo400,
    'sidebar-primary-foreground': stone950,
    'sidebar-accent': stone900,
    'sidebar-accent-foreground': stone100,
    'sidebar-border': stone800,
    'sidebar-ring': indigo400,
  },
}

/** FR-235: the scrollbar thumb (between `border` and `field-border`), stone-300 light and stone-600 dark. */
export const SCROLLBAR_THUMB: Record<ThemeName, string> = {
  light: 'oklch(0.869 0.004 56.4)', // #D6D3D1
  dark: stone600,
}

/** 1.1.0 §7.2, FR-583: the base radius is 10 px, 0.625rem (0.5rem in 1.0.0, 0.75rem in 0.6.0). */
export const RADIUS = '0.625rem'

/**
 * 1.1.0 §7.2, FR-583: the shape scale in px. Each step is the Tailwind `rounded-*` utility of the same name (index.css
 * `--radius-*`, derived from `--radius`) and auth.css's `--radius-*`. Pills (`rounded-full`) only for status and avatars.
 * Nested corners: inner radius = outer radius − the gap between them, never below 0. Mirrored in
 * `.claude/skills/tevrin-app-ui/SKILL.md` (FR-597, checked by `fr597-app-ui-skill.test.ts`).
 */
export const RADIUS_SCALE = {
  /** Tags, small chips. */
  sm: 6,
  /** Menu items, inner parts. */
  md: 8,
  /** Buttons, fields, alerts (the base). */
  lg: 10,
  /** Cards, menus, the table container. */
  xl: 14,
  /** Dialogs, sheets. */
  '2xl': 18,
} as const

export type RadiusStep = keyof typeof RADIUS_SCALE

/** The base radius in px (16 px to the rem). */
export const RADIUS_PX = Number.parseFloat(RADIUS) * 16

/** A step as CSS relative to `--radius` (`calc(var(--radius) - 4px)`, `var(--radius)`), so the base drives the scale. */
export function radiusCss(step: RadiusStep): string {
  const offset = RADIUS_SCALE[step] - RADIUS_PX
  return offset === 0 ? 'var(--radius)' : `calc(var(--radius) ${offset < 0 ? '-' : '+'} ${String(Math.abs(offset))}px)`
}

/**
 * FR-203: the type scale (12/14/16/20/24/30/36/48/60 px), defined once; index.css `@theme` maps each step to Tailwind's
 * `text-*`. There is no 18 px step: `text-lg` is 20 px like `text-xl`, so existing `text-lg` headings land on the scale.
 */
export const TYPE_SCALE = {
  xs: '0.75rem',
  sm: '0.875rem',
  base: '1rem',
  lg: '1.25rem',
  xl: '1.25rem',
  '2xl': '1.5rem',
  '3xl': '1.875rem',
  '4xl': '2.25rem',
  '5xl': '3rem',
  '6xl': '3.75rem',
} as const

/**
 * FR-203, FR-555: Geist Sans for UI, body and headings, Geist Mono for IDs, hashes, versions, code and labels
 * (self-hosted). No display face (D-1.0.0-91).
 */
export const FONT_FAMILIES = {
  sans: "'Geist Sans', ui-sans-serif, system-ui, sans-serif",
  mono: "'Geist Mono', ui-monospace, SFMono-Regular, Menlo, Consolas, monospace",
} as const

/**
 * FR-555: display sizes (`text-4xl` and up) are weight 500 with -0.02em tracking (index.css sets them on the size tokens);
 * labels (eyebrows, section labels, table column headers, status chips) are Geist Mono, upper case, `text-xs`, +0.04em.
 */
export const DISPLAY_TYPE = { steps: ['4xl', '5xl', '6xl'], weight: 500, tracking: '-0.02em' } as const
export const LABEL_TYPE = { size: '0.75rem', lineHeight: '1rem', weight: 500, tracking: '0.04em' } as const

/** FR-205: motion is 150–250 ms, opacity and translate only, and off under prefers-reduced-motion. */
export const MOTION = {
  fast: '150ms',
  base: '200ms',
  slow: '250ms',
} as const

/** Text on background pairs that must meet WCAG AA (4.5:1) in both themes. */
export const TEXT_PAIRS: readonly (readonly [fg: TokenName, bg: TokenName])[] = [
  ['foreground', 'background'],
  ['foreground', 'card'],
  ['foreground', 'muted'],
  ['foreground', 'popover'],
  ['card-foreground', 'card'],
  ['popover-foreground', 'popover'],
  ['primary-foreground', 'primary'],
  ['secondary-foreground', 'secondary'],
  ['accent-foreground', 'accent'],
  ['muted-foreground', 'background'],
  ['muted-foreground', 'card'],
  ['muted-foreground', 'muted'],
  ['muted-foreground', 'secondary'],
  ['muted-foreground', 'sidebar'],
  ['muted-foreground', 'sidebar-accent'],
  ['destructive-foreground', 'destructive'],
  ['success-foreground', 'success'],
  ['warning-foreground', 'warning'],
  // Coloured text: links and active icons (primary), errors (destructive), success messages.
  ['primary', 'background'],
  ['primary', 'card'],
  // Links on muted surfaces: unread notifications (`bg-muted`), hovered/selected rows and menus (accent, secondary).
  ['primary', 'muted'],
  ['primary', 'accent'],
  ['primary', 'secondary'],
  ['primary', 'popover'],
  ['primary', 'sidebar'],
  ['primary', 'sidebar-accent'],
  // Muted text in menus, the command palette and dialogs (popover) and on hovered items (accent).
  ['muted-foreground', 'popover'],
  ['muted-foreground', 'accent'],
  ['destructive', 'background'],
  ['destructive', 'card'],
  ['destructive', 'popover'],
  ['success', 'background'],
  ['success', 'card'],
  ['sidebar-foreground', 'sidebar'],
  ['sidebar-accent-foreground', 'sidebar-accent'],
  ['sidebar-primary-foreground', 'sidebar-primary'],
]

/**
 * Text on a translucent tint (`bg-<tint>/<alpha>`) composited over an opaque surface, as the UI really renders it.
 * Checked at 4.5:1 in both themes: `[fg, tint, alpha, surface]`.
 */
export const TINTED_TEXT_PAIRS: readonly (readonly [fg: TokenName, tint: TokenName, alpha: number, surface: TokenName])[] = [
  // Avatar initials (`bg-primary/15 text-primary`) in the sidebar, its hovered row, the mobile drawer and menus.
  ['primary', 'primary', 0.15, 'sidebar'],
  ['primary', 'primary', 0.15, 'sidebar-accent'],
  ['primary', 'primary', 0.15, 'background'],
  ['primary', 'primary', 0.15, 'card'],
  ['primary', 'primary', 0.15, 'popover'],
  // Selected rows (`bg-primary/10`, e.g. the selected review cycle) with a primary link.
  ['primary', 'primary', 0.1, 'card'],
  ['primary', 'primary', 0.1, 'background'],
  // Descriptions under a checked radio option (`has-checked:bg-primary/10`).
  ['muted-foreground', 'primary', 0.1, 'background'],
  ['muted-foreground', 'primary', 0.1, 'card'],
  ['muted-foreground', 'primary', 0.1, 'muted'],
  ['foreground', 'primary', 0.15, 'card'],
  // FR-205 status badges (`bg-<tone>/15`) and alerts (`bg-<tone>/10`): a `foreground` label on the tone's tint.
  ['foreground', 'success', 0.15, 'background'],
  ['foreground', 'success', 0.15, 'card'],
  ['foreground', 'warning', 0.15, 'background'],
  ['foreground', 'warning', 0.15, 'card'],
  ['foreground', 'destructive', 0.15, 'background'],
  ['foreground', 'destructive', 0.15, 'card'],
  ['foreground', 'primary', 0.15, 'background'],
  ['muted-foreground', 'destructive', 0.1, 'background'],
  ['muted-foreground', 'success', 0.1, 'background'],
  ['muted-foreground', 'warning', 0.1, 'background'],
  // Empty-state error icon (`bg-destructive/10 text-destructive`).
  ['destructive', 'destructive', 0.1, 'card'],
]

/**
 * Non-text UI pairs that must meet WCAG AA (3:1, FR-554): form-field outlines, focus rings, the active nav icon, filled
 * controls, and the status dots on the surfaces they sit on.
 */
export const NON_TEXT_PAIRS: readonly (readonly [fg: TokenName, bg: TokenName])[] = [
  ['sidebar-primary', 'sidebar-accent'],
  ['field-border', 'background'],
  ['field-border', 'card'],
  ['field-border', 'muted'],
  ['field-border', 'popover'],
  // FR-205, FR-554: the 2 px focus ring, offset, in the focus colour (indigo), on every surface it can sit on.
  ['ring', 'background'],
  ['ring', 'card'],
  ['ring', 'muted'],
  ['ring', 'popover'],
  ['ring', 'sidebar'],
  ['ring', 'sidebar-accent'],
  ['sidebar-ring', 'sidebar'],
  // Filled controls against the page: primary buttons, checked radios; the signal segment of the mark.
  ['primary', 'background'],
  ['primary', 'card'],
  ['signal', 'background'],
  ['signal', 'card'],
  ['signal', 'sidebar'],
  // FR-554: status dots (StatusBadge, run states) on the page, cards and menus.
  ...(['success', 'warning', 'destructive', 'primary', 'muted-foreground'] as const).flatMap((dot) =>
    (['background', 'card', 'popover', 'sidebar'] as const).map((surface) => [dot, surface] as const),
  ),
]

/**
 * FR-196: the mark's `T` and the wordmark are `currentColor`, which is the text colour of where they sit: the sidebar,
 * the auth card and the marketing header (the page background). Each must reach 3:1 in both themes.
 */
export const BRAND_INK_PAIRS: readonly (readonly [ink: TokenName, surface: TokenName, where: string])[] = [
  ['sidebar-foreground', 'sidebar', 'sidebar'],
  ['card-foreground', 'card', 'auth card'],
  ['foreground', 'background', 'marketing header'],
]

/**
 * FR-551: the brand colours as hex, for the static files (docs/1.0.0/brand, public/, the auth host's wwwroot) that can't
 * read CSS variables. `ink` is `foreground`, `signal` is `--signal`, `surface` is `background` and `muted` is
 * `muted-foreground` (tokens.test.ts checks they agree with `tokens`). `success` and `destructive` colour the run-state
 * favicons (FR-553). Light files are for light backgrounds, dark files for dark ones. There is no gradient (FR-551).
 */
export const BRAND_COLORS = {
  light: { ink: '#1C1917', signal: '#4F46E5', surface: '#FAFAF9', muted: '#57534E', success: '#047857', destructive: '#BE123C' },
  dark: { ink: '#F5F5F4', signal: '#7C86FF', surface: '#0C0A09', muted: '#A8A29E', success: '#34D399', destructive: '#FB7185' },
} as const
