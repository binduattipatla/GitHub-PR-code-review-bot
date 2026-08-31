# Claude code review bot for GitHub PRs

An ASP.NET Core (.NET 10) service that receives GitHub `pull_request` webhooks, sends the PR diff to Claude, and posts the result back as a pull request review with inline comments on the changed lines.

```
GitHub ──webhook──▶ /api/github/webhook ──▶ queue ──▶ worker
                     (verify signature,                │ 1. fetch PR files + patches
                      reply 202 at once)               │ 2. number the diff lines, send to Claude
                                                       │ 3. validate each comment against the diff
                                                       ▼ 4. POST a review (inline comments + summary)
```

## How it behaves

- Reviews run when a PR is opened, reopened, marked ready for review, or gets new commits (`synchronize`). Draft PRs are skipped unless `Review:SkipDraftPullRequests` is `false`.
- Each head commit is reviewed once; duplicate deliveries are ignored.
- Each diff line is sent with its new-file line number, so Claude can cite exact lines. Before posting, every comment is checked against the parsed diff. A comment that points outside the diff is moved into the review summary under "Additional notes" instead of being dropped. If GitHub still rejects the inline comments, the bot posts the whole review as one comment.
- Claude can attach GitHub `suggestion` blocks, which you can apply with one click.
- The bot always posts a `COMMENT` review. It never approves or requests changes.
- If new commits land while a review is running, the stale review is discarded. The newer commit gets its own review.
- Lock files, minified files, images, deleted files, very large patches, and anything over the total diff budget are skipped. Skipped files are listed in the review.
- The PR title, description and code are passed to Claude as untrusted data, and the prompt tells Claude not to follow instructions found inside them.

## Setup

### 1. Credentials

**Claude:** set `ANTHROPIC_API_KEY` (from the Claude Console). On your own machine you can instead run `ant auth login`, and the SDK picks up that sign-in automatically.

**GitHub:** choose one option.

| Option | Setup | Comments appear as |
|---|---|---|
| **Personal access token** (quickest) | Create a fine-grained token with **Pull requests: Read and write** and **Contents: Read** on the repos. Set `GitHub__Token`. | You |
| **GitHub App** (recommended for teams) | Create an App with the **Pull requests: Read and write** and **Contents: Read** permissions, subscribe it to **Pull request** events, and install it on the repos. Set `GitHub__AppId` and `GitHub__PrivateKeyPath` (or `GitHub__PrivateKey` with the PEM contents). | `your-app[bot]` |

If you use an App, set its webhook URL and secret in the App settings. With a token, add the webhook on each repository instead.

### 2. Webhook

On the repository, go to **Settings → Webhooks → Add webhook**:

- Payload URL: `https://<your-host>/api/github/webhook`
- Content type: `application/json`
- Secret: a long random string. Set the same value as `GitHub__WebhookSecret`.
- Events: **Let me select individual events → Pull requests**

### 3. Run

```bash
export GitHub__WebhookSecret=...        # required
export GitHub__Token=github_pat_...     # or the GitHub App settings
export ANTHROPIC_API_KEY=sk-ant-...

dotnet run --project src/ReviewBot      # listens on http://localhost:5000
```

GitHub needs a public URL to deliver webhooks. For local testing, use a tunnel such as `ngrok http 5000` or [smee.io](https://smee.io) and use the tunnel URL as the payload URL.

On Windows PowerShell, use `$env:GitHub__WebhookSecret = "..."`. You can also put the values in `dotnet user-secrets` or `appsettings.Development.json`, but don't commit secrets.

**Docker:**

```bash
docker build -t review-bot .
docker run -p 8080:8080 \
  -e GitHub__WebhookSecret=... -e GitHub__Token=... -e ANTHROPIC_API_KEY=... \
  review-bot
```

### Try it without GitHub

Review a local diff and print the result to the terminal. This needs only Claude credentials:

```bash
git diff main > changes.diff
dotnet run --project src/ReviewBot -- review-diff changes.diff
```

## Configuration

These settings live in `src/ReviewBot/appsettings.json`. Any of them can be overridden with an environment variable, using `__` as the separator, for example `Review__Effort=medium`.

| Setting | Default | Meaning |
|---|---|---|
| `GitHub:WebhookSecret` | — | Required. Used to verify `X-Hub-Signature-256`. |
| `GitHub:Token` | — | PAT mode. |
| `GitHub:AppId`, `GitHub:PrivateKey` / `GitHub:PrivateKeyPath` | — | GitHub App mode. Takes precedence over `Token`. |
| `GitHub:ApiBaseUrl` | `https://api.github.com` | For GitHub Enterprise Server, use `https://<host>/api/v3`. |
| `Review:Model` | `claude-opus-5-5` | Claude model id. |
| `Review:Effort` | `high` | `low` / `medium` / `high` / `xhigh` / `max`. Lower values are faster and cheaper. Higher values review more thoroughly. |
| `Review:MaxOutputTokens` | `16000` | Cap on the response length. |
| `Review:MaxDiffCharacters` | `400000` | Total diff size sent per review. Smaller files are included first. |
| `Review:MaxFilePatchCharacters` | `60000` | Larger single-file patches are skipped. |
| `Review:MaxComments` | `25` | Most comments posted per review. |
| `Review:SkipDraftPullRequests` | `true` | |
| `Review:IgnorePatterns` | lock files, minified files, images, … | Glob patterns matched against file paths. |
| `Review:ExtraInstructions` | — | Extra guidance added to the prompt, for example "We use Dapper; flag raw string SQL." |

If Claude's safety classifier declines a request, the API retries it once on its recommended fallback model (server-side fallback, beta). If the retry also fails, the review is logged as failed.

## Endpoints

- `POST /api/github/webhook`: GitHub webhook receiver.
- `GET /healthz`: liveness check.

## Development

```bash
dotnet test
```

```
src/ReviewBot/
  Program.cs                    DI, endpoints, `review-diff` CLI entry
  Options.cs                    GitHub / Review settings
  Webhooks/                     signature check, payload models, endpoint
  GitHub/                       REST client, PAT / GitHub App token provider
  Diff/DiffParser.cs            patch parsing, line numbers, rendering for the prompt
  Reviews/                      queue, worker, prompt, Claude call, comment validation
  LocalReview.cs                `review-diff` dry run
tests/ReviewBot.Tests/          unit and endpoint tests
```

### Limitations

- The queue is in memory. Jobs waiting when the process restarts are lost, and the next push or a webhook redelivery from GitHub's UI triggers them again. Run a single instance, or swap `ReviewQueue` for a durable queue to scale out.
- Comments are only placed on the new side of the diff (added or unchanged lines). Problems with removed code go into the summary.
- Each PR is reviewed from its diff alone. Claude does not see the rest of the repository.
