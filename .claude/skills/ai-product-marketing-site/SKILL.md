---
name: ai-product-marketing-site
description: "Plan, write and build landing and marketing pages for AI and agent products: real workflow in the hero, control as the pitch, honest proof, fast pages."
---

# AI product marketing site

Use this when building or reworking a home page, product page, pricing page or any marketing page for an AI or agent product. It sets the page structure, copy rules, proof strategy and performance limits. Pair it with `ai-brand-direction` for visual identity and `agent-app-ui` for any product previews.

## First, gather the facts

Before writing a section, find out (from the repo, spec or the user):

1. What the product does in one sentence, and for whom.
2. The one idea it owns that competitors don't (for example "agents stop at gates for a human decision").
3. The 3-5 concrete jobs it does, phrased as outcomes ("turn a job ad into a tailored application").
4. What proof truly exists: customers, usage numbers, GitHub stars, ratings, compliance, worked examples, changelog cadence. Never invent any of it.
5. How someone starts: sign-up, free tier, demo without an account, self-host, API key.
6. Performance budget and any rule about heavy libraries on `/`.

If a fact is missing, write the section with a clearly marked placeholder and list the open question for the user. Do not make up logos, quotes or numbers.

## Page structure (home page)

Aim for 7-9 sections. Each answers one visitor question. Cut any section that only lists features.

1. **Hero** - outcome headline (under 10 words), one-sentence subhead naming who it's for and the owned idea, primary CTA ("Get started"), secondary CTA (docs, demo, or "Run a sample"), and a **real product view**: a workflow canvas, run view or app screen with plain-English labels showing one concrete job end to end. If there's a human approval step, show it.
2. **Proof strip** - logos, stars, rating or usage numbers directly under the hero. With no customers, use honest substitutes: "5 ready-made workflows", a sample output, "shipped 14 releases since June".
3. **How it works** - 3-4 steps, or a tabbed section (design / run / govern) with one product view per tab.
4. **Use cases** - cards per job: the job, the agents involved, where a person decides, link to a template.
5. **Control and trust** - approvals, audit, rollback, permissions, data handling. For agent products this is a selling point, not a footnote.
6. **For developers** - a short code sample (token, start a run, webhook), side by side. Offer "Copy setup prompt" for coding agents where it fits.
7. **Integrations** - logos grouped by category, no install instructions on marketing pages unless self-hosting is the offer.
8. **Changelog / latest changes** - 3-5 recent entries as proof of momentum.
9. **FAQ** (5 questions, including pricing) and **closing CTA** repeating the hero buttons.

Product pages follow the same rule: one `h1`, an anchored section per feature, a product view and docs link per section, a CTA at the end.

## Copy rules

- Lead with the outcome, then the mechanism. "AI workflows you can watch, approve and ship" beats "A multi-agent orchestration platform".
- Short declaratives, plain words, under 25 words per sentence. One idea per heading.
- Name agents as roles ("Researcher", "Reviewer"), not as "the AI".
- Benefit-led button labels ("Run a sample pack", "Build your first workflow"), not "Learn more".
- Say exactly what is free and what limits apply.
- Never claim "open source" unless the licence is OSI-approved.
- Avoid stacked AI jargon ("agentic, autonomous, AI-native"). Use it once, explain it with a concrete example.

## Product visuals

- Prefer real UI built as static components with fixture data over screenshots (sharper, themeable, testable) and over abstract 3D or stock illustration.
- Node and step labels read as sentences: "Look up the order", "Ask for approval in Slack".
- Animate only what explains the product (a run advancing, a gate waiting). CSS or lightweight motion; no heavy graph or 3D libraries on the first load.
- Every animation has a `prefers-reduced-motion` fallback that shows the final state.
- Show the same visual language as the app so sign-up feels like the same product. Keep auth pages on the same theme as the marketing site.

## Performance and accessibility (non-negotiable)

- LCP under 2.5 s on mid-range mobile; the `h1` text is the LCP element where possible, server-rendered.
- Hero visual must not block LCP: render it after the text, lazy-load below-the-fold media.
- WCAG AA contrast in both themes; one `h1` per page; heading order; visible focus states; links that open new tabs say so.
- Mobile first: CTAs visible without scrolling at 375 px.

## Review checklist before handing back

- [ ] Can a stranger say what it does and for whom after the hero alone?
- [ ] Does the hero show one concrete job end to end, with the human decision visible?
- [ ] Is every number, logo and quote real and sourced?
- [ ] Are there fewer than 10 sections, each answering one question?
- [ ] Is pricing (or "free in preview" with limits) findable from the home page?
- [ ] Does it pass reduced-motion, AA contrast and the first-load budget?
- [ ] Would the page still be recognisably this product with the logo hidden?

## Reference examples (late 2026)

n8n (plain-English workflow hero with an approval step), Relevance AI (agents as role cards, autonomy levels), Kuga (dark, one promise, real dashboard, pricing on home), Linear (agents as teammates in real UI), Mastra and Trigger.dev (code-first developer sections), Lindy (two-minute setup promise), Kiro (spec-driven loop animation).
