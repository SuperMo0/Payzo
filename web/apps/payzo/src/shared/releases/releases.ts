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

/** The release this page belongs to. vite/service-worker.ts writes it there. */
const RELEASE =
  document.querySelector<HTMLMetaElement>("meta[name=release]")?.content

// `pnpm dev` has no service worker, and neither has, for example, the browser inside another app.
const canKeepFiles = RELEASE !== undefined && "serviceWorker" in navigator

if (canKeepFiles) {
  // The service worker says which release it has kept, as soon as it has all of it.
  navigator.serviceWorker.addEventListener("message", ({ data }) => {
    useNewRelease.setState({ ready: data !== RELEASE, later: false })
  })
  // While this page is open, it leaves the files of this release on the phone.
  void navigator.locks.request(
    RELEASE,
    { mode: "shared" },
    () => new Promise(() => undefined),
  )
}

/**
 * Lets the service worker keep the app's files. Call it once, when the first screen is done, because
 * on a slow connection nothing may get in its way.
 */
export async function startServiceWorker() {
  if (!canKeepFiles) return
  try {
    registration = await navigator.serviceWorker.register("/sw.js", {
      updateViaCache: "none",
    })
  } catch (error) {
    recordError(error) // the app works without it, but only online
    return
  }
  lastCheck = Date.now()
  recordFailure(registration)
  registration.addEventListener("updatefound", () => {
    recordFailure(registration!)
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
