import "./shared/telemetry"
import "./shared/i18n"
import "./index.css"
import { DirectionProvider } from "@base-ui/react/direction-provider"
import { QueryClientProvider } from "@tanstack/react-query"
import { createRouter, RouterProvider } from "@tanstack/react-router"
import { StrictMode } from "react"
import { createRoot } from "react-dom/client"
import { routeTree } from "./routeTree.gen"
import { queryClient } from "./shared/api/query-client"
import { recordError } from "./shared/telemetry/record-error"
import { ErrorState } from "./shared/ui/error-state"

const reload = () => {
  window.location.reload()
}

const router = createRouter({
  routeTree,
  context: { queryClient },
  // A screen that broke, or whose code didn't arrive. Loading the page again also fetches the code.
  defaultErrorComponent: ({ error }) => (
    <ErrorState error={error} onRetry={reload} />
  ),
})

declare module "@tanstack/react-router" {
  interface Register {
    router: typeof router
  }
}

createRoot(document.getElementById("root")!, {
  onCaughtError: (error) => {
    recordError(error)
  },
  onUncaughtError: (error) => {
    recordError(error)
  },
}).render(
  <StrictMode>
    <DirectionProvider direction="rtl">
      <QueryClientProvider client={queryClient}>
        <RouterProvider router={router} />
      </QueryClientProvider>
    </DirectionProvider>
  </StrictMode>,
)
