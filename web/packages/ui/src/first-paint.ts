/*
 * Runs in the page's <head>, before anything is drawn, so nobody sees the wrong theme or direction
 * for a moment. `@payzo/ui/vite` puts it there as a small file of its own, because the app's
 * security policy allows no script written into the page itself.
 */
import { applyPreferences, readPreferences } from "./lib/preferences.ts"

const preferences = readPreferences()
applyPreferences(preferences)

// The page always asks for the Arabic fonts early, and for the others only once they are needed.
for (const link of document.querySelectorAll<HTMLLinkElement>(
  `link[rel=preload][data-language=${preferences.language}]`,
)) {
  const now = link.cloneNode() as HTMLLinkElement
  now.media = "all"
  document.head.append(now)
}
