import * as z from "zod/mini"

/*
 * The language, digits and theme a person chose, remembered on this phone. Read by first-paint.ts
 * before anything is drawn, so this file stays small: `zod/mini` instead of `zod`, and no React.
 */

// Zod would try to turn text into code, which is faster. The browser refuses that (web/Caddyfile),
// and would report it as an error on every visit. This is the first of our files to use Zod.
z.config({ jitless: true })

const KEY = "payzo.preferences"

/**
 * Anything can be stored on a phone: an old version's settings, or whatever somebody typed there.
 * Each part that makes no sense becomes its default, and the rest is kept.
 */
const Preferences = z.object({
  language: z.catch(z.enum(["ar", "en"]), "ar"),
  digits: z.catch(z.enum(["western", "arabic"]), "western"),
  theme: z.catch(z.enum(["system", "light", "dark"]), "system"),
})
export type Preferences = z.infer<typeof Preferences>

export const directionOf = (language: Preferences["language"]) =>
  language === "ar" ? "rtl" : "ltr"

export function readPreferences(): Preferences {
  let stored: unknown
  try {
    stored = JSON.parse(localStorage.getItem(KEY) ?? "{}")
  } catch {
    // Not JSON, or the browser doesn't let sites store anything.
  }
  return Preferences.safeParse(stored).data ?? Preferences.parse({})
}

/**
 * Remembers a new choice and leaves the others as they are stored. What is on screen can be
 * different: Arabic, when the English words didn't arrive.
 */
export function writePreferences(change: Partial<Preferences>) {
  const preferences = { ...readPreferences(), ...change }
  try {
    localStorage.setItem(KEY, JSON.stringify(preferences))
  } catch {
    // The browser doesn't let sites store anything: the choice lasts until the app is closed.
  }
}

/** Runs `listener` when another tab of the app changes the preferences. */
export function onPreferencesChangedElsewhere(listener: () => void) {
  window.addEventListener("storage", ({ key }) => {
    if (key === KEY || key === null) listener()
  })
}

/** Gives the page its language, direction and theme. The styles do the rest. */
export function applyPreferences({ language, theme }: Preferences) {
  const page = document.documentElement
  page.lang = language
  page.dir = directionOf(language)
  page.dataset.theme = theme

  // What the browser draws by itself: the page before the styles arrive, and the bar around it.
  document
    .querySelector("meta[name=color-scheme]")
    ?.setAttribute("content", theme === "system" ? "light dark" : theme)
  for (const meta of document.querySelectorAll<HTMLMetaElement>(
    "meta[name=theme-color]",
  )) {
    const { scheme } = meta.dataset
    meta.media =
      theme === "system"
        ? `(prefers-color-scheme: ${scheme})`
        : scheme === theme
          ? "all"
          : "not all"
  }
}
