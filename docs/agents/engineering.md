# Engineering practices

## Server

- **Modules.** `Accounts`, `Banks`, `Payments`, `Ledger`, `Shops` and `Admin` live in `src/Payzo.Server/Modules`. A module uses another only through its `Contracts` namespace, and `ModuleBoundaryTests` fails the build otherwise. Each has its own `DbContext`, database schema and migrations, and its SQL never names another module's schema.
- **Vertical slices.** One file per use case, such as `Accounts/SignIn/SignUp.cs`, holds its endpoint, request, validation and handler. Use cases that share something, such as the steps of a sign-in, share a folder. The handler is a lambda, written inside `MapGet`, `MapPost`, `MapPut` or `MapDelete`, because CodeQL's security check skips every other endpoint, `MapPatch` included; `CodeScanTests` guards this.
- **Stateless.** Two copies always run, so anything one request leaves for the next goes to PostgreSQL, or to Redis if it expires.
- **Errors.** Every error is a problem document (RFC 9457). Give each error the app reacts to its own stable `type`.
- **Input** is validated at the edge with .NET's built-in validation, and FluentValidation for richer rules.
- **Outside calls** go through `Microsoft.Extensions.Http.Resilience`: time limits, retries with jitter, and circuit breakers. Money instructions follow `money.md` instead of blind retries.
- **Limits on how often** somebody may do something go through `RateLimits.TakeAsync(what, most, window)`, which counts in Redis for all copies of the server together. Never show how much is left before somebody has proven who they are: that would tell strangers about others. Work that keeps a processor busy, such as checking a PIN, waits its turn in .NET's own limiter (`one-per-processor` in `AccountsModule`).
- **Caching** goes through `HybridCache`, for data that is read often and changes rarely, such as limits and fee tables. Never balances.
- **Words for people** are in the language the app asks for: read it from `RequestLanguage.Current`. Numbers and dates never follow it.
- **Time** comes from `TimeProvider`. **Settings** are typed options, checked when the server starts.
- **Logs** are written with `[LoggerMessage]` methods (source-generated), whose parameters are named after what they hold.
- **Personal data** stays out of logs, traces and URLs. As a second line of defence, the server's console and the collector mask Syrian mobile numbers, and values whose name says they are personal, such as `phone` or `pin`. Both lists are in `deploy/telemetry/personal-data`.

## Customers and their data

`docs/adr/` has the reasons. `Modules/Accounts` shows all of this in use.

- **Every endpoint needs a signed-in customer** unless it says `AllowAnonymous()`. `CurrentCustomer.Id` is who that is. Never take a customer's id from the request. An endpoint with `AllowAnonymous()` doesn't learn who is signed in.
- **A new table with rows of customers** has a `customer_id` with an index, and in its migration `migrationBuilder.ShowRowsOnlyToTheirCustomer("payments.payments")` beside the grants. `RowLevelSecurityTests` fails without it. A table that holds nothing of customers goes into the list there.
- **Every query on such a module's `DbContext` runs in a transaction**, also one that only reads: `await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);`. It tells PostgreSQL who the customer is, so a query outside one is refused. EF Core's `EnableRetryOnFailure` can't be combined with this: it refuses transactions that the code starts itself.
- **Work for more than one customer** needs a policy of its own, as narrow as `sign_in` on `accounts.customers` or `session_key` on `accounts.sessions`. The same test lists them all.
- **Personal data in a column** has the type `EncryptedText`, and `PersonalDataEncryption` writes and reads it. Each value has a place, its table, column and row, such as `accounts.customers.phone/{id}`. To find rows by such a value, store `KeyedHash.Of("iban-lookup", value)` beside it, with a purpose of its own.
- **What decides who may do something** must not stand only in a plain column, because an administrator of the database can change it. Encrypt it too, for its row, as `SessionStore` does with who is signed in.
- **A new secret** goes into `Keys`, with a throwaway one for development that says `local-only`. Encryption and keyed hashes need no new one: their purpose keeps them apart.
- **A `GET` never changes anything.** Browsers add cookies by themselves, also when another site sends the request. The server refuses every other request from another site, but a `GET` gets through. `AccessTests` tries both for every endpoint.
- **Secrets that people hold** are stored only as hashes: `KeyedHash` for a short one such as a code, SHA-256 for 32 random bytes. Requests at the same moment must get no extra tries: count each one before checking it, in one step, or lock the row until it is counted.
- **Settings only for a developer's computer** are in `appsettings.Development.json`, and the server refuses to start with them anywhere else.

## App

