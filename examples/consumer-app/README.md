# Consumer app sample

A small Node script that calls the Tevrin consumer API the way [Integrate a workflow](../../docs/guides/integrate-a-workflow.md) describes. It has no dependencies and no secrets in the repo: everything comes from environment variables. It replaces nothing in Tevrin.

It does this, in order:

1. Gets an access token with the client credentials grant, and lists the workflows the app can use.
2. Gets a token for the chosen workflow's scope (`pack:<slug>`) and reads the workflow's description.
3. Starts a run with an `Idempotency-Key`.
4. Polls the run until it ends. When it waits at a gate, it approves the gate with a `decidedBy` label.
5. Prints the newest version of each artefact the run made, and exits 0 when the run completed.

## Before you run it

You need an app with access to a workflow, and an LLM binding on the app. In Tevrin:

1. **Apps → New app.** Copy the client id and the client secret. The secret shows once.
2. **Marketplace**, open a workflow, and use **Use in an app** to request access.
3. On the app's **Settings** page, choose an LLM provider, model and connection. Runs spend that connection's keys.

Node 18 or newer is required (built-in `fetch`).

## Run it

| Variable | Required | Meaning |
| --- | --- | --- |
| `AUTH_URL` | yes | The auth host. Hosted: `https://auth.tevrin.dev`. Local cluster: `http://localhost:8081`. Dev loop: `http://localhost:5081` |
| `API_URL` | yes | The consumer API. Hosted: `https://api.tevrin.dev`. Local cluster: `http://localhost:8082`. Dev loop: `http://localhost:5082` |
| `CLIENT_ID` | yes | The app's client id (`app_…`) |
| `CLIENT_SECRET` | yes | The app's client secret (`tevrin_cs_…`) |
| `WORKFLOW` | no | The workflow slug. Default: the first one listed |
| `PIPELINE` | no | The pipeline id. Default: the workflow's first |
| `INPUTS` | no | A JSON object of input artefacts by key. Take the keys and schemas from the workflow's description |
| `SUBJECT` | no | Your label for whose run it is. Default `example` |
| `APPROVAL_MODE` | no | One of the pipeline's approval modes |
| `DECIDED_BY` | no | The `decidedBy` label on gate decisions. Default `consumer-app-example` |
| `MAX_WAIT_SECONDS` | no | How long to wait for the run. Default `600` |

```bash
export AUTH_URL=http://localhost:8081
export API_URL=http://localhost:8082
export CLIENT_ID=app_…
export CLIENT_SECRET=…        # keep it out of shell history if you can
export WORKFLOW=acme-triage
export INPUTS='{"ticket":{"text":"The export button is broken"}}'
node examples/consumer-app/run.mjs
```

Expected output: the workflow list, `Started run …` with status 201, status lines, `Approved gate …` when the run reaches one, then each artefact's content and `Run … completed.`

| Exit code | Meaning |
| --- | --- |
| 0 | The run completed |
| 1 | No access to a workflow, a failed or cancelled run, a run waiting for an input, a timeout, or an API error (the message has the `errorCode`) |
| 2 | A required variable is missing |

Every real run spends the app owner's LLM keys. Use a small workflow.

## What to copy

`run.mjs` is one file. Its `getToken` and `api` helpers show the token request, a new token on 401, and waiting out a 429 with `Retry-After`. To receive webhooks instead of polling, see the signature verification samples in the guide.
