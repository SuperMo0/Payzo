import i18next from "i18next"
import ar from "./code-words.ar.json"

/*
 * The Arabic words of the pages for my own code and for scanning one that people read without a connection. The phone keeps these. All
 * others come with what draws the code, and with the camera.
 */
i18next.addResourceBundle("ar", "translation", ar, true)
