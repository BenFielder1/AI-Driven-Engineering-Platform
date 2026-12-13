# Tevrin design research: AI product sites, app UI and logo

Dec 13, 2026 · @Ben

## Summary

Tevrin's strongest asset is governance (gates, versions, rollback, audit), and the best AI product sites of 2026 make exactly that kind of control visible. The work ahead is less about new visuals and more about showing a real run on the page, in plain English, and giving the brand one signature move.

- **Marketing site:** the PR 9 plan (Engine first, Build second) matches the market. Sharpen it with a concrete hero workflow, fewer and more outcome-led sections, honest proof in place of customer logos, and a no-signup demo run on the Fake provider.
- **App UI:** Tevrin already ships most trust patterns that agent UX writers now recommend. The gaps are an autonomy setting per pack, cost and time budgets, role cards for agents, and an evidence panel on artefacts.
- **Visual direction:** indigo-to-cyan gradient, Geist and slate is the default 2024 dev-tool look. Keep the system and Geist, retire the gradient from the mark, and give headlines and labels a treatment of their own, as Kuga and Factory do.
- **Logo:** keep it and evolve it, don't replace it. Re-tell the meaning as "segments are stages, gaps are gates", make the mark one colour with one indigo signal segment, and use the segments as Tevrin's live run indicator.
- **Skills:** three skills (marketing site, agent app UI, AI brand direction) are offered with this research for agents building in this style.

## What strong AI product sites have in common

Across 12 sites reviewed, the pages that work show the product doing a real job in the first screen and back it with proof. Visual polish alone no longer separates anyone.

1. **A real workflow in the hero, in plain English.** n8n's hero is a branching refund flow whose nodes read like sentences (look up the order, ask for approval on Slack, process the refund). Linear and Cursor lead with their own app UI, not illustrations. Real interfaces are replacing abstract 3D shapes and illustrations across SaaS generally.
2. **Agents as named specialists.** Relevance AI draws agents as roles (Researcher, Qualifier, Nurture writer) wired into a flow with approval steps. Linear shows an agent as a teammate with an Autopilot toggle and a model label.
3. **Control is the selling point.** n8n's sections are "see, understand and trust your agents" and "move fast, break nothing". Factory sells control and governance. Relevance AI shows a four-level autonomy model. The message has moved from "AI does it for you" to "AI does it and you stay in charge".
4. **Proof stacked early.** Logo strips, named quotes with job titles, usage numbers and ratings sit straight after the hero (Kuga, Gumloop, n8n, Lindy). Developer tools add GitHub stars and compliance badges (Trigger.dev, Mastra, Cursor).
5. **Short, confident copy.** Headlines are imperative or outcome-led and under 10 words: "Build AI agents" (Mastra), "Ship quality software" (Kiro), "Hire Lindy, get it done".
6. **Low-friction entry.** Lindy says set up in 2 minutes with free credits. Trigger.dev offers "Copy setup prompt". Kuga puts pricing and a free start on the home page.
7. **Code for developers, near the top.** Mastra pairs every feature tab with a short TypeScript file. Trigger.dev puts a code sample second on the page.
8. **Changelog as proof of momentum.** Gumloop, Cursor and Trigger.dev end with recent changes. Tevrin already does this.

Two cautions from design critics. AI tooling has raised the floor of quality but made pages look alike, so craft and a point of view become the differentiator (Muzli). And speed is the trend with the clearest payoff: keep Largest Contentful Paint under 2.5 seconds, and give every animation a reduced-motion fallback.

Dark versus light is not a signal either way. Linear, Cursor, Mastra, Kiro and Kuga run dark; Lovable, Gumloop, n8n and Factory run light or off-white.

## Example gallery

Kuga, n8n and Relevance AI are the closest fits for Tevrin Engine; Kiro and Factory for Tevrin Build.

