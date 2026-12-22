import { QueryClient } from "@tanstack/react-query"
import { UnreachableError } from "./send"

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
    // For the same reason. What a person does is never tried again by itself.
    mutations: { networkMode: "always" },
  },
})
