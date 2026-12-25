/*
 * Keeps the app's own files on the phone, so that it opens without internet. Nothing else: no answer
 * of the API, no address that somebody opened, and nothing about a person. It also shows notifications,
 * and keeps nothing of those either: see `messages.ts`.
 *
 * With a connection, the page comes from the server. So opening the app or loading it again always
 * brings the newest release, and gets everybody off a broken one.
 *
 * Workbox does the work. It has one habit that doesn't suit us: a new release throws away the files
 * of the one before, and a tab that still shows that one would break. So here every release has a
 * cache of its own, which stays as long as such a tab is open.
 */
import { clientsClaim } from "workbox-core"
import { PrecacheController, type PrecacheEntry } from "workbox-precaching"
import {
  NavigationRoute,
  registerRoute,
  setCatchHandler,
} from "workbox-routing"
import { NetworkFirst } from "workbox-strategies"
import "./messages"

declare const self: ServiceWorkerGlobalScope

const PAGE = "index.html"
const PREFIX = "payzo-app-"

/** The page and its files. The build writes the list here: see vite/pwa.ts. */
const files = self.__WB_MANIFEST as PrecacheEntry[]
/**
 * Every release has its own. These are Workbox's fingerprints of the page, which names all the other
 * files, and of the manifest. The other files have theirs in their names.
 */
const CACHE = PREFIX + files.flatMap(({ revision }) => revision ?? []).join("-")

const app = new PrecacheController({
  cacheName: CACHE,
  plugins: [
    {
      // A file that didn't change is copied from the release before, and not fetched again. The page
      // and the manifest are never found here, because they are kept with their fingerprint.
      handlerWillStart: async ({ request }) => {
        const unchanged = await caches.match(request)
        if (unchanged) await (await caches.open(CACHE)).put(request, unchanged)
      },
    },
  ],
})
app.addToCacheList(files)

self.addEventListener("install", (event) => {
  event.waitUntil(
    app.install(event).catch(async (error: unknown) => {
      // Half a release is of no use, and a full phone needs the room.
      await caches.delete(CACHE)
      throw error // the browser tries again the next time it looks
    }),
  )
})

// A new release takes over as soon as all of it is here.
void self.skipWaiting()
clientsClaim()

registerRoute(
  new NavigationRoute(
    new NetworkFirst({
      networkTimeoutSeconds: 2,
      plugins: [
        {
          // While the server is in trouble, its answer is no page. But it may send somebody on to
          // another address, which the browser then opens.
          fetchDidSucceed: ({ response }) =>
            response.ok || response.type === "opaqueredirect"
              ? Promise.resolve(response)
              : Promise.reject(
                  new Error(`The page answered ${response.status}`),
                ),
          // Every address of the app is the same page, and that one is kept already.
          cacheWillUpdate: () => Promise.resolve(null),
          cachedResponseWillBeUsed: () => app.matchPrecache(PAGE),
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
setCatchHandler(({ request }) => fetch(request))

self.addEventListener("activate", (event) => {
  event.waitUntil(forgetUnusedReleases())
})

/** An open tab holds a lock with the name of its release's main file: see src/shared/releases. */
async function forgetUnusedReleases() {
  const { held = [] } = await self.navigator.locks.query()
  const isOpen = async (cache: Cache) => {
    for (const { name } of held)
      if (name && (await cache.match(name))) return true
    return false
  }
  for (const name of await caches.keys()) {
    if (!name.startsWith(PREFIX) || name === CACHE) continue
    if (!(await isOpen(await caches.open(name)))) await caches.delete(name)
  }
}

/** A page asks whether its main file is among those of this release. If not, this one is newer. */
self.addEventListener("message", ({ data, ports }) => {
  const { type, file } = data as { type: string; file: string }
  if (type === "IS_YOURS")
    ports[0]!.postMessage(app.getCacheKeyForURL(file) !== undefined)
})
