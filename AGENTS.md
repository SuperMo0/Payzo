## Agent skills

### Issue tracker

Issues and specs live in GitHub Issues on SuperMo0/Payzo. See `docs/agents/issue-tracker.md`.

### Triage labels

The five default roles, each label named after its role. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: one `GLOSSARY.md` and `docs/adr/` at the root. See `docs/agents/domain.md`.

## Rules

- Commits use Conventional Commits, and the repository owner is the only author of every commit, pull request and issue: use the owner's git identity from `git log`, with no co-author, "Generated with" or session lines.
- Before any UI work, load the `vercel-react-best-practices` skill and follow it.
- Audit every UI pull request against Google's `modern-web-guidance` skill, and fix or explain each finding before asking for review.
- The frontend shows what the API returns: when a screen needs combined, totalled or reshaped data, build a proper API endpoint for it instead of aggregating or working around it in the client.

## Stack

- **Server:** one ASP.NET Core app on .NET 11 with minimal APIs and EF Core, split into modules under `src/Payzo.Server/Modules`. PostgreSQL 18 keeps the records; Redis 8 keeps only data that expires.
- **App:** React, TypeScript and Vite in `web/apps/payzo`, with shadcn/ui on Base UI, Tailwind CSS, TanStack Query and TanStack Router. Arabic first, right to left.
- **Between them:** `openapi/payzo.json` describes the API, and Orval generates the app's client from it.
- **Tracing, metrics and logs:** OpenTelemetry, through a collector that removes personal data (`deploy/telemetry/collector.yaml`).

## Commands

- Start everything: `docker compose up --build --wait`. The app is on http://localhost:8080 and the traces are on http://localhost:3000.
- Server: `dotnet test`, and `dotnet format --verify-no-changes`.
- Web, in `web/`: `pnpm install` once, then `pnpm typecheck`, `pnpm lint`, `pnpm format:check` and `pnpm build`.
- Browser tests, in `web/`: `pnpm test:browser`. To test a stack that is already running, set the variables named in `web/e2e/stack.ts`.
- After changing an endpoint: `scripts/api-client.sh`, and commit what it changes.
- After changing a module's tables: `scripts/add-migration.sh <Module> <Name>`. The migration also grants `payzo_app`, the server's own database role, exactly what it needs.

The server, web and browser commands can run at the same time, and in several worktrees at once: the tests start their own containers on free ports. To run the stack itself in more than one worktree, give each its own `.env` (copy `.env.example`).

## Money and engineering practices

- Before touching anything that stores, moves or shows an amount, read `docs/agents/money.md`. Each of its rules needs a test.
- Before writing or reviewing code, read `docs/agents/engineering.md`: where code goes, how modules talk, how errors and tests work.
- Finish each ticket with a short plain-language explanation in `docs/learn/`, written for someone who is learning.
