/**
 * FR-557 (D-1.0.0-91): the auth host's one stylesheet, `backend/src/Tevrin.Auth/wwwroot/css/auth.css`, generated from
 * tokens.ts so the sign-in pages share the marketing site's surfaces, ink, signal, radius and type. scripts/brand-assets.ts
 * writes it; auth-css.test.ts fails if the committed file differs. Never hand-edit the output.
 *
 * Light by default, dark under `prefers-color-scheme: dark` (auth is another origin and can't read the web app's saved
 * theme). No font files are loaded and nothing is external (the auth CSP is `'self'` only): Geist when the browser has
 * it, else the system font. The selectors are the ones the Razor pages (Pages/**) use; `.heading-second` (the muted
 * second line of a two-tone h1) and `.label` (Geist Mono labels) are FR-555's.
 *
 * Imports use the `.ts` extension: scripts/brand-assets.ts runs this with Node's type stripping.
 */
import { FONT_FAMILIES, LABEL_TYPE, RADIUS, RADIUS_SCALE, radiusCss, tokens, type RadiusStep, type ThemeName, type TokenName } from './tokens.ts'

/** The tokens auth.css declares, as `--name` custom properties. */
const AUTH_TOKENS: readonly TokenName[] = [
  'background',
  'card',
  'border',
  'field-border',
  'foreground',
  'muted-foreground',
  'primary',
  'primary-foreground',
  'signal',
  'ring',
  'destructive',
]

/** FR-583: §7.2's scale as `--radius-sm` … `--radius-2xl`, the same steps as the app's `rounded-*`. */
const radiusScale = (Object.keys(RADIUS_SCALE) as RadiusStep[]).map((step) => `  --radius-${step}: ${radiusCss(step)};`).join('\n')

const declarations = (theme: ThemeName, indent: string) =>
  AUTH_TOKENS.map((name) => `${indent}--${name}: ${tokens[theme][name]};`).join('\n')

