import { onlineManager, QueryClient } from "@tanstack/react-query"
import { useSyncExternalStore } from "react"

/*
 * Whether the app can reach Payzo's address at all. TanStack Query's `onlineManager` remembers it, and
 * asks for whatever is missing on screen again once the connection is back. By itself it believes the
 * phone, which also says "online" on Wi-Fi that leads nowhere. So whenever something points to a lost
 * connection, the app asks for the smallest answer there is. Any answer means online, and a slow one
 * isn't "offline".
 */

const TIMEOUT_MS = 5_000

const isOffline = () => !onlineManager.isOnline()
const onChange = (changed: () => void) => onlineManager.subscribe(changed)
export const useOffline = () => useSyncExternalStore(onChange, isOffline)

/** Asks once, and says whether the app is online. */
export async function askForConnection() {
  try {
    await fetch("/", {
      method: "HEAD", // the service worker leaves this to the network
      cache: "no-store",
      signal: AbortSignal.timeout(TIMEOUT_MS),
    })
    onlineManager.setOnline(true)
  } catch (error) {
    const slow = error instanceof DOMException && error.name === "TimeoutError"
    if (!slow || !navigator.onLine) onlineManager.setOnline(false)
  }
  return onlineManager.isOnline()
}

const untilOnline = new QueryClient()
untilOnline.mount() // then it notices when somebody looks at the app again
onlineManager.subscribe((online) => {
  // Otherwise the next lost connection would wait for the end of this one's last pause.
  if (online) void untilOnline.cancelQueries()
})

/**
 * Finds out whether the phone is offline. While it is, the app goes on asking by itself: less and less
 * often, and not while nobody looks at it.
 */
export function checkConnection() {
  untilOnline
    .query({
      queryKey: ["connection"],
      queryFn: async () => {
        if (!(await askForConnection())) throw new Error("No connection")
        return true
      },
      networkMode: "always",
      retry: true,
    })
    .catch(() => undefined) // cancelled: see above
}

const ask = () => void askForConnection()
onlineManager.setEventListener(() => {
  window.addEventListener("online", ask)
  window.addEventListener("offline", checkConnection)
  return () => {
    window.removeEventListener("online", ask)
    window.removeEventListener("offline", checkConnection)
  }
})
