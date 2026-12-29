import { amountText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import i18next from "i18next"
import ar from "./arrival-words.ar.json"
import type { News } from "./news"

/* The Arabic words for money that arrives while the app is open. They come after the first screen, with the rest about it. */
i18next.addResourceBundle("ar", "translation", ar, true)

/** All of it in one sentence, for whoever listens. */
export const sentenceAbout = ({ kind, amount, paymentAmount, person }: News) =>
  i18next.t(`arrival.heard.${kind}`, {
    amount: amountText(amount, useLook.getState()),
    of: amountText(paymentAmount, useLook.getState()),
    person,
  })
