import { useQuery } from "@tanstack/react-query"
import { useGetNotifications } from "@/shared/api/generated/notifications"
import { queryClient } from "@/shared/api/query-client"
import { recordError } from "@/shared/telemetry/record-error"
import { readBrowser } from "./phone"
import { whatItCan } from "./what-it-can"

/** Several parts of a page want the same answer, and one question is enough. It is asked again when somebody comes back. */
export const ASK = { staleTime: 5_000, refetchOnWindowFocus: "always" } as const

const IN_BROWSER = ["notifications-in-browser"]

// People also change it in the browser's own menu, above the page. Without this, the page would notice when they come back.
// The browser inside another app on Android has no notifications, and can't be asked about permissions either.
if (whatItCan() !== "install-first")
  navigator.permissions
    .query({ name: "notifications" })
    .then((status) => {
      status.addEventListener("change", () => {
        void queryClient.invalidateQueries({ queryKey: IN_BROWSER })
      })
    })
    .catch(recordError)

/** Whether this phone gets notifications, as the server and the browser say now. Undefined until both have answered. */
export function useThisPhone() {
  const server = useGetNotifications({ query: ASK })
  // People change it in the settings of their phone, and come back.
  const browser = useQuery({
    queryKey: IN_BROWSER,
    queryFn: readBrowser,
    ...ASK,
  })
  return {
    isOn:
      server.data &&
      browser.data &&
      server.data.isOnHere &&
      browser.data.permission === "granted" &&
      browser.data.isSubscribed,
    isBlocked: browser.data?.permission === "denied",
    /** The browser asks the person when they switch them on. */
    isUnasked: browser.data?.permission === "default",
    /** What the browser needs to switch them on. */
    pushKey: server.data?.pushKey,
    askAgain: () => Promise.all([server.refetch(), browser.refetch()]),
  }
}
