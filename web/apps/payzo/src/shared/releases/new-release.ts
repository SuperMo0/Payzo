import { create } from "zustand"

/*
 * Opening the app or loading it again always brings the newest release: see src/service-worker. This
 * is for an app that stays open. A newer release arrives in the background, and the app goes on with
 * its own until the person chooses the new one. It is never changed under their hands. What looks for one
 * comes after the first screen (releases.ts).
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

/** Loads the page again, with the new release. Whatever was typed is lost, so ask the person first. */
export function loadNewRelease() {
  useNewRelease.setState({ loading: true })
  window.location.reload()
}

export function decideLater() {
  useNewRelease.setState({ later: true })
}
