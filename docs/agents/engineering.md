# Engineering practices

## Server

- **Modules.** `Accounts`, `Banks`, `Payments`, `Ledger`, `Shops` and `Admin` live in `src/Payzo.Server/Modules`. A module uses another only through its `Contracts` namespace, and `ModuleBoundaryTests` fails the build otherwise. Each has its own `DbContext`, database schema and migrations, and its SQL never names another module's schema.
- **Vertical slices.** One file per use case, such as `Accounts/SignIn/SignUp.cs`, holds its endpoint, request, validation and handler. Use cases that share something, such as the steps of a sign-in, share a folder. The handler is a lambda, written inside `MapGet`, `MapPost`, `MapPut` or `MapDelete`, because CodeQL's security check skips every other endpoint, `MapPatch` included; `CodeScanTests` guards this.
- **Stateless.** Two copies always run, so anything one request leaves for the next goes to PostgreSQL, or to Redis if it expires.
- **Errors.** Every error is a problem document (RFC 9457). Give each error the app reacts to its own stable `type`.
- **Input** is validated at the edge with .NET's built-in validation, and FluentValidation for richer rules.
- **Outside calls** go through `Microsoft.Extensions.Http.Resilience`: time limits, retries with jitter, and circuit breakers. Repeat only what does the same thing once: `CodeProviders` marks such a request with `SafeToRepeat`. Money instructions follow `money.md` instead of blind retries. The app waits 10 seconds for an answer, so everything behind one request has to fit in there. An error of ours with status 503 needs a `type` of its own, or the app says that it can't reach Payzo.
- **Whoever we call is a pretend server in the tests,** such as `PretendTelegram`. It follows the real one's documentation and refuses what that refuses. No test calls the real one.
- **Who is asking:** `context.InternetAddress()`, never a header. An address is personal data and not a person: many share one.
- **Limits on how often** somebody may do something go through `RateLimits.TakeAsync(what, most, window)`, which counts in Redis for all copies of the server together. `TakeAllAsync` takes from several limits or from none, the longest window first, and a `Quota` can count money instead of times. Ask who could use up somebody else's limit: ADR 0009 shows how codes avoid that. Never show how much is left before somebody has proven who they are: that would tell strangers about others. Work that keeps a processor busy waits its turn in a `ConcurrencyLimiter`, as `PinTurns` does for PINs. Take the turn inside the handler, right before that work: `RequireRateLimiting` gives it out before the request has been read, and somebody who sends slowly then keeps it.
- **Caching** goes through `HybridCache`, for data that is read often and changes rarely, such as limits and fee tables. Never balances.
- **Words for people** are in the language the app asks for: read it from `RequestLanguage.Current`. Numbers and dates never follow it.
- **Time** comes from `TimeProvider`. **Settings** are typed options, checked when the server starts.
- **Changing tables.** While a new version goes out, the old one still works on the same tables. So first expand: add the new column or table, and let the new version write both. Contract, which means removing the old one, waits for a later release, when neither the running version nor the one we would go back to uses it. A migration never renames, removes or tightens something in one go.
- **Logs** are written with `[LoggerMessage]` methods (source-generated), whose parameters are named after what they hold.
- **Personal data** stays out of logs, traces and URLs. As a second line of defence, the server's console and the collector mask Syrian mobile numbers, and values whose name says they are personal, such as `phone` or `pin`. The patterns for that are in `deploy/telemetry/personal-data`. Our own ids stay whole, so somebody can be found in the log by their id.

## Customers and their data

`docs/adr/` has the reasons. `Modules/Accounts` shows all of this in use.

