import "./shared/telemetry"
import "./index.css"
import { ErrorState } from "@payzo/ui/error-state"
import { useLook } from "@payzo/ui/lib/look"
import { LookProvider } from "@payzo/ui/look-provider"
import { QueryClientProvider } from "@tanstack/react-query"
import { createRouter, RouterProvider } from "@tanstack/react-router"
import { StrictMode } from "react"
import { createRoot } from "react-dom/client"
import { routeTree } from "./routeTree.gen"
import { problemOf } from "./shared/api/problem-of"
import { queryClient } from "./shared/api/query-client"
import { onSessionChange } from "./shared/api/session"
import { startWords } from "./shared/i18n"
import { NotFoundScreen } from "./shared/not-found-screen"
import { recordError } from "./shared/telemetry/record-error"

const reload = () => {
  window.location.reload()
}

const router = createRouter({
  routeTree,
  context: { queryClient },
  // Fetches a screen's code as soon as a finger touches its link.
  defaultPreload: "intent",
  scrollRestoration: true,
  // A screen that broke, or whose code didn't arrive. Loading the page again also fetches the code.
  defaultErrorComponent: ({ error }) => (
    <ErrorState heading="h1" problem={problemOf(error)} onRetry={reload} />
  ),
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
  const start = main?.querySelector<HTMLElement>("[data-autofocus]") ?? main
  start?.focus({ preventScroll: true })
})

// What was fetched for one person is never shown to another. The router then finds the right screen.
onSessionChange(() => {
  queryClient.clear()
  void router.invalidate()
})

// The server words some of its answers, so ask for them again in a new language.
useLook.subscribe((look, before) => {
  if (look.language !== before.language) void queryClient.resetQueries()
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
