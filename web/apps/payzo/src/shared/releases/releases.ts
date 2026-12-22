import { registerSW } from "virtual:pwa-register"
import { create } from "zustand"
import { recordError } from "@/shared/telemetry/record-error"

/*
 * Opening the app or loading it again always brings the newest release: see src/service-worker. This
 * is for an app that stays open. A newer release arrives in the background, and the app goes on with
 * its own until the person chooses the new one. It is never changed under their hands.
 */
type NewRelease = {
  /** It is on the phone. */
  ready: boolean
  /** The person said "later", which lasts until the app looks for a new release again. */
  later: boolean
  loading: boolean
}
export const useNewRelease = create<NewRelease>()(() => ({
  ready: false,
  later: false,
  loading: false,
}))

/** How often to look for a new release while the app stays open. */
const CHECK_EVERY_MS = 15 * 60_000

let registration: ServiceWorkerRegistration | undefined
let lastCheck = 0

/** The script that the page starts with. It names all other files, so every release has its own. */
const MAIN_FILE = document.querySelector<HTMLScriptElement>(
  "script[type=module]",
)!.src

if ("serviceWorker" in navigator) {
  // A release has arrived. It can be the one of this page, which came straight from the server.
  navigator.serviceWorker.addEventListener("controllerchange", () => {
    void compareReleases()
  })
  // While this page is open, the service worker leaves the files of its release on the phone. A page
  // whose code hasn't started yet has no lock. If a new release takes over in that moment, the files
  // can go, and loading the page again repairs it.
  void navigator.locks.request(
    MAIN_FILE,
    { mode: "shared" },
    () => new Promise(() => undefined),
  )
}

async function compareReleases() {
  const { messageSW } = await import("workbox-window")
  const isOurs = (await messageSW(navigator.serviceWorker.controller!, {
    type: "IS_YOURS",
    file: MAIN_FILE,
  })) as boolean
  useNewRelease.setState({ ready: !isOurs, later: false })
}

/**
 * Lets the service worker keep the app's files. Call it once, when the first screen is done, because
 * on a slow connection nothing may get in its way.
 */
export function startServiceWorker() {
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
export async function checkForNewRelease() {
  lastCheck = Date.now()
  useNewRelease.setState({ later: false })
  try {
    await registration?.update()
  } catch {
    // No connection. The next check comes by itself.
  }
}

/** Loads the page again, with the new release. Whatever was typed is lost, so ask the person first. */
export function loadNewRelease() {
  useNewRelease.setState({ loading: true })
  window.location.reload()
}

export function decideLater() {
  useNewRelease.setState({ later: true })
}
