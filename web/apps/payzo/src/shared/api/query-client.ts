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
    // What somebody taps without a connection fails at once, and they decide what to do next. The
    // default keeps it and sends it later by itself. For a payment, that would be another one.
    // It also keeps what was sent for five minutes, and that can be a PIN.
    mutations: { networkMode: "always", gcTime: 0 },
  },
})
