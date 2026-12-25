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

/** The service worker of the app, where this browser can show notifications. */
const findRegistration = async () =>
  whatItCan() === "notify"
    ? navigator.serviceWorker.getRegistration()
    : undefined

/** Where this browser gets notifications, if it does. Its address is a secret: never keep it, and never record it. */
export async function findSubscription() {
  const registration = await findRegistration()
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

/**
 * For whoever isn't signed in here any more. The next person with this phone gets none of their messages, and reads none that it still
 * shows: each has a name and an amount in it.
 */
export async function forgetWhoWasHere() {
  // At the same time, because some browsers are slow to end a subscription.
  await Promise.all([
    endSubscription(),
    inTime(closeShown()).catch(recordError),
  ])
}

async function closeShown() {
  const registration = await findRegistration()
  const shown = (await registration?.getNotifications()) ?? []
  for (const notification of shown) notification.close()
}
