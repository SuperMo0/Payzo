import { create } from "zustand"
import { recordError } from "@/shared/telemetry/record-error"

/**
 * A newer release of the app. The service worker fetches it in the background, and the app goes on
 * with the old one until the person chooses the new one. It is never changed under their hands.
 */
type Release = {
  /** It is on the phone, or in use in another tab. */
  ready: boolean
  /** The person said "later". The offer comes back when the app opens again. */
  later: boolean
  loading: boolean
}
export const useNewRelease = create<Release>()(() => ({
  ready: false,
  later: false,
  loading: false,
}))

/** How often to look for a new release while the app stays open. */
const CHECK_EVERY_MS = 15 * 60_000
/** How long the new release may take to start before the page is loaded again anyway. */
const START_WITHIN_MS = 3_000

const offer = () => {
  useNewRelease.setState({ ready: true, later: false })
}

let registration: ServiceWorkerRegistration | undefined
let lastCheck = 0

/**
 * Lets the service worker keep the app's files. Call it once, when the first screen is done, because
 * on a slow connection nothing may get in its way.
 */
export async function startServiceWorker() {
  // `pnpm dev` has none, and neither has, for example, the browser inside another app.
  if (import.meta.env.DEV || !("serviceWorker" in navigator)) return
  const { serviceWorker } = navigator
  let wasInUse = serviceWorker.controller !== null
  serviceWorker.addEventListener("controllerchange", () => {
    if (useNewRelease.getState().loading) window.location.reload()
    // Somebody chose the new release in another tab. This one still shows the old release.
    else if (wasInUse) offer()
    wasInUse = true
  })

  try {
    registration = await serviceWorker.register("/sw.js", {
      updateViaCache: "none",
    })
  } catch (error) {
    recordError(error) // the app works without it, but only online
    return
  }
  lastCheck = Date.now()
  if (registration.waiting && wasInUse) offer()
  follow(registration.installing)
  registration.addEventListener("updatefound", () => {
    follow(registration?.installing ?? null)
  })
  document.addEventListener("visibilitychange", () => {
    if (
      document.visibilityState === "visible" &&
      Date.now() - lastCheck > CHECK_EVERY_MS
    )
      void checkForNewRelease()
  })
}

function follow(arriving: ServiceWorker | null) {
  let arrived = false
  arriving?.addEventListener("statechange", () => {
    if (arriving.state === "installed") {
      arrived = true
      // The very first one doesn't replace anything.
      if (navigator.serviceWorker.controller) offer()
    }
    // The browser tries again the next time it looks. A release that never arrives must not go unseen.
    if (arriving.state === "redundant" && !arrived)
      recordError(new Error("The app's files couldn't all be kept"))
  })
}

/** Looks for a newer release now. When there is one, the offer appears once it has arrived. */
export async function checkForNewRelease() {
  lastCheck = Date.now()
  try {
    await registration?.update()
  } catch {
    // No connection. The next check comes by itself.
  }
}

/** Loads the page again, with the new release. Whatever was typed is lost, so ask the person first. */
export function loadNewRelease() {
  if (useNewRelease.getState().loading) return
  useNewRelease.setState({ loading: true })
  const waiting = registration?.waiting
  if (!waiting) {
    window.location.reload()
    return
  }
  waiting.postMessage("start-using")
  setTimeout(() => {
    window.location.reload()
  }, START_WITHIN_MS)
}

export function decideLater() {
  useNewRelease.setState({ later: true })
}
