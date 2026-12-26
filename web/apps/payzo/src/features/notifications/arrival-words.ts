import { amountText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import i18next from "i18next"
import type { ArrivalResponse } from "@/shared/api/generated/model"
import ar from "./arrival-words.ar.json"

/* The Arabic words for money that arrives while the app is open. They come after the first screen, with the rest about it. */
i18next.addResourceBundle("ar", "translation", ar, true)

/**
 * What happened to it, with the names that `kindOf` in `features/payments` has for the same. "وصلتك" is only for money that is there: the
 * server says `completed`.
 */
export function kindOfArrival({ state, direction }: ArrivalResponse) {
  switch (state) {
    case "completed":
      return "received"
    case "settled":
      return "received" as string as "coming"
    default:
      return direction === "out" ? "returned" : "lost"
  }
}

/** All of it in one sentence, for whoever listens. */
export const sentenceAbout = (arrival: ArrivalResponse) =>
  i18next.t(`arrival.heard.${kindOfArrival(arrival)}`, {
    amount: amountText(arrival.amount, useLook.getState()),
    person: arrival.person,
  })
