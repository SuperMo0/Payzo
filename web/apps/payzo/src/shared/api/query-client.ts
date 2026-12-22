import { QueryClient } from "@tanstack/react-query"

export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      // Ask even when the phone says it's offline: the person then gets an error with a retry
      // button. The default waits in silence until the phone is back online.
      networkMode: "always",
      refetchOnReconnect: true,
      retry: (failures, error) => failures < 1 && error.name !== "TimeoutError",
    },
  },
})
