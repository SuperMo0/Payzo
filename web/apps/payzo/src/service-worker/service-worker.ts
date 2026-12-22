/*
 * Keeps the app's own files on the phone, so that it opens without internet. Nothing else: no answer
 * of the API, no address that somebody opened, and nothing about a person.
 *
 * With a connection, the page comes from the server. So opening the app or loading it again always
 * brings the newest release, and gets everybody off a broken one.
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

/** Every release has a cache of its own, named after it. */
const PREFIX = "payzo-app-"
const CACHE = PREFIX + RELEASE.id

/** How long the server may take to send the page. After that, the kept one opens. */
const PAGE_WITHIN_MS = 2_000

worker.addEventListener("install", (event) => {
  event.waitUntil(
    keepFiles()
      .then(forgetUnusedReleases)
      .then(() => worker.skipWaiting()),
  )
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

/**
 * A tab can still show an older release and need its files. It holds a lock with that release's name:
 * see src/shared/releases. Releases arrive one at a time, so this never meets a half-kept one.
 */
async function forgetUnusedReleases() {
  const { held = [] } = await worker.navigator.locks.query()
  const needed = [RELEASE.id, ...held.map(({ name }) => name)]
  const unused = (await caches.keys()).filter(
    (name) =>
      name.startsWith(PREFIX) && !needed.includes(name.slice(PREFIX.length)),
  )
  await Promise.all(unused.map((name) => caches.delete(name)))
}

worker.addEventListener("activate", (event) => {
  event.waitUntil(tellPages())
})

/** An open page then knows whether a newer release than its own is ready. */
async function tellPages() {
  await worker.clients.claim()
  for (const page of await worker.clients.matchAll())
    page.postMessage(RELEASE.id)
}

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
  const newest = fetch(request)
  const tooSlow = new Promise<undefined>((resolve) => {
    setTimeout(resolve, PAGE_WITHIN_MS)
  })
  const inTime = await Promise.race([newest, tooSlow]).catch(() => undefined)
  if (inTime?.ok) return inTime
  return (await kept("/", { cacheName: CACHE })) ?? newest
}

/** A file of any release that is kept. Their names change with their content. */
const file = async (request: Request) =>
  (await kept(request, { ignoreVary: true })) ?? fetch(request)

async function kept(request: RequestInfo, options: MultiCacheQueryOptions) {
  try {
    return await caches.match(request, options)
  } catch {
    return undefined // the browser can't read it: the server still has it
  }
}
