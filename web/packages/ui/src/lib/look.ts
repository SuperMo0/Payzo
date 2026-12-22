import i18next from "i18next"
import { initReactI18next } from "react-i18next"
import { create } from "zustand"
import arabic from "../words/ar.json"
import {
  applyPreferences,
  onPreferencesChangedElsewhere,
  type Preferences,
  readPreferences,
  writePreferences,
} from "./preferences.ts"

/*
 * The language, digits and theme on screen. An app calls `startLook` with its own words before it
 * draws anything, reads the choices with `useLook`, and changes them with `changeLook`.
 */

/** The words i18next knows. An app adds its own: see `src/shared/i18n` in the Payzo app. */
export interface Words {
  ui: typeof arabic
}
declare module "i18next" {
  interface CustomTypeOptions {
    resources: Words
  }
}

/** Arabic comes with the app. English is fetched when somebody needs it. */
type AppWords = { ar: object; en: () => Promise<{ default: object }> }

let appWords: AppWords | undefined
let lastLanguage: Preferences["language"] | undefined

export const useLook = create<Preferences>()(readPreferences)

export async function startLook(words?: AppWords) {
  appWords = words
  await i18next.use(initReactI18next).init({
    lng: "ar",
    resources: { ar: { ui: arabic, translation: words?.ar ?? {} } },
    interpolation: { escapeValue: false }, // React escapes text already
  })
  try {
    await show(useLook.getState())
  } catch {
    // The English words didn't arrive. Arabic is better than nothing, and the choice is kept.
    await show({ ...useLook.getState(), language: "ar" })
  }
  onPreferencesChangedElsewhere(() => {
    show(readPreferences()).catch(() => undefined)
  })
}

/**
 * Changes one or more of the choices and remembers them. Fails, and changes nothing, when the words
 * of a new language can't be fetched.
 */
export async function changeLook(change: Partial<Preferences>) {
  await show(change)
  writePreferences(useLook.getState())
}

async function show(change: Partial<Preferences>) {
  if (change.language) {
    lastLanguage = change.language
    await fetchWords(change.language)
    // Another language was chosen while these words were on their way.
    if (lastLanguage !== change.language) return
  }
  const look = { ...useLook.getState(), ...change }
  applyPreferences(look)
  useLook.setState(look)
  if (i18next.language !== look.language)
    await i18next.changeLanguage(look.language)
}

async function fetchWords(language: Preferences["language"]) {
  if (i18next.hasResourceBundle(language, "ui")) return
  const [ui, app] = await Promise.all([
    import("../words/en.json"),
    appWords?.en(),
  ])
  i18next.addResourceBundle(language, "ui", ui.default)
  i18next.addResourceBundle(language, "translation", app?.default ?? {})
}
