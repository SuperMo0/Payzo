import i18next from "i18next"
import ar from "./waiting-words.ar.json"

/*
 * The Arabic words of scanning and receiving, which wait for their tickets and only show `NeedsBank` or what will be there. They
 * come with `NeedsBank`: what the file of a route imports only for its effect would be part of the first download.
 */
i18next.addResourceBundle("ar", "translation", ar, true)