/** The stylesheet text, with LF line endings and a trailing newline. */
export function authCss(): string {
  return `/*
 * FR-532, FR-557 (1.0.0), D-1.0.0-91: the one stylesheet of the sign-in pages on auth. GENERATED from
 * frontend/src/lib/ui/tokens.ts by \`npm run brand:assets\` (frontend/src/lib/ui/auth-css.ts): don't edit it by hand.
 * Light and dark follow prefers-color-scheme. Geist when the browser has it, else the system font; no font files are
 * loaded (CSP font-src 'self', no third-party assets). Text colours meet WCAG 2.2 AA on their backgrounds; focus is
 * always visible; the layout works from 360 px wide.
 */

:root {
  color-scheme: light dark;
${declarations('light', '  ')}
  --primary-hover: color-mix(in oklch, var(--primary) 85%, var(--foreground));
  --radius: ${RADIUS};
${radiusScale}
  --font-sans: ${FONT_FAMILIES.sans};
  --font-mono: ${FONT_FAMILIES.mono};
}

@media (prefers-color-scheme: dark) {
  :root {
${declarations('dark', '    ')}
  }
}

*,
*::before,
*::after {
  box-sizing: border-box;
}

html {
  -webkit-text-size-adjust: 100%;
  text-size-adjust: 100%;
}

body {
  margin: 0;
  min-height: 100vh;
  background: var(--background);
  color: var(--foreground);
  font-family: var(--font-sans);
  font-size: 1rem;
  line-height: 1.5;
  -webkit-font-smoothing: antialiased;
}

a {
  color: var(--primary);
  text-underline-offset: 0.2em;
}

a:hover {
  color: var(--primary-hover);
}

:focus-visible {
  outline: 2px solid var(--ring);
  outline-offset: 2px;
}

.skip-link {
  position: absolute;
  left: 0.5rem;
  top: -3rem;
  z-index: 10;
  padding: 0.5rem 0.75rem;
  border-radius: var(--radius-lg);
  background: var(--primary);
  color: var(--primary-foreground);
  font-weight: 600;
}

.skip-link:focus {
  top: 0.5rem;
}

.auth-main {
  display: flex;
  justify-content: center;
  align-items: flex-start;
  padding: 3rem 1rem;
}

.auth-main:focus {
  outline: none;
}

.auth-card {
  width: 100%;
  max-width: 24rem;
  padding: 2rem 1.5rem;
  border: 1px solid var(--border);
  border-radius: var(--radius-xl);
  background: var(--card);
}

.auth-logo {
  margin: 0;
}

.auth-logo img {
  display: block;
  width: 1.5rem;
  height: 1.5rem;
  margin: 0 auto 1.25rem;
}

h1 {
  margin: 0 0 1.5rem;
  font-size: 1.5rem;
  line-height: 2rem;
  font-weight: 600;
  letter-spacing: -0.02em;
  text-align: center;
}

/* FR-555: the muted second line of a two-tone heading: <h1>Sign in<span class="heading-second">…</span></h1>. */
.heading-second {
  display: block;
  color: var(--muted-foreground);
}

/* FR-555: labels (eyebrows, section labels): Geist Mono, upper case, 12 px, +0.04em. */
.label {
  font-family: var(--font-mono);
  font-size: ${LABEL_TYPE.size};
  line-height: ${LABEL_TYPE.lineHeight};
  font-weight: ${String(LABEL_TYPE.weight)};
  letter-spacing: ${LABEL_TYPE.tracking};
  text-transform: uppercase;
}

p {
  margin: 0 0 1rem;
}

.muted {
  color: var(--muted-foreground);
  font-size: 0.875rem;
}

.center {
  text-align: center;
}

form {
  margin: 0 0 1.5rem;
}

.field {
  margin-bottom: 1rem;
}

label {
  display: block;
  margin-bottom: 0.375rem;
  font-size: 0.875rem;
  font-weight: 500;
}

input[type='email'],
input[type='text'],
input[type='password'] {
  display: block;
  width: 100%;
  min-height: 2.75rem;
  padding: 0.5rem 0.75rem;
  border: 1px solid var(--field-border);
  border-radius: var(--radius-lg);
  background: var(--background);
  color: var(--foreground);
  font: inherit;
}

input[aria-invalid='true'] {
  border-color: var(--destructive);
}

.hint {
  margin: 0.375rem 0 0;
  color: var(--muted-foreground);
  font-size: 0.875rem;
}

.field-error,
.form-error {
  color: var(--destructive);
  font-size: 0.875rem;
  font-weight: 500;
}

.field-error {
  margin: 0.375rem 0 0;
}

.form-error {
  margin: 0 0 1rem;
  padding: 0.75rem;
  border: 1px solid var(--destructive);
  border-radius: var(--radius-lg);
}

.button-primary,
.button-secondary {
  display: block;
  width: 100%;
  min-height: 2.75rem;
  padding: 0.625rem 1rem;
  border-radius: var(--radius-lg);
  font: inherit;
  font-weight: 600;
  text-align: center;
  text-decoration: none;
  cursor: pointer;
}

.button-primary {
  border: 1px solid var(--primary);
  background: var(--primary);
  color: var(--primary-foreground);
}

.button-primary:hover {
  border-color: var(--primary-hover);
  background: var(--primary-hover);
  color: var(--primary-foreground);
}

.button-secondary {
  margin-bottom: 0.75rem;
  border: 1px solid var(--field-border);
  background: var(--background);
  color: var(--foreground);
}

.button-secondary:hover {
  border-color: var(--foreground);
  color: var(--foreground);
}

.providers {
  margin: 0 0 1.5rem;
  padding: 0;
  list-style: none;
}

.auth-footer {
  margin: 0;
  color: var(--muted-foreground);
  font-size: 0.875rem;
  text-align: center;
}

.auth-footer + .auth-footer {
  margin-top: 0.5rem;
}

@media (max-width: 400px) {
  .auth-main {
    padding: 1.5rem 0.75rem;
  }

  .auth-card {
    padding: 1.5rem 1rem;
  }
}
`
}
