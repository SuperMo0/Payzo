import i18next from "i18next"
import ar from "./customer-words.ar.json"

/*
 * The Arabic words that several screens for customers share. Whoever isn't signed in doesn't need them, and their first screen
 * has no room for them. Every file that uses one imports this, but never the file of a route: what that imports only for its
 * effect would come with the first screen. English is fetched on demand anyway, with all its words.
 */
i18next.addResourceBundle("ar", "translation", ar, true)
