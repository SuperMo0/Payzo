import { registerSW } from "virtual:pwa-register"
import { recordError } from "@/shared/telemetry/record-error"
import { useNewRelease } from "./new-release"

/* Keeps the app on the phone, and looks for newer releases of it. Nothing of this is needed for a screen, so it comes after the first one. */

/** How often to look for a new release while the app stays open. */
const CHECK_EVERY_MS = 15 * 60_000

let isStarted = false
let registration: ServiceWorkerRegistration | undefined
let lastCheck = 0

/**
 * Lets the service worker keep the app's files. Call it when the first screen is done, because on a slow connection nothing may get in
 * its way. Calling it again does no harm.
 */
export function startServiceWorker() {
  if (isStarted) return
  isStarted = true
  registerSW({
    onRegisteredSW: (_, found) => {
      if (found) follow(found)
    },
    // The app works without it, but only online.
    onRegisterError: recordError,
    // Otherwise the page would load again by itself as soon as a new release arrives.
    onNeedReload: () => undefined,
  })
}

function follow(found: ServiceWorkerRegistration) {
  registration = found
  lastCheck = Date.now()
  recordFailure(found)
  found.addEventListener("updatefound", () => {
    recordFailure(found)
  })
  document.addEventListener("visibilitychange", () => {
    if (
      document.visibilityState === "visible" &&
      Date.now() - lastCheck > CHECK_EVERY_MS
    )
      void checkForNewRelease()
  })
}

/** The browser tries again the next time it looks. A release that never arrives must not go unseen. */
function recordFailure({ installing }: ServiceWorkerRegistration) {
  if (!installing) return
  // Not a listener, because the very first one is found twice.
  installing.onstatechange = () => {
    installing.onstatechange = null
    if (installing.state === "redundant")
      recordError(new Error("The app's files couldn't all be kept"))
  }
}

/** Looks for a newer release now. When there is one, the offer appears once it has arrived. */
async function checkForNewRelease() {
  lastCheck = Date.now()
  useNewRelease.setState({ later: false })
  try {
    await registration?.update()
  } catch {
    // No connection. The next check comes by itself.
  }
}
