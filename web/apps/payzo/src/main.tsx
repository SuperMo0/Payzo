import "./features/banks/answer"
import "./features/install/install"
import "./index.css"
import { useLook } from "@payzo/ui/lib/look"
import { LookProvider } from "@payzo/ui/look-provider"
import { onlineManager, QueryClientProvider } from "@tanstack/react-query"
import { createRouter, RouterProvider } from "@tanstack/react-router"
import { StrictMode } from "react"
import { createRoot } from "react-dom/client"
import { routeTree } from "./routeTree.gen"
import { queryClient } from "./shared/api/query-client"
import {
  checkSession,
  isSignedInHere,
  onSessionChange,
  useLock,
  whoIsSignedIn,
} from "./shared/api/session"
import { checkConnection } from "./shared/connection/connection"
import { startWords } from "./shared/i18n"
import { watchUse } from "./shared/lock"
import { contentComes, untilSettled } from "./shared/movement"
import { NotFoundScreen } from "./shared/not-found-screen"
import { isMissingFile } from "./shared/releases/missing-file"
import "./shared/releases/new-release" // from the start and on every screen, because an open page keeps its files by it
import { ScreenProblem } from "./shared/screen-problem"
import { keepTaps } from "./shared/taps"
import { recordError, startTelemetry } from "./shared/telemetry/record-error"

const router = createRouter({
  routeTree,
  context: { queryClient },
  // Fetches a screen's code as soon as a finger touches its link.
  defaultPreload: "intent",
  scrollRestoration: true,
  defaultErrorComponent: ScreenProblem,
  defaultNotFoundComponent: NotFoundScreen,
})

declare module "@tanstack/react-router" {
  interface Register {
    router: typeof router
  }
}

// On another screen, people who use a keyboard or a screen reader start from its content, or from the
// one thing there that they type into.
router.subscribe("onRendered", ({ fromLocation, pathChanged }) => {
  if (!fromLocation || !pathChanged) return
  const main = document.querySelector("main")
  if (main) contentComes(main)
  const field = main?.querySelector<HTMLElement>("[data-autofocus]")
  const moving = untilSettled()
  const start = moving ? main : (field ?? main)
  start?.focus({ preventScroll: true })
  // The phone's keyboard would come up over a large movement, and it is in the way of whoever wants something else.
  void moving?.then((tapped) => {
    if (document.activeElement === main && !tapped?.closest("a, button"))
      field?.focus({ preventScroll: true })
  })
})

// What was fetched for one person is never shown to another. The router then finds the right screen.
onSessionChange(() => {
  queryClient.clear()
  void router.invalidate()
})
void checkSession()
// Before `watchUse`, because a touch that comes too late puts the lock screen up at once.
keepTaps((href) => void router.navigate({ href }))
watchUse()

// Whoever isn't signed in sees the first screen next. Its code comes while the server is asked for the rest.
void whoIsSignedIn()
  .then((who) => {
    if (who !== "nobody") return
    return Promise.all(
      (["/_visitor", "/_visitor/welcome"] as const).map(async (id) =>
        router.loadRouteChunk(router.routesById[id]),
      ),
    )
  })
  .catch(() => undefined) // the screen asks again, and shows the error

// The server words some of its answers, so ask for them again in a new language.
useLook.subscribe((look, before) => {
  if (look.language !== before.language) void queryClient.resetQueries()
})

let isFirstScreenDone = false
void firstScreenIsDone().then(() => {
  isFirstScreenDone = true
  void startTelemetry()
  followReleases()
  useLock.subscribe(goInStep) // somebody has signed in, or unlocked
  goInStep()
})
onlineManager.subscribe((online) => {
  if (!online) return
  // In case they couldn't arrive.
  void startTelemetry()
  if (isFirstScreenDone) followReleases()
})

void startWords().then(() => {
  createRoot(document.getElementById("root")!, {
    onCaughtError: (error) => {
      recordError(error)
    },
    onUncaughtError: (error) => {
      recordError(error)
    },
  }).render(
    <StrictMode>
      <LookProvider>
        <QueryClientProvider client={queryClient}>
          <RouterProvider router={router} />
        </QueryClientProvider>
      </LookProvider>
    </StrictMode>,
  )
})

/** Notifications, and money that arrives, for whoever is signed in. */
function goInStep() {
  if (!isSignedInHere() || useLock.getState().locked) return
  void import("./features/notifications/in-step")
    .then((step) => {
      step.goInStep(router)
    })
    .catch(recordUnlessMissing)
}

/** Keeps the app on the phone, and looks for newer releases of it. */
function followReleases() {
  void import("./shared/releases/releases")
    .then(({ startServiceWorker }) => {
      startServiceWorker()
    })
    .catch(recordUnlessMissing)
}

/** Without a connection, what comes after the first screen can wait for the next time. */
function recordUnlessMissing(error: unknown) {
  if (!isMissingFile(error)) recordError(error)
}

/** The first screen has been drawn, with its data and its fonts, or with an error. */
async function firstScreenIsDone() {
  await new Promise<void>((drawn) => {
    const stop = router.subscribe("onRendered", () => {
      stop()
      drawn()
    })
  })
  await new Promise<void>((done) => {
    const check = () => {
      if (queryClient.isFetching() > 0) return
      stop()
      done()
    }
    const stop = queryClient.getQueryCache().subscribe(check)
    check()
  })
  await document.fonts.ready
}

// The page can come from this phone, so nothing has shown yet that there is a connection.
if ("serviceWorker" in navigator && navigator.serviceWorker.controller)
  checkConnection()
