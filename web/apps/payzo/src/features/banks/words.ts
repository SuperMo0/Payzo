import i18next from "i18next"
import ar from "./words.ar.json"

/*
 * The Arabic words of the screens for linking. They come with these screens, and not with the first one, which nobody
 * should wait longer for because of them. English is fetched on demand anyway, so it has all its words in one file.
 */
i18next.addResourceBundle("ar", "translation", ar, true)