- **Every endpoint needs a signed-in customer** unless it says `AllowAnonymous()`. `CurrentCustomer.Id` is who that is. Never take a customer's id from the request. An endpoint with `AllowAnonymous()` doesn't learn who is signed in.
- **Every such endpoint is locked** once nobody has used the phone for five minutes: it answers `403` with the problem `locked`. You get this for free. Never make an exception (`WorksWhileLocked`) for something that says anything about the person; `AccessTests` lists them all. A request counts as use only if it is `POST /session/activity`, so polling and refreshing keep nothing open. An answer that stays open, such as a live stream, was checked only when it began, so it has to end by itself.
- **A fresh approval** is for what a stranger with somebody's open phone must not be able to do, such as paying, or changing how somebody gets in. `Modules/Accounts/Contracts` has it for every module. The proof, a PIN or a passkey, comes with the request that does the thing. For a payment that looks like this:

  ```csharp
  // The body of the request is a Proof, or has one in it. The intent is the one that the person saw.
  var check = await approvals.CheckAsync(proof, ApprovalSubject.Payment(intent.Id), context, cancellationToken);
  if (!check.IsApproved(out var approval, out var refusal))
  {
      return refusal;
  }

  await payments.SaveAsync(approval, intent, cancellationToken);

  // And the only method that saves a payment begins with:
  approval.MustBeFor(ApprovalSubject.Payment(intent.Id));
  ```

  - **The method that does the thing takes an `Approval`.** So whoever forgets the check has nothing to give it, and the code doesn't build. Never make an `Approval` yourself: `ApprovalTests` fails.
  - **The subject says exactly what.** It goes into the challenge that the phone signs, so an approval for one payment is worth nothing for another. Add a new kind to `ApprovalSubject`, and give it an id if there can be more than one. That a payment didn't change after the person saw it is for its intent to check (`money.md`).
  - **In advance** only for what takes several steps, such as choosing a new PIN. `ApprovalsInAdvance` in Accounts keeps such an approval for five minutes, for one phone, and until the PIN changes. The app gets a secret for it, and sends that back in the header `Payzo-Approval`. Look first whether there is one (`HasAsync`), before the endpoint says or costs anything, and use it up last (`TakeAsync`). Nothing about money ever goes on that list.
    Outside of Accounts, `IApprovalsInAdvance` does the same in one step, as `StartLink` shows: linking a bank account goes on at the bank, so it can't take a proof along.
  - **A new endpoint that takes a proof** needs a line in `Every_endpoint_that_takes_a_proof_refuses_a_wrong_PIN`. Wrong PINs count together with those for signing in and unlocking.
  - With a passkey, #35 checks payments with `fido2-net-lib`, because Identity's passkeys are only for proving who somebody is. That goes behind the same `IApprovals`.
- **A new table with rows of customers** has a `customer_id` with an index, and in its migration `migrationBuilder.ShowRowsOnlyToTheirCustomer("payments.payments")` beside the grants. `RowLevelSecurityTests` fails without it. A table that holds nothing of customers goes into the list there.
- **Every query on such a module's `DbContext` runs in a transaction**, also one that only reads: `await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);`. It tells PostgreSQL who the customer is, so a query outside one is refused. EF Core's `EnableRetryOnFailure` can't be combined with this: it refuses transactions that the code starts itself.
- **Work for more than one customer** needs a policy of its own, as narrow as `sign_in` on `accounts.customers` or `session_key` on `accounts.sessions`. The same test lists them all.
- **Personal data in a column** has the type `EncryptedText`, and `PersonalDataEncryption` writes and reads it. Each value has a place, its table, column and row, such as `accounts.customers.phone/{id}`. To find rows by such a value, store `KeyedHash.Of("iban-lookup", value)` beside it, with a purpose of its own.
- **What decides who may do something** must not stand only in a plain column, because an administrator of the database can change it. Encrypt it too, for its row, as `SessionStore` does with who is signed in, `SessionLock` with when a phone was last used, and `CustomerStore` with passkeys. Put the row's id and its customer's id into the place. A row that can't be read counts for nothing and is logged, and the others go on.
- **A new secret** of our own goes into `Keys`, with a throwaway one for development that says `local-only`. One that somebody gives us, such as Telegram's token, stands with the settings of that connection. Encryption and keyed hashes need no new one: their purpose keeps them apart.
- **A `GET` never changes anything.** Browsers add cookies by themselves, also when another site sends the request. The server refuses every other request from another site, but a `GET` gets through. `AccessTests` tries both for every endpoint.
- **Secrets that people hold** are stored only as hashes: `KeyedHash` for a short one such as a code, SHA-256 for 32 random bytes. Requests at the same moment must get no extra tries: count each one before checking it, in one step, or lock the row until it is counted.
- **Banks.** Everything about a bank goes through `IBankConnection` in `Modules/Banks/Connections`. A connection can stand for several banks, and `Bank.Abilities` says what each can do: offer only that. Payzo's own certificate and keys for banks come only from `IBankingKeys`. A linked account comes from `LinkedAccounts`, which leaves out one that doesn't really belong to the customer. Never read the table yourself.
- **The gateway and the test bank** (`src/BankGateway`, `src/TestBank`) are programs for others, so nothing in them knows Payzo, and nothing in the server knows them. `ModuleBoundaryTests` holds that. The gateway reaches the core system only through `ICoreSystem`, and only for linked accounts. Its README is what a bank gets, so keep it true and on one page.
- **Settings only for a developer's computer** are in `appsettings.Development.json`, and the server refuses to start with them anywhere else.

