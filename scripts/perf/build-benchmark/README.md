# Build benchmark (FR-639)

Measures Build execution on a real provider, on Tevrin 1.0.0 and 1.1.0, with the same specification and the same 12-step plan. **Every measured run costs money.** Run it by hand; it isn't part of CI.

| File | What it is |
| --- | --- |
| `input/` | The project request, the specification (Shedshare, a tool-lending app: 32,767 bytes, about 5,850 words, roughly 8,000 tokens) and `plan.json` (12 steps) |
| `run.mjs` | One run: makes a project, puts the input in place, executes, writes `results/<label>-<project id>.json` and prints a table row |
| `compare.mjs` | The table for PROGRESS.md, and the check of the two targets in SPEC §1. Free |
| `build-benchmark.test.mjs` | `node --test scripts/perf/build-benchmark/build-benchmark.test.mjs`. Free, no network |

`plan.json` has the 1.1.0 fields (`sections`, `read`, `shared`). `run.mjs` leaves them out for 1.0.0, which doesn't know them. Steps 2, 3 and 4 can run together, and so can some later ones (5 with 7, 6 with 9). Step 8 declares 18 files, to get near the tool limit.

## Before you start

- Node 24, and this folder from the 1.1.0 checkout. The same scripts measure both versions.
- The provider connected in Tevrin (Settings, Connections, or the server's key). The scripts never see a key.
- Use **Anthropic**. 1.0.0 doesn't report cached tokens. It never asks Anthropic to cache, so there all its input is uncached. Other providers cache by themselves, 1.0.0 can't show how much, and the first target can't be checked.
- The same model for every run. The examples use `claude-sonnet-5-5`, which both versions know with a price.

Sign-in details come from the environment (PowerShell 7):

```powershell
$env:TEVRIN_EMAIL = 'you@example.com'
$env:TEVRIN_PASSWORD = Read-Host -MaskInput 'Password'
```

Or set `TEVRIN_TOKEN` to an API token. With a password, the script makes a token for the run and revokes it at the end.

## Order

1.0.0 first, because a database that 1.1.0 has upgraded can't go back.

**1. Deploy 1.0.0**, from its tag in its own folder:

```bash
git worktree add ../tevrin-1.0.0 1.0.0
cp deploy/k8s/overlays/local/{secrets,auth-secrets}.env ../tevrin-1.0.0/deploy/k8s/overlays/local/
(cd ../tevrin-1.0.0 && ./deploy/scripts/deploy-local.sh)
```

If the cluster already ran 1.1.0, first run `./deploy/scripts/teardown-local.sh --wipe-data`. **That deletes all local Tevrin data.**

**2. Measure 1.0.0:**

```bash
node scripts/perf/build-benchmark/run.mjs --label 1.0.0 --provider anthropic --model claude-sonnet-5-5 --yes-this-costs-money-on anthropic
```

**3. Deploy 1.1.0** from its checkout with `./deploy/scripts/deploy-local.sh`. It keeps the data.

**4. Measure 1.1.0**, one step at a time and then three:

```bash
node scripts/perf/build-benchmark/run.mjs --label 1.1.0-n1 --provider anthropic --model claude-sonnet-5-5 --yes-this-costs-money-on anthropic
node scripts/perf/build-benchmark/run.mjs --label 1.1.0-n3 --provider anthropic --model claude-sonnet-5-5 --yes-this-costs-money-on anthropic
```

**5. Compare**, and paste the output into PROGRESS.md:

```bash
node scripts/perf/build-benchmark/compare.mjs
```

For a free rehearsal of the whole path, use `--provider fake --model <the Fake provider's model>` with `--yes-this-costs-money-on fake` and `--out <another folder>`. `compare.mjs` refuses rehearsals.

**Repeats:** one run of each label shows whether everything works. Three of each is sensible for a decision, because the model answers differently each time. Run one at a time, with nothing else running on the instance.

**Other addresses:** the default is `http://localhost:8080`. For the dev loop, add `--base-url http://localhost:3000 --auth-url http://localhost:5081`. `--help` lists the rest.

## What it may cost

These are estimates from prompt sizes and turn counts, not measurements. The first run of each label will correct them.

| | Input tokens a step | Input tokens a run | Cost a run (Sonnet 5.5) |
| --- | --- | --- | --- |
| 1.0.0 | about 12 turns, each sending 25,000 to 40,000 | 4 to 6 million | about $10 |
| 1.1.0 | about 25 turns, each sending about 45,000, mostly cached | 10 to 13 million | about $5 to $6 |

Output is estimated at 150,000 tokens a run. Retries add to all of it.

The project's token budget is the safety stop: 12 million for 1.0.0 and 40 million for 1.1.0, or `--token-budget`. It counts every token, cached ones too. Steps that are already running can go past it.

## Stopping

Ctrl+C pauses execution, writes what was measured and exits. A step that is already running still finishes, and costs. A second Ctrl+C leaves at once **without pausing**: then pause the project on its Execution page.

If the script was closed, `--collect <project id>` with the same label, provider and model measures the project again for free. Do this before upgrading: a 1.0.0 project can't be collected from 1.1.0.

## Memory of the api host (SPEC §8)

The limit is 1 GiB (`deploy/k8s/base/api.yaml`). Restart the pod before a run, so that the peak belongs to it:

```bash
kubectl --context docker-desktop -n tevrin rollout restart deploy/api
kubectl --context docker-desktop -n tevrin rollout status deploy/api
```

After the run, before anything restarts:

```bash
kubectl --context docker-desktop -n tevrin exec deploy/api -- cat /sys/fs/cgroup/memory.peak /sys/fs/cgroup/memory.events
kubectl --context docker-desktop -n tevrin get pods
```

Record `memory.peak` (bytes, file cache included) for `1.1.0-n1` and `1.1.0-n3`. `oom_kill` and the pod's restarts must be 0; a restart also resets the peak.

## How to read the numbers

- **Not reported** means that the version doesn't give the number. It is never written as 0. For 1.0.0 that is cached input, cache writes and continuations, and the cost of a model without a price.
- **Only the steps count.** The agents that write the specification and plan drafts, which are replaced, are listed in the JSON under `outsideExecution`. When the instance has the Fake provider, it writes those drafts for free, and it also takes the review that starts after the last step. A review that still reaches the paid provider shows there.
- **Uncached input** is the API's number, which leaves cache writes out. The check of the first target adds them, because they cost full price or more (D-1.1.0-58), and also prints the reduction without them.
- **Limit hits:** in 1.0.0, attempts with a tool call refused with `TOOL_LIMIT`. In 1.1.0, continuations, plus a last conversation that used all its calls. A last conversation that ended at the turn or size limit can't be seen.
- **A failed attempt caused by the limit** is any failed attempt that reached a limit, because the API doesn't say why an attempt failed.
- **Time** runs from the first step's agent run to the last step's end, on the server's clock. `mostRunsAtOnce` in the JSON shows whether steps really ran together.
- A run that didn't complete gets its own row and isn't in the means. If a step blocked it, its unfinished steps count against the second target.

## What it changes, and cleaning up

Each run leaves one project, "Build benchmark …", with a local Git repository on the instance. It changes no connection, no server setting and no other project. Delete the projects in Tevrin when the results are recorded, and remove the 1.0.0 folder with `git worktree remove --force ../tevrin-1.0.0` (it holds copies of your secrets files).
