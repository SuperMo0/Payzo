/*
 * Keeps the app's own files on the phone, so that it opens at once, also without internet. Nothing
 * else: no answer of the API, no address that somebody opened, and nothing about a person.
 *
 * Every release has a cache of its own. The one on the phone stays in use until the person chooses
 * the next one, or closes the app. See src/shared/releases.
 */

/** vite/service-worker.ts writes this line above the finished file. */
declare const RELEASE: {
  /** Changes with every release. */
  id: string
  /** A fingerprint of the page, so that a page of another release is never kept with these files. */
  page: string
  files: string[]
}

// TypeScript takes this for a page.
const worker = self as unknown as ServiceWorkerGlobalScope

const PREFIX = "payzo-app-"
const CACHE = PREFIX + RELEASE.id

worker.addEventListener("install", (event) => {
  event.waitUntil(keepFiles())
})

async function keepFiles() {
  const cache = await caches.open(CACHE)
  try {
    await Promise.all([
      cache.add(
        new Request("/", {
          cache: "no-cache",
          integrity: RELEASE.page,
          priority: "low",
        }),
      ),
      // The browser still has most of these from showing the page, and doesn't fetch them again.
      // The others let everything else go first.
      cache.addAll(
        RELEASE.files.map((file) => new Request(file, { priority: "low" })),
      ),
    ])
  } catch (error) {
    await caches.delete(CACHE)
    throw error // the browser tries again the next time the app opens
  }
}

worker.addEventListener("activate", (event) => {
  event.waitUntil(Promise.all([forgetOldReleases(), worker.clients.claim()]))
})

/** Another tab can still show the release before this one and need its files, so that one stays. */
async function forgetOldReleases() {
  const others = (await caches.keys()).filter(
    (name) => name.startsWith(PREFIX) && name !== CACHE,
  )
  await Promise.all(others.slice(0, -1).map((name) => caches.delete(name)))
}

// The person chose to update.
worker.addEventListener("message", ({ data }) => {
  if (data === "start-using") void worker.skipWaiting()
})

worker.addEventListener("fetch", (event) => {
  const { request } = event
  const { origin, pathname } = new URL(request.url)
  // Whatever isn't answered here goes to the network as if there were no service worker.
  if (request.method !== "GET" || origin !== worker.location.origin) return
  if (pathname.startsWith("/assets/")) event.respondWith(file(request))
  else if (request.mode === "navigate" && isScreen(pathname))
    event.respondWith(page(request))
})

const isScreen = (pathname: string) => !/^\/(api|telemetry)\//.test(pathname)

/** Every address of the app is the same page. */
async function page(request: Request) {
  const kept = await (await caches.open(CACHE)).match("/")
  return kept ?? fetch(request)
}

/** A file of this release, or of the one before it. */
async function file(request: Request) {
  const kept = await caches.match(request, { ignoreVary: true })
  return kept ?? fetch(request)
}
