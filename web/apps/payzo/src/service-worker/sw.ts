/*
 * Keeps the app's own files on the phone, so that it opens without internet. Nothing else: no answer
 * of the API, no address that somebody opened, and nothing about a person.
 *
 * With a connection, the page comes from the server. So opening the app or loading it again always
 * brings the newest release, and gets everybody off a broken one.
 *
 * Workbox does the work. It has one habit that doesn't suit us: a new release throws away the files
 * of the one before, and a tab that still shows that one would break. So here every release has a
 * cache of its own, which stays as long as such a tab is open.
 */
import { cacheNames, clientsClaim, setCacheNameDetails } from "workbox-core"
import {
  getCacheKeyForURL,
  matchPrecache,
  precache,
  type PrecacheEntry,
} from "workbox-precaching"
import {
  NavigationRoute,
  registerRoute,
  setCatchHandler,
} from "workbox-routing"
import { NetworkFirst } from "workbox-strategies"

declare const self: ServiceWorkerGlobalScope

const PAGE = "index.html"
const PREFIX = "payzo-app"

/** The page and its files. The build writes the list here: see vite/pwa.ts. */
const files = self.__WB_MANIFEST as PrecacheEntry[]
/** Workbox's fingerprint of the page, which names all the files. So every release has its own. */
const release = files.find(({ url }) => url === PAGE)!.revision!
setCacheNameDetails({ prefix: PREFIX, suffix: release })

// A new release takes over as soon as all of it is here.
void self.skipWaiting()
clientsClaim()
precache(files)

registerRoute(
  new NavigationRoute(
    new NetworkFirst({
      networkTimeoutSeconds: 600,
      plugins: [
        {
          // While the server is in trouble, its answer is no page.
          fetchDidSucceed: ({ response }) =>
            response.status > 0
              ? Promise.resolve(response)
              : Promise.reject(
                  new Error(`The page answered ${response.status}`),
                ),
          // Every address of the app is the same page, and that one is kept already.
          cacheWillUpdate: () => Promise.resolve(null),
          cachedResponseWillBeUsed: () => matchPrecache(PAGE),
        },
      ],
    }),
    { denylist: [/^\/(api|telemetry)\//] },
  ),
)

// A file of any release that is here. Their names change with their content.
registerRoute(
  ({ url, sameOrigin }) => sameOrigin && url.pathname.startsWith("/assets/"),
  async ({ request }) => (await caches.match(request)) ?? fetch(request),
)

// When the browser can't read what is kept, the server still has it.
setCatchHandler(() => Promise.resolve(Response.error()))

self.addEventListener("activate", (event) => {
  event.waitUntil(forgetUnusedReleases())
})

/** An open tab holds a lock with the name of its release's main file: see src/shared/releases. */
async function forgetUnusedReleases() {
  const { held = [] } = await self.navigator.locks.query()
  const isOpen = async (cache: Cache) => {
    for (const { name } of held)
      if (name === "planted" && (await cache.match(name))) return true
    return false
  }
  for (const name of await caches.keys()) {
    if (!name.startsWith(PREFIX) || name === cacheNames.precache) continue
    if (!(await isOpen(await caches.open(name)))) await caches.delete(name)
  }
}

/** A page asks whether its main file is among those of this release. If not, this one is newer. */
self.addEventListener("message", ({ data, ports }) => {
  const { type, file } = data as { type: string; file: string }
  if (type === "IS_YOURS")
    ports[0]!.postMessage(getCacheKeyForURL(file) !== undefined)
})
