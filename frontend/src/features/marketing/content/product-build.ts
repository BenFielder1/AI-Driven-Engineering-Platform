import { docs, type ProductPageContent } from './product'

/**
 * FR-543, FR-541, §7.1 coverage (Build rows): `/product/build`. Tevrin Build runs the software development lifecycle.
 * Sources: the 0.1.0–0.5.0 specs (lifecycle §4.1–§4.5, artefacts §4.3, guardian, review, releases, Git hosts 0.2.0 §3.7
 * and 0.4.0 §3.5–§3.7, trackers 0.5.0 §3.2, stacks 0.4.0 §3.1 and 0.5.0 §3.4, deployments 0.4.0 §3.8–§3.10 and 0.5.0
 * §3.5), 1.0.0 FR-527 (Build projects) and docs/guides.
 */
export const buildPage: ProductPageContent = {
  path: '/product/build',
  eyebrow: 'Tevrin Build',
  title: 'From idea to release.',
  second: 'With a gate between each phase.',
  lead: 'Tevrin Build runs the software development lifecycle. Specialised agents refine, specify, plan, write, review and release your software, and you approve the work at each gate.',
  sections: [
    {
      id: 'lifecycle',
      eyebrow: 'The lifecycle',
      title: 'Six phases, each with its own agent',
      body: [
        'A build project moves through Refinement, Specification, Planning, Execution, Review and Release, with an optional Analysis phase first.',
        'A deterministic state machine decides what can happen next, and gates stop the work until a person decides.',
      ],
      bullets: [
        'Strict, advisory and autonomous approval modes',
        'Spec approval, plan approval, pre-release and escalation gates',
        'Signed, single-use approval links in notifications',
        'Every transition recorded with who asked and why',
      ],
      docs: docs('Your first project', 'getting-started/first-project/'),
      preview: 'lifecycle',
    },
    {
      id: 'artifacts',
      eyebrow: 'Artefacts',
      title: 'Versioned artefacts and rollback',
      body: [
        'Each phase writes a Markdown artefact: the project request, the technical specification and the implementation plan. Approving one locks it with a content hash.',
        'Changes are new versions, so you can always see what changed. Roll back to any earlier checkpoint without rewriting history.',
      ],
      bullets: [
        'Side-by-side diffs between any two versions',
        'Edit drafts yourself, or restore an earlier version',
        'SHA-256 hashes with integrity alerts',
        'Invalidation when an upstream artefact changes',
      ],
      docs: docs('Architecture', 'reference/architecture/'),
      preview: 'artifacts',
    },
    {
      id: 'review',
      eyebrow: 'Review and release',
      title: 'Guardian checks, review cycles and releases',
      body: [
        'The Execution Guardian checks every step: one at a time, within the plan and its file limits, with no secrets.',
        'Review scores the code against the spec and your Git host’s checks, and runs another cycle when it falls short. The release merges, tags and publishes.',
      ],
      bullets: [
        'A compliance score and drift from the spec',
        'Escalation when a cycle doesn’t improve the score',
        'Semver release versions and numbered checkpoints',
        'Merge, tag and a release on your Git host',
      ],
      docs: docs('Your first project', 'getting-started/first-project/'),
      preview: 'agent-runs',
    },
    {
      id: 'integrations',
      eyebrow: 'Integrations',
      title: 'Git hosts, trackers, stacks and deployments',
      body: [
        'Tevrin works on a branch per version with one pull request, imports tracker items as a read-only snapshot, and composes or infers your stack.',
        'Review waits for a preview deployment, and a release rolls out production with its databases.',
      ],
      bullets: [
        'GitHub, GitLab and Bitbucket Cloud, or import an existing repository',
        'Jira, Linear, GitHub Issues and GitLab Issues imports',
        'Stack composition, and inference for an existing repository',
        'Vercel, Netlify, Cloudflare, GitHub Pages, Render and Railway',
        'Supabase, Render Postgres and Railway Postgres per environment',
      ],
      docs: docs('Deployments and databases guide', 'guides/deployments-and-databases/'),
      preview: 'deployments',
    },
  ],
}