| Site | What it is | Worth borrowing for Tevrin |
| --- | --- | --- |
| [Kuga](https://kuga.ai/) | White-label AI agents for agencies | Dark theme, one-line promise, then a real dashboard screenshot; channel mockups; pricing and a three-tab FAQ on the home page; closing CTA addressed to named audiences |
| [n8n](https://n8n.io/) | Agents and workflows platform | Hero canvas with plain-English node labels and a Slack approval step; case studies told through named people; "readable by anyone" message |
| [Relevance AI](https://relevanceai.com/) | AI "factories" for go-to-market | Agents as role cards; single agent vs system comparison; explicit L1 to L4 autonomy model; governance section |
| [Gumloop](https://www.gumloop.com/) | Multiplayer agent builder | "One control plane" for agents and spend; agents shown working inside Slack and email; model router for cost |
| [Linear](https://linear.app/) | Product development for teams and agents | Agents as teammates in real issue UI; Intake, Plan, Build, Review strip; developer platform section |
| [Kiro](https://kiro.dev/) | Spec-driven agentic IDE | Specs that capture intent and verify results; animated loop of stages (signals to production) |
| [Factory](https://factory.com/) | Enterprise coding agents | Three numbered pillars (Control, Governance, Value); token-usage analytics and mission control screens |
| [Mastra](https://mastra.ai/) | TypeScript agent framework | Trace and eval dashboard in the hero; feature tabs each paired with a code file |
| [Trigger.dev](https://trigger.dev/) | Durable agents and workflows | Code sample second; "Copy setup prompt" CTA; realtime run status for your own frontend |
| [Lindy](https://www.lindy.ai/) | AI employee | Two-minute setup promise; skills and routines as templates; editable memory as plain files |
| [Cursor](https://cursor.com/) | Coding agent | Interactive product demos on painted backdrops; warm near-black theme |
| [Lovable](https://lovable.dev/) | App builder | Off-white warmth; sample prompts floating in the hero; big usage stats |

## How the sites look

In the browser, the sites stand apart through how they treat type and colour, not through which font they use. Kuga and Factory both use Geist, the same family as Tevrin, and still look nothing alike. Values below were read from each live page's computed styles on 13 December 2026.

| Site | Background | Headline type | Colour and signature |
| --- | --- | --- | --- |
| Kuga | Near-black `#0E0E0E` | Geist, weight 500 | Monochrome: warm off-white text `#F4F4F2`, warm grey `#A8A8A3`, white buttons. Colour comes only from the product screenshots. Two-tone headings (white line, then grey line), a rotating channel word in the hero, smoky texture behind it |
| Factory | Light grey `#F9F9F9` | Geist in capitals, plus Geist Mono and Geist Pixel | Uppercase mono nav and buttons, a one-line `curl` install under the hero |
| n8n | Off-white `#FAFAFA` with a dot grid | Custom wide face (Baumer Uniwidth), 64 px | Pink pill button `#FFBCCA`, monospace capital labels on buttons |
| Mastra | Black `#020202` | Custom face (Greed) plus Commit Mono | Green keyword highlight, orange announcement bar |
| Kiro | Lilac grey `#F2F1F4` | Rounded semi-mono (AWS Diatype) | Purple buttons, typewriter headline |
| Gumloop | Near-white | Gellix | Small colourful icons above the headline, black buttons |
| Relevance AI | White under a purple gradient hero | Inter | A mascot character, pill buttons |
| Linear | Near-black app frame | Inter Variable plus Berkeley Mono | Product UI builds in on load |
| Cursor | Warm off-white `#F7F7F4` | Custom face (CursorGothic), weight 400 | Quiet, light, almost no colour |

**Tevrin today**, at [www.tevrin.dev](https://www.tevrin.dev/): white background, Geist, an indigo pill button, the lifecycle preview with a spec gate under the hero, and three "Why Tevrin" cards. It's clean and readable, but it uses the default shadcn-style treatment, so nothing makes it recognisable. At the 24 px nav size, the gaps in the mark nearly close and the gradient reads as one blue ring.

The lesson for Tevrin: keep Geist, and own a treatment. Kuga's restraint (monochrome chrome, colour only in the product, two-tone headings) is the closest model for a governance product, with the indigo signal segment as the one accent.

## App UI patterns for agent products

Agent UX writing in 2026 agrees that chat is the wrong default for agents that act; the UI is a control surface of plans, approvals, logs and undo. Tevrin already has most of these, so the job is to surface them more consistently, not to build them.

| Pattern | What it means | Tevrin today | Next step |
| --- | --- | --- | --- |
| Plan preview (two-phase action) | Show the plan in plain words before acting; approve, edit or take over | Spec and plan gates in Build; gates in pipelines | Give every gate card the same three actions: approve, edit, take over |
| Autonomy dial | Per-task choice from suggest to act alone | Strict, advisory or autonomous chosen per run | Show the mode as a visible dial on the pack and run header, with a default per pack |
| Human checkpoint gates | Approval with context, notifications and a log | Gate inbox, one-click approval links, notifications | Treat the gate inbox as the app's home for returning users, like Linear's inbox |
| Rationale and evidence | Why the agent did it, sources, facts vs assumptions | Evidence block component; review reports | Add a "Why" panel to every gate and artefact: inputs used, rules passed, findings |
| Action receipts and undo | What changed, where, by which agent, how to reverse | Versioned artefacts, diffs, rollback, audit trail | Link each audit event to its diff and a rollback button |
| Activity timeline | Filterable log of decisions and tool calls with the current step pinned | Run graph with live status; replay | Add a timeline view beside the graph, with a verbosity toggle |
| Run controls | Start, stop, pause, resume with clear partial-state messages | Schedules can be paused | Pause and resume on a live run, with a note on in-flight tool calls |
| Role cards | Each agent's role, scope, tools and handoffs | Agents defined in the pack builder | Render agents as cards (name, model, tools, which artefacts it writes) on the canvas and run pages |
| Budget and time boxes | Spend and time caps with a live meter | Cost and tokens per run; a budget-exceeded event | A run-level budget meter with "continue past budget?" as a gate |
| Confidence and scope | How sure the agent is and what it may touch | HTTP tool tiers and approvals | Show tool scope as chips on each agent card |
| Repair | Admit the error, state the fix, offer a human path | Error states | Write failure states as: what happened, what Tevrin did, what you can do |

Two layout notes. Dashboard writers favour dark-first, denser screens with less card chrome for data-heavy tools, which suits the run and artefact pages. And keep the sign-in pages on `auth` visually continuous with the marketing site; a theme jump at sign-up reads as a different product.

## Recommendations for Tevrin's marketing site

The live home page still leads with the software lifecycle ("Ship software with AI agents, under human control"), and SPEC 1.0.0 §3.12 already plans the switch to Tevrin Engine in PR 9. These changes sharpen that plan rather than replace it.

1. **Make the hero canvas a real pack run.** Use one official pack, such as the job applications pack, with plain-English node names and one gate in the middle ("Approve the shortlist"). Animate a run moving through it with CSS only, so the first-load budget and the no-`@xyflow` rule hold, and stop the motion under reduced-motion.
2. **Cut the home page from 12 sections to about 8.** Merge Build a workflow, Rules and Runs into one tabbed "Design, run, govern" section; merge Share and Developers into one; move Works with into the hero's footer strip. Each remaining section answers one question a visitor has.
3. **Lead the copy with outcomes.** The planned headline lists three verbs. Test shorter options: "AI workflows you can watch, approve and ship." or "Agents that stop and ask." The gate is the idea no competitor owns as cleanly.
4. **Replace customer logos with honest proof.** There are no customers yet, and the current "Not a customer list" note is right. Use what is true: the five official packs as worked examples, real artefacts from a sample run, the changelog cadence, and later marketplace counts.
5. **Add a no-signup demo.** The Fake provider makes it cheap to run a pack in the browser without an account. A "Run a sample pack" button next to Get started matches the low-friction entry the best sites offer.
6. **Show the five packs as use cases, not features.** Each card states the job ("Turn a job ad into a tailored application"), the agents involved, and the gate where a person decides.
7. **Put code on the Developers section early.** One short token request and one run start, side by side, as PR 9 plans, plus a "Copy setup prompt" for coding agents.
8. **Add a pricing page now,** even if it only says free in preview and what limits apply. Visitors look for it, and Kuga shows pricing on the home page.
9. **Keep Tevrin Build as the second act.** A short section that reuses the six-phase strip, and links to `/product/build`. It proves the engine runs serious work.
10. **Use the changelog and FAQ as they are.** Both already match what strong sites do.

## Visual direction

Keep Tevrin's token system and change three things, so the brand reads as made by a person rather than generated from defaults.

- **Retire the gradient as a brand device.** Purple-to-teal gradients on round forms are now the most repeated look in AI logos. Keep indigo as the UI primary and use colour as signal: indigo for "active", the existing success and warning tokens for status.
- **Give headlines a recognisable treatment.** Kuga and Factory show that Geist can look distinctive with a deliberate treatment: two-tone headings, Geist Mono for labels, tight tracking. Try that first. Only if it still reads as default, add a display face for headlines, such as Instrument Serif or Bricolage Grotesque, self-hosted through @fontsource so the CSP stays `font-src 'self'`.
- **Pick one signature move and repeat it.** The natural one for Tevrin is the gate: a short gap in a line, the mark's segments lighting up stage by stage, and a pause that waits for a person. Use it in the hero animation, loaders, the run graph and empty states.
- **Motion with purpose.** Animate only what explains the product (a run advancing, a gate opening), keep the existing 150 to 250 ms durations, and honour reduced-motion everywhere.
- **Theme.** Keep the system default. Show dark product previews on the marketing page in both themes, and make sure the auth pages match.

## Logo decision

Keep the Tevrin mark and evolve it (option B below); a full redesign would throw away the one brand idea that fits both Tevrin Engine and Tevrin Build.

**Why keep it.** The segmented ring with gaps is a real idea, not decoration: work moves in stages and stops at gates. That is still true of any pipeline in the engine. The silhouette (hexagon plus a solid T in the centre) is also more distinctive than the circle-with-empty-centre marks most AI companies now share.

**What no longer fits.** The brand page says the six segments are the six lifecycle phases. Since 1.0.0 leads with the engine, where pipelines have any number of stages, that story belongs to Tevrin Build only. And the indigo-to-cyan gradient puts the mark in the crowded purple-to-teal AI look.

**Changes:**

1. Re-tell the meaning in `docs/brand.md`: segments are stages, gaps are gates. Six is the shape, not a count of phases.
2. Make the mark one colour (foreground) with a single indigo signal segment, the "active stage" (option B). The mono variants already exist, so this is a small change in `frontend/scripts/brand-assets.ts`.
3. Use the segments as Tevrin's live indicator (option C): loader, run-status favicon and the hero animation. This turns the logo into the product's signature move.
4. Keep the wordmark and the name. Add a small-size mark for 16 to 24 px with thicker segments and wider gaps; on the live site's nav the gaps nearly close and the mark reads as a plain ring.

Option B′ (amber signal) is warmer and more ownable, but amber is already Tevrin's warning colour, so it would blur status meaning. Choose B unless the warning token changes.

The image below sets out the options on dark and light backgrounds.

&#91;image: Tevrin logo options A, B, B′ and C on dark and light backgrounds\]

## Skills delivered

Three skills turn this research into instructions agents can follow. They are written to work for any AI product, with Tevrin as the first user.

| Skill | Use it when | What it gives an agent |
| --- | --- | --- |
| `ai-product-marketing-site` | Building or reworking home, product or pricing pages | Fact-gathering steps, an 8 to 9 section home page structure, copy rules, honest-proof rules, performance and accessibility limits, review checklist |
| `agent-app-ui` | Building run, gate, artefact, agent or marketplace screens | Core objects and what each detail view shows, 10 agent UX patterns, status and interaction rules, review checklist |
| `ai-brand-direction` | Creating or auditing a logo, palette, type or motion system | The generic AI tells to avoid, a four-test audit, keep/evolve/replace rules, direction principles, deliverables |

The skills fit beside your existing spec and stack skills: a spec agent can cite them as constraints, and a frontend agent can load them before it builds.

## Sources

Sites reviewed: [Kuga](https://kuga.ai/), [n8n](https://n8n.io/), [Relevance AI](https://relevanceai.com/), [Gumloop](https://www.gumloop.com/), [Linear](https://linear.app/), [Kiro](https://kiro.dev/), [Factory](https://factory.com/), [Mastra](https://mastra.ai/), [Trigger.dev](https://trigger.dev/), [Lindy](https://www.lindy.ai/), [Cursor](https://cursor.com/), [Lovable](https://lovable.dev/). Nine of these, and the live Tevrin site, were also opened in a browser on 13 December 2026 for screenshots and computed fonts and colours.

Design and UX writing:

- [Landing Page Design Trends 2026](https://store.muz.li/articles/landing-page-design-trends-2026) (Muzli)
- [10 SaaS Landing Page Trends for 2026](https://www.saasframe.io/blog/10-saas-landing-page-trends-for-2026-with-real-examples) (SaaSFrame)
- [Designing For Agentic AI: Practical UX Patterns](https://smashingmagazine.com/2026/02/designing-agentic-ai-practical-ux-patterns/) (Smashing Magazine)
- [Agent UX Patterns: Chat-First UX Fails](https://hatchworks.com/blog/ai-agents/agent-ux-patterns/) (HatchWorks)
- [Why AI Company Logos All Look Alike](https://braindetox.kr/en/posts/ai_logo_design_convergence_2026.html) (Braindetox)
- [SaaS Dashboard Design Trends in 2026](https://dev.to/thekitbase/saas-dashboard-design-trends-in-2026-with-examples-121m) (TheKitBase)
- [Web Design Trends 2026](https://bubble.io/blog/web-design-trends/) (Bubble)

Tevrin: [repository](https://github.com/BenFielder1/AI-Driven-Engineering-Platform) (SPEC.md 1.0.0, docs/brand.md, the marketing components and brand assets).
