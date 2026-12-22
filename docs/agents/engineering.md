# Engineering practices

## Server

- **Modules.** `Accounts`, `Banks`, `Payments`, `Ledger`, `Shops` and `Admin` live in `src/Payzo.Server/Modules`. A module uses another only through its `Contracts` namespace, and `ModuleBoundaryTests` fails the build otherwise. Each has its own `DbContext`, database schema and migrations.
- **Vertical slices.** One folder per use case, such as `Payments/SendMoney/`, holds its endpoint, request, validation and handler.
- **Stateless.** Two copies always run, so anything one request leaves for the next goes to PostgreSQL, or to Redis if it expires.
- **Errors.** Every error is a problem document (RFC 9457). Give each error the app reacts to its own stable `type`.
- **Input** is validated at the edge with .NET's built-in validation, and FluentValidation for richer rules.
- **Outside calls** go through `Microsoft.Extensions.Http.Resilience`: time limits, retries with jitter, and circuit breakers. Money instructions follow `money.md` instead of blind retries.
- **Time** comes from `TimeProvider`. **Settings** are typed options, checked when the server starts.
- **Personal data** stays out of logs, traces and URLs. The collector masks phone numbers as a second line of defence.

## App

- **Features.** `src/features/<feature>/` holds a feature's screens, components and hooks, and uses other features only through `src/shared/`. Files in `src/routes/` stay thin.
- **Containers and components.** A container fetches data and handles actions. A presentational component takes typed props and renders them.
- **Server data** lives in TanStack Query, through the generated hooks in `src/shared/api/generated`. A small Zustand store holds real client state, such as theme or a hidden balance.
- **Zod at every boundary:** API answers (generated already), forms, search params, QR codes and stored settings.
- **Every screen** has a loading, error and success state. `ErrorState` words the error and offers a retry; `useLastError` keeps it on screen while the retry runs. `welcome-screen.tsx` shows the pattern.
- **Words** come from `src/shared/i18n`, Arabic first. Use logical styles (`ms-`, `pe-`, `text-start`) so layouts work in both directions.
- **Components** come from shadcn/ui on Base UI and are restyled in `src/shared/ui`. Things people tap are at least 44 px high.

## Tests

- **Two places to test:** the running server called over HTTP (`tests/Payzo.Server.Tests`), and the real app in a phone-sized browser (`web/e2e`). Only pure calculations get unit tests.
- Tests do what a person or a bank could do, and check what they would see. Expected amounts are worked out by hand.
- PostgreSQL, Redis and the rest are real and run in containers.
