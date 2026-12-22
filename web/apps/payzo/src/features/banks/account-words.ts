import i18next from "i18next"
import ar from "./account-words.ar.json"

/* The Arabic words around an account that is linked. A visitor who isn't signed in doesn't download them: see words.ts. */
i18next.addResourceBundle("ar", "translation", ar, true)