## App

- **Features.** `src/features/<feature>/` holds a feature's screens, components and hooks, and uses other features only through `src/shared/`. Files in `src/routes/` stay thin, and each route's code loads only when somebody opens it.
- **Containers and components.** A container fetches data and handles actions. A presentational component takes typed props and renders them.
- **Server data** lives in TanStack Query, through the generated hooks in `src/shared/api/generated`. The first part of an address decides the file, so a screen loads only the calls it makes. A small Zustand store holds real client state, such as theme or a hidden balance.
- **Screens for customers** have their route in `src/routes/_signed-in/`, which sends everybody else to the sign-in. The browser adds the session's cookie by itself, and no script can read it. `src/shared/api/session.ts` knows whether somebody is signed in, and notices when the server ended it. The phone remembers that somebody is signed in, and not who, so their screens open at once, also without internet, while the server is asked in the background. Such a screen can show before the server has confirmed anything, so everything personal on it comes from an endpoint that needs the session.
- **The bot check.** `askWithBotCheck` in `features/sign-in/bot-check.ts` solves the sum that the server wants before it sends a code. Another action that needs one gets a purpose of its own in `BotCheck`.
- **The lock screen** takes the place of every screen in `src/routes/_signed-in/` after five minutes without use, or as soon as the server refuses a request because of it (`src/shared/lock.ts`, `session.ts`). Half a minute before, `LockNotice` says so, for people who read or listen without touching anything. The screen is removed, with its state, and so are all answers of the server. Only the address stays. So a screen whose work must survive this keeps it on the server, such as a payment intent, and never on the phone.
- **Asking for a proof:** `ProofPad` in `src/shared/proof/` shows Face ID, if it is on, and the PIN, and hands the `Proof` to the request that needs it. `ApprovalPad` is the same for what is approved in advance, and gives back the secret for `withApproval`. Keep that in the component's memory, and nowhere else.
- **Refusals.** `refusalOf(error)` in `src/shared/api/problem-of.ts` gives the `type` of a problem that the screen expects and explains itself. `useErrorWords` in `src/shared/error-words.ts` has the words for those that several screens can get. All other errors go to `ErrorState`.
- **Forms** use `Form` and `Field` from `@payzo/ui`, which are Base UI's, with a Zod schema. A field's own mistake goes into `errors`. A lost connection or a limit is no fault of the field, and stands beside it. React Hook Form comes back with the first form that needs it, such as one with fields that depend on each other. For a single field it was 13 kB of the first download.
- **Zod at every boundary:** API answers (generated already), forms, search params and QR codes. Only `lib/preferences.ts` checks its two settings by hand, because it runs before the first paint. Import it from `zod/mini`: the whole of `zod` adds 63 kB to the first download.
- **Downloads** have limits in `web/apps/payzo/.size-limit.json`: one for the first screen of a visitor, one for that of a customer, and one for everything the phone keeps. `pnpm size` checks them after `pnpm build`. The last one grew from 260 to 280 kB with the lock screen, the codes and the bank accounts, after everything of no use offline was left out: nobody waits for these files, because they load after the first screen. The limits for the first screens stay as they are. A new file of a first screen has to be named there; `first-visit.spec.ts` measures real visits against the same limits. Load what only some people need after they ask for it, as `features/install` does with its guide.
- **Without internet.** Workbox keeps the app's own files on the phone: `vite/pwa.ts` says which, and `src/service-worker/sw.ts` how they are used. What is of no use without a connection isn't kept, such as the steps of the sign-in: name such a file there and in `.size-limit.json`. `useOffline` says whether there is a connection. Behind it is TanStack Query's `onlineManager`, with a check of our own, because `navigator.onLine` can be wrong, and slow isn't offline.
- **Nothing is sent later.** What somebody taps without internet fails at once (`networkMode: "always"` in `query-client.ts`), because a payment that sends itself on reconnecting is one nobody asked for. Never give a mutation another `networkMode` or a `retry`.
- **Nothing personal stays on the phone,** because somebody else may use it next: no answer of the API and nothing a person typed goes into `localStorage`, `sessionStorage`, `indexedDB`, `caches` or a cookie. Lint refuses them, `persist` of Zustand and the storage hooks of `@mantine/hooks` outside the four files that keep the app's own files, its choices, and whether somebody is signed in, with when they last used the app and whether Face ID is on.
- **New releases** come with the next opening or reload: the service worker asks the server for the page first, and opens the kept one after two seconds or an error. That costs one more trip to the server at every start, but a reload always gets a phone off a broken release, also one without room for the new files. While the app stays open, nothing changes until the person takes the offer (`src/shared/releases`). Workbox would throw away the files of the release before, so `sw.ts` keeps them while a tab still shows it. Files that didn't change are copied from there, and a release that doesn't arrive whole leaves nothing behind. When the server can say that a version is too old, call `checkForNewRelease()`: the offer comes back, also after "Later", once the new files have arrived.
- **A broken release** is repaired by publishing another one: the repaired app, or the last good one again. Everybody gets it with their next opening or reload. Never move or rename `/sw.js`: phones look for the next release there.
- **`UpdateOffer`** is only on screens that put it there, because taking it loses whatever was typed. Put it only where nobody types or pays, and last, so that it never moves or covers what somebody is about to tap.
- **Every screen** has a loading, error and success state. `ErrorState` words the error and offers a retry; `useLastError` keeps it on screen while the retry runs. `welcome-screen.tsx` shows the pattern.
- **Error boundaries** catch a screen that breaks: every route has one, and risky parts such as the camera get their own. They show `ErrorState`, and `recordError` sends the error to telemetry without its message, which can hold personal data.
- **An address with something secret in it,** such as the code with which a bank sends somebody back, is emptied before the router starts: see `features/banks/answer.ts`. Telemetry leaves out a page load whose address has a question mark.
- **Telemetry starts after the first screen,** because it is 21 kB that nobody waiting for a screen has any use for. An error brings it at once and keeps its own time. The few requests before it have only the server's trace, and every later one is a single trace from the app to the database.
- **Words** come from `src/shared/i18n`, Arabic first, and those of the shared components from `web/packages/ui/src/words`. Every change is made in both languages. The Arabic words of screens that few people open can come with those screens, as in `features/banks/words.ts`, so that nobody waits for them on the first one. If such a screen also works offline, give the file another name than `words`, as `features/me/me-words.ts` has: `vite/pwa.ts` leaves `words-*` out.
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
- **The server tests run as in production,** with keys made for each run. `StartForDeveloper()` starts a server as on a developer's computer, with the inbox for codes.
- **Somebody with a bank account:** in server tests, `browser.LinkAsync(server.Bank)`, and `Linking.cs` has each step on its own. In browser tests, `linkOnScreen(page)`. To change something in a bank's books, write to the database `test_bank_core`.
- **Somebody signed in:** in server tests, `new Browser(server.Http)` and `SignUpWithNewNumberAsync()`. In browser tests, take `test` from `web/e2e/customer.ts`, whose `page` belongs to a new customer. The `test` of `release-server.ts` has such a `page` too.
- **A locked phone:** in server tests, move the clock of the copy by five minutes. In browser tests, `waitUntilLocked` moves the app's clock and `lockOnServer` locks the phone on the server, whose clock nobody can move from there.
- **Face ID:** in server tests, `PasskeyMaker` signs like a phone, or wrongly if you tell it to. In browser tests, `addFaceId` in `web/e2e/passkeys.ts` gives Chrome one. Safari's engine has none, so its tests use the PIN.
- **Key journeys** go into `web/e2e/tests/journeys.spec.ts`, which also runs in WebKit, the engine of Safari.
- `web/e2e/release-server.ts` plays a lost connection, a slow one and a new release. Playwright can't hold back a file that the service worker has kept, so a test that does so sets `serviceWorkers: "block"`.
- When something happens after a while, move the time with `page.clock` instead of racing it: a busy computer loses the race.
- PostgreSQL, Redis and the rest are real and run in containers.
