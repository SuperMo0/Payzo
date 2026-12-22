import { onlineManager, QueryClient } from "@tanstack/react-query"
import { useConnection } from "@/shared/connection/connection"
import { UnreachableError } from "./request"

// When the connection is back, whatever is missing on screen is asked for again.
onlineManager.setEventListener((setOnline) =>
  useConnection.subscribe(({ offline }) => {
    setOnline(!offline)
  }),
)

export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      // Ask even when the phone says it's offline: the person then gets an error with a retry
      // button. The default waits in silence until the phone is back online.
      networkMode: "always",
      refetchOnReconnect: true,
      // One more try, unless the person has already waited for the time limit.
      retry: (failures, error) =>
        failures < 1 && !(error instanceof UnreachableError && error.timedOut),
    },
  },
})
