import i18next from "i18next"
import ar from "./step-words.ar.json"

/*
 * The Arabic words of the sign-in's steps after the phone number, and for choosing a PIN. They come with these steps, so that
 * nobody waits for them on the first screen.
 */
i18next.addResourceBundle("ar", "translation", ar, true)
