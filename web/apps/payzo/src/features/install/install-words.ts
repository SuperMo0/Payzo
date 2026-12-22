import i18next from "i18next"
import ar from "./install-words.ar.json"

/*
 * The Arabic words about adding the app to the home screen. They come with the offer, as in `features/banks/words.ts`,
 * and stay on the phone with it: see `vite/pwa.ts`.
 */
i18next.addResourceBundle("ar", "translation", ar, true)
