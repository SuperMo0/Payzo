# Engineering practices

## Server

- **Modules.** `Accounts`, `Banks`, `Payments`, `Ledger`, `Shops` and `Admin` live in `src/Payzo.Server/Modules`. A module uses another only through its `Contracts` namespace, and `ModuleBoundaryTests` fails the build otherwise. Each has its own `DbContext`, database schema and migrations, and its SQL never names another module's schema.
- **Vertical slices.** One folder per use case, such as `Payments/SendMoney/`, holds its endpoint, request, validation and handler. The handler is a lambda, written inside `MapGet`, `MapPost`, `MapPut` or `MapDelete`, because CodeQL's security check skips every other endpoint, `MapPatch` included; `CodeScanTests` guards this.
- **Stateless.** Two copies always run, so anything one request leaves for the next goes to PostgreSQL, or to Redis if it expires.
- **Errors.** Every error is a problem document (RFC 9457). Give each error the app reacts to its own stable `type`.
- **Input** is validated at the edge with .NET's built-in validation, and FluentValidation for richer rules.
- **Outside calls** go through `Microsoft.Extensions.Http.Resilience`: time limits, retries with jitter, and circuit breakers. Money instructions follow `money.md` instead of blind retries.
- **Caching** goes through `HybridCache`, for data that is read often and changes rarely, such as limits and fee tables. Never balances.
- **Words for people** are in the language the app asks for: read it from `RequestLanguage.Current`. Numbers and dates never follow it.
- **Time** comes from `TimeProvider`. **Settings** are typed options, checked when the server starts.
- **Changing tables.** While a new version goes out, the old one still works on the same tables. So first expand: add the new column or table, and let the new version write both. Contract, which means removing the old one, waits for a later release, when neither the running version nor the one we would go back to uses it. A migration never renames, removes or tightens something in one go.
- **Logs** are written with `[LoggerMessage]` methods (source-generated), whose parameters are named after what they hold.
- **Personal data** stays out of logs, traces and URLs. As a second line of defence, the server's console and the collector mask Syrian mobile numbers, and values whose name says they are personal, such as `phone` or `pin`. Both lists are in `deploy/telemetry/personal-data`.

## App

- **Features.** `src/features/<feature>/` holds a feature's screens, components and hooks, and uses other features only through `src/shared/`. Files in `src/routes/` stay thin, and each route's code loads only when somebody opens it.
- **Containers and components.** A container fetches data and handles actions. A presentational component takes typed props and renders them.
- **Server data** lives in TanStack Query, through the generated hooks in `src/shared/api/generated`. A small Zustand store holds real client state, such as theme or a hidden balance.
- **Forms** use React Hook Form with a Zod schema.
- **Zod at every boundary:** API answers (generated already), forms, search params, QR codes and stored settings. Import it from `zod/mini`: the whole of `zod` adds 63 kB to the first download.
- **Downloads** have limits in `web/apps/payzo/.size-limit.json`: one for the first screen, and one for everything the phone keeps. `pnpm size` checks them after `pnpm build`. A new file of the first screen has to be named there; `first-visit.spec.ts` measures a real visit against the same limits. Load what only some people need after they ask for it, as `features/install` does with its guide.
- **Without internet.** Workbox keeps the app's own files on the phone: `vite/pwa.ts` says which, and `src/service-worker/sw.ts` how they are used. `useOffline` says whether there is a connection. Behind it is TanStack Query's `onlineManager`, with a check of our own, because `navigator.onLine` can be wrong, and slow isn't offline.
- **Nothing is sent later.** What somebody taps without internet fails at once (`networkMode: "always"` in `query-client.ts`), because a payment that sends itself on reconnecting is one nobody asked for. Never give a mutation another `networkMode` or a `retry`.
- **Nothing personal stays on the phone,** because somebody else may use it next: no answer of the API and nothing a person typed goes into `localStorage`, `sessionStorage`, `indexedDB`, `caches` or a cookie. Lint refuses them, `persist` of Zustand and the storage hooks of `@mantine/hooks` outside the three files that keep the app's own files and choices.
- **New releases** come with the next opening or reload: the service worker asks the server for the page first, and opens the kept one after two seconds or an error. That costs one more trip to the server at every start, but a reload always gets a phone off a broken release, also one without room for the new files. While the app stays open, nothing changes until the person takes the offer (`src/shared/releases`). Workbox would throw away the files of the release before, so `sw.ts` keeps them while a tab still shows it. Files that didn't change are copied from there, and a release that doesn't arrive whole leaves nothing behind. When the server can say that a version is too old, call `checkForNewRelease()`: the offer comes back, also after "Later", once the new files have arrived.
- **A broken release** is repaired by publishing another one: the repaired app, or the last good one again. Everybody gets it with their next opening or reload. Never move or rename `/sw.js`: phones look for the next release there.
- **`UpdateOffer`** is only on screens that put it there, because taking it loses whatever was typed. Put it only where nobody types or pays, and last, so that it never moves or covers what somebody is about to tap.
- **Every screen** has a loading, error and success state. `ErrorState` words the error and offers a retry; `useLastError` keeps it on screen while the retry runs. `welcome-screen.tsx` shows the pattern.
- **Error boundaries** catch a screen that breaks: every route has one, and risky parts such as the camera get their own. They show `ErrorState`, and `recordError` sends the error to telemetry without its message, which can hold personal data.
- **Words** come from `src/shared/i18n`, Arabic first, and those of the shared components from `web/packages/ui/src/words`. Every change is made in both languages.
- **Browser rules.** `web/Caddyfile` tells the browser to load everything from our own address, to ignore scripts and styles written into the page, and to refuse what could spy on a person, such as the microphone and the location. A ticket that needs more widens that one rule and tests it in `web/e2e/tests/browser-rules.spec.ts`.

## Look

Every app gets its look from `web/packages/ui` (`@payzo/ui`), and `web/gallery` shows each component there in both languages and themes. "Brand and design" in `docs/spec.md` has the reasons.

- **The logo** is drawn in `src/logo/drawing.ts`, and `pnpm brand` makes every icon and picture from it. `docs/brand` shows how to use it. On a screen, use `Wordmark`.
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
- **The ledger gets random tests too,** with FsCheck. It makes up hundreds of payments, refunds, returns and repeated bank messages, and after each step the test checks what must always hold: every entry adds up to zero, no step exists twice, an ending never changes, and the same messages in another order give the same ending (ADR 0005). When it finds a mistake, keep that case as an ordinary test.
- Tests do what a person or a bank could do, and check what they would see. Expected amounts are worked out by hand.
- `web/e2e/release-server.ts` plays a lost connection, a slow one and a new release. Playwright can't hold back a file that the service worker has kept, so a test that does so sets `serviceWorkers: "block"`.
- When something happens after a while, move the time with `page.clock` instead of racing it: a busy computer loses the race.
- PostgreSQL, Redis and the rest are real and run in containers.
