import { create } from "zustand"

/**
 * Whether the app can reach Payzo's address at all. The phone's own word for it isn't enough: it says
 * "online" on Wi-Fi that leads nowhere. So whenever something points to a lost connection, the app
 * asks for the smallest answer there is. Any answer means online, and a slow one isn't "offline".
 */
export const useConnection = create<{ offline: boolean }>()(() => ({
  offline: false,
}))

const TIMEOUT_MS = 5_000
const FIRST_WAIT_MS = 2_000
const LONGEST_WAIT_MS = 30_000

let checking: Promise<void> | undefined
let wait = FIRST_WAIT_MS
let nextCheck: ReturnType<typeof setTimeout> | undefined

/** Call this when an answer arrived. */
export function sawAnswer() {
  clearTimeout(nextCheck)
  wait = FIRST_WAIT_MS
  if (useConnection.getState().offline)
    useConnection.setState({ offline: false })
}

/** Finds out whether the phone is offline. While it is, the app goes on asking by itself. */
export function checkConnection() {
  checking ??= ask().finally(() => {
    checking = undefined
  })
  return checking
}

async function ask() {
  try {
    await fetch("/", {
      method: "HEAD", // the service worker leaves this to the network
      cache: "no-store",
      signal: AbortSignal.timeout(TIMEOUT_MS),
    })
    sawAnswer()
    return
  } catch (error) {
    const slow = error instanceof DOMException && error.name === "TimeoutError"
    if (!slow || !navigator.onLine) useConnection.setState({ offline: true })
  }
  if (!useConnection.getState().offline) return
  clearTimeout(nextCheck)
  nextCheck = setTimeout(() => {
    if (document.visibilityState === "visible") void checkConnection()
  }, wait)
  wait = Math.min(wait * 2, LONGEST_WAIT_MS)
}

window.addEventListener("offline", () => void checkConnection())
window.addEventListener("online", () => void checkConnection())
document.addEventListener("visibilitychange", () => {
  if (
    document.visibilityState === "visible" &&
    useConnection.getState().offline
  )
    void checkConnection()
})
