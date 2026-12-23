import { lazy } from "react"

/** Nobody needs the question before they have typed an amount. */
export const loadSamePayment = () => import("./same-payment")

export const SamePaymentSheet = lazy(async () => ({
  default: (await loadSamePayment()).SamePaymentSheet,
}))
