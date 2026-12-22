/*
 * The language, digits and theme a person chose, and whether they hide their balance, remembered on this phone. Read by first-paint.ts
 * before anything is drawn, so this file stays small: no React, and no Zod, which every phone would
 * download a second time inside of it.
 */

const KEY = "payzo.preferences"

export type Preferences = {
  language: "ar" | "en"
  digits: "western" | "arabic"
  theme: "system" | "light" | "dark"
  balance: "shown" | "hidden"
}

/** The first choice is the default. */
const oneOf = <Choice extends string>(
  choices: readonly [Choice, ...Choice[]],
  stored: unknown,
) => choices.find((choice) => choice === stored) ?? choices[0]

export const directionOf = (language: Preferences["language"]) =>
  language === "ar" ? "rtl" : "ltr"

/**
 * Anything can be stored on a phone: an old version's settings, or whatever somebody typed there.
 * Each part that makes no sense becomes its default, and the rest is kept.
 */
export function readPreferences(): Preferences {
  let stored: Partial<Record<keyof Preferences, unknown>> | null | undefined
  try {
    stored = JSON.parse(localStorage.getItem(KEY) ?? "null") as typeof stored
  } catch {
    // Not JSON, or the browser doesn't let sites store anything.
  }
  return {
    language: oneOf(["ar", "en"], stored?.language),
    digits: oneOf(["western", "arabic"], stored?.digits),
    theme: oneOf(["system", "light", "dark"], stored?.theme),
    balance: oneOf(["shown", "hidden"], stored?.balance),
  }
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
