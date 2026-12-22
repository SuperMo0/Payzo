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

/** The question that is still open. */
let asking: Promise<boolean> | undefined
const untilOnline = new QueryClient()
untilOnline.mount() // then it notices when somebody looks at the app again
onlineManager.subscribe((online) => {
  // Whatever took the app offline, such as an old question that failed late, somebody goes on asking.
  if (!online) checkConnection()
  else if (navigator.onLine) void untilOnline.cancelQueries() // nothing left to ask
})

/**
 * Finds out whether the phone is offline. While it is, or says so, the app goes on asking by itself:
 * less and less often, and not while nobody looks at it.
 */
export function checkConnection() {
  // The app can be online and still ask, because the phone says otherwise. Then a new sign of trouble
  // doesn't wait for the end of the last pause.
  if (onlineManager.isOnline()) void untilOnline.cancelQueries()
  untilOnline
    .query({
      queryKey: ["connection"],
      queryFn: async () => {
        // Requests that fail together share one question.
        asking ??= askForConnection().finally(() => {
          asking = undefined
        })
        const online = await asking
        // One answer doesn't prove the phone wrong: it can slip through while the connection breaks.
        if (!online || !navigator.onLine) throw new Error("No connection")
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
