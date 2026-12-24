import i18next from "i18next"
import ar from "./payment-words.ar.json"

/* The Arabic words of a list of payments. They come with Home, and a visitor who isn't signed in doesn't download them. */
i18next.addResourceBundle("ar", "translation", ar, true)
