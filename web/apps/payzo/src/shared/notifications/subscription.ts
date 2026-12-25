import { recordError } from "@/shared/telemetry/record-error"
import { whatItCan } from "./what-it-can"

/** Longer than a browser needs, and shorter than people wait. */
const PATIENCE_MS = 15_000

/** Browsers have no limit for these questions of their own. */
export const inTime = <T>(answer: Promise<T>) =>
  Promise.race([
    answer,
    new Promise<never>((_, fail) => {
      setTimeout(() => {
        fail(new Error("The browser took too long"))
      }, PATIENCE_MS)
    }),
  ])

/** Where this browser gets notifications, if it does. Its address is a secret: never keep it, and never record it. */
export async function findSubscription() {
  if (whatItCan() !== "notify") return null
  const registration = await navigator.serviceWorker.getRegistration()
  return registration ? registration.pushManager.getSubscription() : null
}

/** The browser forgets where notifications go, and with it what is still on its way. */
export async function endSubscription() {
  try {
    const subscription = await inTime(findSubscription())
    if (subscription) await inTime(subscription.unsubscribe())
  } catch (error) {
    recordError(error) // the server sends nothing there any more
  }
}
