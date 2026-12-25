import { useQuery } from "@tanstack/react-query"
import { useEffect } from "react"
import { useGetNotifications } from "@/shared/api/generated/notifications"
import { readBrowser } from "./phone"

/** Several parts of a page want the same answer, and one question is enough. It is asked again when somebody comes back. */
export const ASK = { staleTime: 5_000, refetchOnWindowFocus: "always" } as const

/** Whether this phone gets notifications, as the server and the browser say now. Undefined until both have answered. */
export function useThisPhone() {
  const server = useGetNotifications({ query: ASK })
  // People change it in the settings of their phone, and come back.
  const browser = useQuery({
    queryKey: ["notifications-in-browser"],
    queryFn: readBrowser,
    ...ASK,
  })
  const { refetch } = browser
  useEffect(() => {
    // Or in the browser's own menu, above the page. Without this, the page notices when they come back.
    const gone = new AbortController()
    navigator.permissions
      .query({ name: "notifications" })
      .then((status) => {
        const look = () => void refetch()
        status.addEventListener("change", look, { signal: gone.signal })
      })
      .catch(() => undefined) // a browser that has no notifications
    return () => {
      gone.abort()
    }
  }, [refetch])

  return {
    isOn:
      server.data &&
      browser.data &&
      server.data.isOnHere &&
      browser.data.permission === "granted" &&
      browser.data.isSubscribed,
    isBlocked: browser.data?.permission === "denied",
    /** What the browser needs to switch them on. */
    pushKey: server.data?.pushKey,
    askAgain: () => Promise.all([server.refetch(), refetch()]),
  }
}