- **Features.** `src/features/<feature>/` holds a feature's screens, components and hooks, and uses other features only through `src/shared/`. Files in `src/routes/` stay thin, and each route's code loads only when somebody opens it.
- **Containers and components.** A container fetches data and handles actions. A presentational component takes typed props and renders them.
- **Server data** lives in TanStack Query, through the generated hooks in `src/shared/api/generated`. A small Zustand store holds real client state, such as theme or a hidden balance.
- **Screens for customers** have their route in `src/routes/_signed-in/`, which sends everybody else to the sign-in. The browser adds the session's cookie by itself, and no script can read it. `src/shared/api/session.ts` knows whether somebody is signed in, and notices when the server ended it.
- **Refusals.** `refusalOf(error)` in `src/shared/api/problem-of.ts` gives the `type` of a problem that the screen expects and explains itself. All other errors go to `ErrorState`.
- **Forms** use React Hook Form with a Zod schema.
- **Zod at every boundary:** API answers (generated already), forms, search params, QR codes and stored settings.
- **Every screen** has a loading, error and success state. `ErrorState` words the error and offers a retry; `useLastError` keeps it on screen while the retry runs. `welcome-screen.tsx` shows the pattern.
- **Error boundaries** catch a screen that breaks: every route has one, and risky parts such as the camera get their own. They show `ErrorState`, and `recordError` sends the error to telemetry without its message, which can hold personal data.
- **Words** come from `src/shared/i18n`, Arabic first, and those of the shared components from `web/packages/ui/src/words`. Every change is made in both languages.
- **Browser rules.** `web/Caddyfile` tells the browser to load everything from our own address, to ignore scripts and styles written into the page, and to refuse what could spy on a person, such as the microphone and the location. A ticket that needs more widens that one rule and tests it in `web/e2e/tests/browser-rules.spec.ts`.

## Look

Every app gets its look from `web/packages/ui` (`@payzo/ui`), and `web/gallery` shows each component there in both languages and themes. "Brand and design" in issue #22 has the reasons.

- **Named values.** Colours, text sizes, corners, shadows and motion are in `src/tokens.css`. In classes, also after `@apply`, lint refuses any other, spaces outside our seven steps, lengths in `px` or `rem`, and the `style` attribute. It can't judge widths and heights in steps (`size-11`) or plain declarations in CSS files: take those from the tokens too.
- **Classes to choose from** go in a list named `VARIANTS` (or `TONES`, for a meaning such as danger), because lint only reads lists with those names.
- **A new colour** fails `tests/contrast.test.ts` until its pairs are listed there. An exception needs its reason beside it.
- **shadcn/ui names.** Components come from shadcn/ui on Base UI and are restyled with our names: `background` is `paper`, `foreground` is `ink`, `primary` is `brand`, `muted-foreground` is `muted`, and `destructive` is `danger`.
- **On a card, sheet or dialog,** the class `panel` sets the ground and makes `bg-control` stand out from it.
- **Both directions.** Use the start and the end (`ms-`, `pe-`, `text-start`), never left and right: lint refuses those. Icons that point somewhere are turned around in `src/styles.css`.
- **Amounts and phone numbers** are written by `Amount`, `PhoneNumber` and `src/lib/format.ts`, and nowhere else. `typedAmount` and `typedFrom` turn typed text into hundredths and back, so nothing divides by 100. People may type Arabic digits: use `toWesternDigits` in the form's schema.
- **When something fails,** show `ErrorState` or `EmptyState`, with `heading="h1"` if the screen has no title of its own.
- **One main action** (`Button`, `variant="primary"`) on a screen. Things people tap are at least 44 px high.
- **Larger text.** Text grows with the person's setting and spaces don't. Only large amounts and tab labels have a limit. A screen still fits at 320 px with text at 200%, which `expectFits` checks.
- **A new component** needs a story, which `pnpm test:gallery` then checks in every look.
- **A new screen** goes into `SCREENS` in `web/e2e/accessibility.ts`. The browser tests then open it in every look, and check that it is accessible, fits, and keeps to the browser rules.
- **Before the first paint,** `src/first-paint.ts` sets the language, direction and theme. It is a small file of its own because the browser refuses scripts written into the page. Keep it small.

## Tests

- **Two places to test:** the running server called over HTTP (`tests/Payzo.Server.Tests`), and the real app in a phone-sized browser (`web/e2e`). Only pure calculations get unit tests. The shared components are tested in the gallery, in the same browser.
- Tests do what a person or a bank could do, and check what they would see. Expected amounts are worked out by hand.
- **Somebody signed in:** in server tests, `new Browser(server.Http)` and `SignUpWithNewNumberAsync()`. In browser tests, take `test` from `web/e2e/customer.ts`, whose `page` belongs to a new customer.
- **Key journeys** go into `web/e2e/tests/journeys.spec.ts`, which also runs in WebKit, the engine of Safari.
- PostgreSQL, Redis and the rest are real and run in containers.
