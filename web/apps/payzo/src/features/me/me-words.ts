import i18next from "i18next"
import ar from "./me-words.ar.json"

/*
 * The Arabic words of Me. They come with that screen, as those for banks do (`features/banks/words.ts`). This file has
 * another name than theirs because Me also works offline: see `vite/pwa.ts`.
 */
i18next.addResourceBundle("ar", "translation", ar, true)
