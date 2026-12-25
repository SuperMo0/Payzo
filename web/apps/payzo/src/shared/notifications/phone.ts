import {
  getNotifications,
  notifyThisPhone,
  stopNotifyingThisPhone,
} from "@/shared/api/generated/notifications"
import { refusalOf } from "@/shared/api/problem-of"
import { UnreachableError } from "@/shared/api/send"
import {
  endSubscription,
  findSubscription,
  forgetWhoWasHere,
  inTime,
} from "./subscription"
import { whatItCan } from "./what-it-can"

/*
 * Notifications on this phone. Two have to agree about them: the browser, which knows whether they are allowed and gives out the
 * address where they go (a "subscription"), and the server, which knows whether the person has switched them on. They are on only if
 * both say so. docs/adr/0011-events-and-messages.md has the server's half.
 *
 * Nothing here asks the person anything, except for `switchOn`.
 */

/** How the browser stands. People can change it in the settings of their phone at any time, so ask again. */
export async function readBrowser() {
  // Some browsers refuse the question, such as in a private window. Then they have none.
  const subscription = await inTime(findSubscription()).catch(() => null)
  return {
    permission: whatItCan() === "notify" ? Notification.permission : "denied",
    isSubscribed: subscription !== null,
  }
}

/** What came of switching them on, if nothing failed. */
export type Answer = "on" | "blocked" | "unanswered"

/**
 * Switches them on. Call it from a tap, and from nowhere else: the browser asks the person, once, and whoever is asked out of the
 * blue says no for good. Either all of it works, or the browser forgets it again.
 */
export async function switchOn(pushKey: string): Promise<Answer> {
  // First of all, because an iPhone asks only in the moment of the tap. And before the turn of this window, because nobody knows
  // how long a person takes.
  const permission = await Notification.requestPermission()
  if (permission === "denied") return "blocked"
  if (permission === "default") return "unanswered"
  await inTurn(async () => {
    try {
      await tellServer(pushKey)
    } catch (error) {
      if (error instanceof UnreachableError && (await isOnAfterAll())) return
      await endSubscription()
      throw error
    }
  })
  return "on"
}

/** The server first. If that fails, they are still on, and the switch says so. */
export const switchOff = () =>
  inTurn(async () => {
    await stopNotifyingThisPhone()
    await endSubscription()
  })

/**
 * For each start of the app, without a question: what the server says counts. While they are on, it hears where they go now, because
 * a browser can change that. If they are off here, they stay off, and the browser forgets the address and what it still shows. That
 * is so after the person has switched them off, after anybody has signed in again, and after a message went to an address that the
 * browser had given up. The server is asked in the turn of this window, so its answer is never one from before another window
 * switched them on. If it doesn't answer, nothing changes.
 */
export const keepInStep = () =>
  inTurn(async () => {
    const notifications = await getNotifications().catch(
      async (error: unknown) => {
        await forgetWhoWasHere()
        throw error
      },
    )
    if (!notifications.isOnHere) await forgetWhoWasHere()
    else if ((await readBrowser()).permission === "granted")
      await tellServer(notifications.pushKey)
    return notifications
  })

/** So long a window waits for the others. */
const WAIT_MS = 5_000

/** One after the other, in all windows of the app. Otherwise one that has just opened could undo what another is still doing. */
const inTurn = <T>(work: () => Promise<T>) =>
  navigator.locks.request(
    "payzo.notifications",
    { signal: AbortSignal.timeout(WAIT_MS) }, // only until it is the turn of this one
    work,
  ) as Promise<T>

/** Another window of the app is still at it, or hangs, so the turn of this one never came. */
export const isBusyElsewhere = (error: unknown) =>
  error instanceof DOMException && error.name === "TimeoutError"

/** Whether the server has them on, after an answer of it that got lost. */
const isOnAfterAll = () =>
  getNotifications().then(
    ({ isOnHere }) => isOnHere,
    () => false,
  )

/** Tells the server where they go. If Payzo has another key by now, once more with that one. */
async function tellServer(pushKey: string, isLast = false): Promise<void> {
  const { endpoint, expirationTime, keys } = (await subscribe(pushKey)).toJSON()
  const { p256dh, auth } = keys!
  try {
    await notifyThisPhone({
      pushKey,
      subscription: {
        endpoint: endpoint!,
        expirationTime: expirationTime ?? null, // older browsers leave it out
        keys: { p256dh: p256dh!, auth: auth! },
      },
    })
  } catch (error) {
    if (isLast || refusalOf(error) !== "push-key-changed") throw error
    await tellServer((await getNotifications()).pushKey, true)
  }
}

/** The address that the browser has already, if it was made with this key. Otherwise a new one. */
async function subscribe(pushKey: string) {
  const { pushManager } = await inTime(navigator.serviceWorker.ready)
  const ask = () =>
    inTime(
      pushManager.subscribe({
        userVisibleOnly: true,
        applicationServerKey: pushKey,
      }),
    )
  try {
    return await ask()
  } catch (error) {
    if (!(error instanceof DOMException && error.name === "InvalidStateError"))
      throw error
    await endSubscription() // it was made with a key from before
    return ask()
  }
}
