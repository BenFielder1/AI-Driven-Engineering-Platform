---
name: ai-brand-direction
description: "Set or audit the visual identity of an AI product (logo, colour, type, motion, signature move) so it avoids the generic AI look and stays consistent."
---

# AI brand direction

Use this when creating, reviewing or evolving a logo, palette, type system, motion language or design tokens for an AI or agent product, or when someone asks "does our branding look too generic?". Output a short written direction plus concrete token and asset changes.

## The problem to avoid

AI tools made polished pages cheap, so AI products now look alike. Repeated tells:

- Logos: circles or rings with an empty centre, radial lines or dots, sparkles/asterisks, purple-blue-teal gradients, plain geometric sans wordmark.
- Sites: dark navy with a glowing gradient blob, gradient headline text, Inter or Geist everywhere, bento grids of identical cards, vague "supercharge your workflow" copy.

None of these is wrong alone. Together they make a brand that can't be recognised with the name hidden.

## Audit steps

1. **Collect** the current logo files, colour tokens, fonts, and 3 key screens (home hero, main app screen, auth page).
2. **Blind test:** hide the name. Could this be any of five competitors? List which tells from above are present.
3. **Meaning test:** does the logo encode something true about how the product works? Is that still true after recent product changes?
4. **Consistency test:** do marketing, auth and app share the same type, colour roles and motion?
5. **Accessibility test:** AA contrast for text in both themes; status never by colour alone.

## Decide: keep, evolve or replace

- **Keep** when the mark is distinctive in silhouette, its meaning still holds, and only colour/usage is off.
- **Evolve** when the idea holds but the story or styling has drifted - re-tell the meaning, simplify colour, add a functional use. This is the usual answer for young products with some existing recognition.
- **Replace** only when the mark is indistinguishable from competitors in silhouette, carries a meaning that is now false, or has legal or naming problems.

Write the decision first, with two or three reasons, then the changes.

## Direction principles

- **Shape over colour.** Differentiate with silhouette, proportion and one odd detail; colour space for AI is saturated.
- **One colour mark first.** The logo must work in a single colour (favicon, print, badges). Use gradients, if at all, in one place only, never on the mark by default.
- **Colour as signal.** One primary for actions, one accent for "active/needs you", semantic success/warning/danger. Don't let the brand accent collide with a status colour.
- **Typographic personality.** Keep a neutral, legible sans for UI and body; add one expressive display face (serif or characterful grotesk) for headlines only. Self-host fonts if the CSP requires it.
- **One signature move.** Derive a single motif from the product's core idea and repeat it: in the logo, loaders, hero animation, empty states, and key transitions. A logo that doubles as a live status indicator is a strong pattern.
- **Warmth and craft.** Off-white or warm near-black backgrounds, real product UI over stock 3D, a few hand-made details. Restraint reads as confidence.
- **Motion with meaning.** 150-250 ms UI transitions; longer only for explanatory sequences; always a reduced-motion fallback.

## Deliverables

- Decision (keep / evolve / replace) with reasons.
- Updated logo variants: full colour, mono light, mono dark, favicon (16/32 px legibility checked), social image.
- Token changes as a diff to the existing token source (colour roles in both themes, type scale, display font, motion durations), each meeting WCAG AA.
- Brand page update: meaning of the mark, usage rules, clear space, don'ts.
- A mock of the signature move applied in 2-3 places.

## Checklist

- [ ] Recognisable with the name hidden?
- [ ] Works in one colour and at 16 px?
- [ ] Meaning is true for the product as it is now?
- [ ] No collision between brand accent and status colours?
- [ ] Same type, colour roles and motion on marketing, auth and app?
