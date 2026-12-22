import "./shared/telemetry"
import "./features/install/install"
import "./shared/releases/missing-file"
import "./index.css"
import { useLook } from "@payzo/ui/lib/look"
import { LookProvider } from "@payzo/ui/look-provider"
import { QueryClientProvider } from "@tanstack/react-query"
import { createRouter, RouterProvider } from "@tanstack/react-router"
import { StrictMode } from "react"
import { createRoot } from "react-dom/client"
import { routeTree } from "./routeTree.gen"
import { queryClient } from "./shared/api/query-client"
import { checkConnection } from "./shared/connection/connection"
import { startWords } from "./shared/i18n"
import { NotFoundScreen } from "./shared/not-found-screen"
import { startServiceWorker } from "./shared/releases/releases"
import { ScreenProblem } from "./shared/screen-problem"
import { recordError } from "./shared/telemetry/record-error"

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

// On another screen, people who use a keyboard or a screen reader start from its content.
router.subscribe("onRendered", ({ fromLocation, pathChanged }) => {
  if (fromLocation && pathChanged)
    document.querySelector("main")?.focus({ preventScroll: true })
})

// The server words some of its answers, so ask for them again in a new language.
useLook.subscribe((look, before) => {
  if (look.language !== before.language) void queryClient.resetQueries()
})

void firstScreenIsDone().then(startServiceWorker)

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
  void checkConnection()
