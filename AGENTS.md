## Agent skills

### Issue tracker

Issues live in GitHub Issues on SuperMo0/Payzo. See `docs/agents/issue-tracker.md`. The spec is `docs/spec.md` and changes only by pull request.

### Triage labels

The five default roles, each label named after its role. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: one `GLOSSARY.md` and `docs/adr/` at the root. See `docs/agents/domain.md`.

## Rules

- Commits use Conventional Commits, and the repository owner is the only author of every commit, pull request and issue: use the owner's git identity from `git log`, with no co-author, "Generated with" or session lines.
- Before writing something from scratch, look for the industry's standard tool and use it, everywhere: app, server, database and Redis. See `docs/agents/standards.md`, which also lists the RFCs we follow.
- For anything that changes how Payzo looks or moves, use the `impeccable` skill.
- Before any UI work, load the `vercel-react-best-practices` skill and follow it.
- Audit every UI pull request against Google's `modern-web-guidance` skill, running `modern-web-guidance@1.0.5` where it says `@latest`, and fix or explain each finding before asking for review.
- The frontend shows what the API returns: when a screen needs combined, totalled or reshaped data, build a proper API endpoint for it instead of aggregating or working around it in the client.
- Fix what a security check finds. If a finding is no real risk, accept it with a written reason where that check looks: `deploy/zap/rules.tsv` (ZAP), `.grype.yaml` (container images), `.github/dependency-review.yml` (licences, and weaknesses in the app's packages), a `NuGetAuditSuppress` in `Directory.Build.props` (weaknesses in the server's packages), a `zizmor: ignore[rule]` comment (workflows), or the comment on the dismissed alert (CodeQL). `scripts/security-exceptions.mjs` checks that the reason is there, except on GitHub's alerts.
- In workflows, pin every action to a full commit SHA with its version in a comment, and give each job only the permissions it needs.
- Never run an active attack scan against production.

## Stack

- **Server:** one ASP.NET Core app on .NET 11 with minimal APIs and EF Core, split into modules under `src/Payzo.Server/Modules`. PostgreSQL 18 keeps the records, and its row-level security never shows one person's rows to another; Redis 8 keeps only data that expires.
- **Worker:** the same program with the setting `RunsAs: Worker` and its own database user. It publishes events, which the servers save with CAP, through Kafka, and tells people about them (ADR 0011).
- **Test bank:** a program of its own in `src/TestBank`, with two invented banks. It contains the gateway in `src/BankGateway`, which banks can run one day (ADR 0008). `src/BankMessages` has the signed messages that go between it and the server.
- **App:** React, TypeScript and Vite in `web/apps/payzo`, with shadcn/ui on Base UI, Tailwind CSS, TanStack Query and TanStack Router. Arabic first, right to left.
- **Look:** colours, fonts and components that every app shares, in `web/packages/ui`, shown by Storybook in `web/gallery`.
- **Between them:** `openapi/payzo.json` describes the API, and Orval generates the app's client from it.
- **Tracing, metrics and logs:** OpenTelemetry, through a collector that removes personal data (`deploy/telemetry/collector.yaml`).

## Commands

- Start everything: `docker compose up --build --wait`. The app is on http://localhost:8080, the traces are on http://localhost:3000, and the test bank is on http://test-bank.localhost:8090. Sign-in codes appear at http://localhost:8080/api/v1/developer/inbox, and notifications and emails at http://localhost:8025. If `migrate` says that PostgreSQL has no user `payzo_worker`, the database is from before it: run `docker compose down --volumes` once, which deletes it.
- Server: `dotnet test`, which needs Node too, and `dotnet format --verify-no-changes`.
- Web, in `web/`: `pnpm install` once, then `pnpm typecheck`, `pnpm lint`, `pnpm format:check`, `pnpm test:unit`, `pnpm build`, and after it `pnpm size`, which checks the limits of what a phone downloads.
- Component gallery, in `web/`: `pnpm gallery` opens it, and `pnpm test:gallery` tests it.
- Browser tests, in `web/`: `pnpm test:browser`. They and the gallery's tests need a browser, installed once with `pnpm --filter @payzo/e2e exec playwright install chromium webkit`. Without WebKit, the engine of Safari, its tests run only on GitHub. To test a stack that is already running, set the variables named in `web/e2e/stack.ts`.
- Look for security mistakes in the running app: `docker compose run --rm zap`. If ZAP can't write its report on Linux, run `chmod o+w deploy/zap` first.
- Reasons of accepted security findings, and licences of the server's packages: `node scripts/security-exceptions.mjs`, and `node scripts/server-licences.mjs` after a `dotnet restore`.
- Open a message of a bank that Payzo kept, on a computer without internet: `node scripts/open-bank-message.mjs <private key> <row> <fingerprint of the bank's key>`. ADR 0010 says who has the key.
- Events, on a running stack: `docker compose run --rm worker events send-again` gives Kafka those of the last 7 days once more, `events set-aside` lists those whose messages couldn't be sent or that nobody can read, and `events try-again` tries them once more.
- After changing the logo: `pnpm brand` in `web/`, and commit what it changes.
- After changing an endpoint: `scripts/api-client.sh`, and commit what it changes.
- After changing a module's tables: `scripts/add-migration.sh <Module> <Name>`. Then write the grants into the migration by hand: `payzo_app`, the role the servers sign in with, and `payzo_worker`, that of the worker, can do only what a migration grants them.

The server, web and browser commands can run at the same time, and in several worktrees at once: the tests start their own containers on free ports. To run the stack itself in more than one worktree, give each its own `.env` (copy `.env.example`).

## Money and engineering practices

- Before touching anything that stores, moves or shows an amount, read `docs/agents/money.md`. Each of its rules needs a test.
- Before writing or reviewing code, read `docs/agents/engineering.md`: where code goes, how modules talk, how errors and tests work.
- Finish each ticket with a short plain-language explanation in `docs/learn/`, written for someone who is learning.
