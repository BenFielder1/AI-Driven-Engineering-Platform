---
name: tevrin-app-ui
description: "Tevrin's own UI rules from 1.1.0: the shape (radius) scale, the collapsible sidebar, the /settings area and the shared provider icons, with a review checklist. Use when building or reviewing any Tevrin app, auth or marketing screen."
---

# Tevrin app UI

Use this when you build or review UI in `frontend/` (app, marketing site) or the `auth` host's pages. It records the
1.1.0 rules (SPEC §7.1–§7.3, FR-583, FR-584, FR-586, FR-594) so later PRs don't drift. Pair it with `agent-app-ui`
(agent screens) and `ai-brand-direction` (colour, type, motion). Colours, type and the one indigo signal are unchanged
from 1.0.0. If this file and `SPEC.md` disagree, the spec wins: flag it.

## Shape scale (FR-583, §7.2)

The base radius is 10 px (`--radius: 0.625rem`). The source of truth is `RADIUS_SCALE` in
`frontend/src/lib/ui/tokens.ts`. `src/index.css` and the generated `auth.css` derive the steps from `--radius`, and
`fr597-app-ui-skill.test.ts` checks that the table below matches the token file.

| Step | Radius | Utility | Use for |
| --- | --- | --- | --- |
| sm | 6 px | `rounded-sm` | tags, small chips, keyboard hints |
| md | 8 px | `rounded-md` | menu items, sidebar items, inner parts (code blocks, boxes inside a card) |
| lg | 10 px | `rounded-lg` | buttons, fields, alerts and callouts, option tiles |
| xl | 14 px | `rounded-xl` | cards (`panelClass`), menus and popovers, the table or list container |
| 2xl | 18 px | `rounded-2xl` | dialogs, sheets (only the corners away from the screen edge) |

- `rounded-full` is only for status badges, count badges, dots and avatars. Filters, tabs and buttons are not pills.
- **Nested corners:** inner radius = outer radius − the gap between them, never below 0. For example, a `rounded-lg` tab
  list with `p-1` holds `rounded-sm` tabs, and a `rounded-xl` menu with `p-1` holds `rounded-md` items.
- Controls are at least 40 px high (`min-h-10`). Pointer targets are at least 24 × 24 px.
- Surfaces on the page have a hairline border and no shadow. Only floating layers (menus, popovers, dialogs, sheets,
  toasts) have a shadow.
- Tables sit in a rounded container (`panelClass` + `overflow-x-auto`). Rows stay square.
- No arbitrary radii (`rounded-[…]`, inline `border-radius`). The `auth` pages use auth.css's `--radius-*` variables,
  which are generated from `tokens.ts` (`npm run brand:assets`; never hand-edit auth.css).
- Avoid gradients, coloured glows, a card around every block, rounded table rows, and indigo as decoration.

## Navigation (FR-584, §7.3)

- Sidebar groups, in order: Workspace, Lifecycle, Build project, Engine project, Pack builder, Settings, Admin (each
  mode shows the groups that apply). Items come from `src/features/shell/nav-config.ts`. Never hard-code a nav list
  anywhere else.
- A group heading is a `button` with `aria-expanded` (the disclosure pattern). It's never `role="menu"`.
- Groups start open, except Admin. The choice is kept in the `tevrin.nav` cookie (`use-nav-groups.ts`), read on the
  shell's first render, so there is no flash.
- The group with the current page opens on load whatever the cookie says. The user can still close it.
- A closed group's list is `inert`, and its heading shows the sum of its badges.
- In the icon rail, groups show dividers, not headings, and every item stays visible.
- Open and close animate for 200 ms at most, and not at all with `prefers-reduced-motion`.
- Exactly one link has `aria-current="page"`: the sidebar item. A page's own section tabs that link to the same page
  use `aria-current="true"`, and the logo never marks the current page.
- The ⌘K palette (`paletteEntries`) reaches every page in every group. Add a page to nav-config and it's in both.

## Settings (FR-586, §7.1)

- `/settings` has its own navigation: **Account** (Profile, Security, Appearance), **Notifications**, **Connections**,
  **API tokens** and **Publisher page** (PR 8). `/settings` goes to `/settings/profile`.
- Routes: `/settings/profile`, `/settings/security`, `/settings/appearance`, `/settings/notifications`,
  `/settings/connections`, `/settings/tokens`, `/settings/publisher`.
- The old addresses `/account`, `/connections` and `/account/connections` redirect to `/settings/profile` and
  `/settings/connections` and keep their query, so the new project wizard's `?return=` still works.
- Connections leaves the Workspace group. The sidebar's Settings group links to the settings pages.
- The theme is set in Settings → Appearance, not in the user menu. The public pages keep their own theme control.
- Passwords are changed only on the `auth` host (`/account/password`). No password field on the web domain.
- Update `scripts/ci/app-routes.txt` in the PR that adds or moves a page.

## Icons (FR-594)

- One shared set of provider icons for the app and the marketing site, as inline SVG from each owner's official brand
  source. No drawn lookalikes, no icon fonts, no external image requests (the CSP is `'self'`).
- Where the owner's terms don't allow use, show a neutral icon (a generic plug or server mark) with the name in text.
- Marks work in both themes: use `currentColor` or a version made for each theme, and check contrast against the card.
- An icon next to a provider's name is decorative (`aria-hidden`). An icon on its own needs an accessible name.
- GitHub's mark appears wherever GitHub is named on the Connections and Integrations pages.
- UI icons (actions, navigation) stay on `lucide-react`.

## Review checklist

- [ ] Every radius is a scale step (`rounded-sm` … `rounded-2xl`), and the step fits the role in the table.
- [ ] `rounded-full` appears only on status, counts, dots and avatars.
- [ ] Nested corners follow inner = outer − gap.
- [ ] Controls are ≥ 40 px high, and targets are ≥ 24 × 24 px.
- [ ] Page surfaces have a border and no shadow; only floating layers have one.
- [ ] Tables sit in a rounded container, and their rows are square.
- [ ] No gradient, glow, decorative indigo or card-around-every-block.
- [ ] New pages are in nav-config (sidebar group and palette), with one `aria-current="page"`.
- [ ] Group headings are disclosure buttons; closed groups are `inert`; motion is ≤ 200 ms and off with reduced motion.
- [ ] Settings pages use the `/settings/*` routes, and old addresses redirect with their query.
- [ ] Provider icons come from the shared set, or a neutral icon where the terms don't allow it.
- [ ] Contrast and axe checks pass in both themes, light and dark.
