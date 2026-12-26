import { useLook } from "@payzo/ui/lib/look"
import { onlineManager } from "@tanstack/react-query"
import type { RegisteredRouter } from "@tanstack/react-router"
import { getGetLinkedAccountsQueryKey } from "@/shared/api/generated/linked-accounts"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import { chooseMessageLanguage } from "@/shared/api/generated/notifications"
import { queryClient } from "@/shared/api/query-client"
import { ServerError, UnreachableError } from "@/shared/api/send"
import { isSignedInHere } from "@/shared/api/session"
import { useLateOffer } from "@/shared/late-offer"
import { addressOf } from "@/shared/notifications/address"
import {
  isBusyElsewhere,
  keepInStep,
  readBrowser,
} from "@/shared/notifications/phone"
import { whatItCan } from "@/shared/notifications/what-it-can"
import { recordError } from "@/shared/telemetry/record-error"
import { listenForArrivals, sayInstead } from "./arrivals"
import { NotificationsOffer } from "./notifications-offer"
import { useSeen } from "./seen"
import type { PushedNotification } from "./tell-arrivals"

/*
 * What the app does about notifications by itself, and how it hears of money while it is open. It never asks the person anything, and
 * never switches anything on. `main.tsx` fetches this after the first screen, for somebody who is signed in and whose app is open, and
 * calls it again when that begins anew.
 */

let isListening = false
/** The last time there was no connection. */
let isBehind = false

export function goInStep(router: RegisteredRouter) {
  if (!isListening) {
    isListening = true
    listen(router)
  }
  listenForArrivals(router)
  void start()
}

/** What `messages.ts` asks the app. */
type Question = {
  type?: string
  address?: unknown
  notification?: PushedNotification
}

function listen(router: RegisteredRouter) {
  if ("serviceWorker" in navigator)
    navigator.serviceWorker.addEventListener("message", ({ data, ports }) => {
      const { type, address, notification } = data as Question
      const page = addressOf(address, window.location.origin)
      // Somebody has tapped a notification, and this window is the one that came to the front.
      if (type === "OPEN") {
        ports[0]!.postMessage("opened") // if anything fails before this, `messages.ts` loads the page there
        void router.navigate({ href: page, state: { arrives: true } })
      }
      // One has come while this window is in front.
      if (type === "SAY") {
        const [, , payment = ""] = page.split("/")
        void sayInstead(payment, notification!).then((isSaid) => {
          ports[0]!.postMessage(isSaid)
        })
      }
    })
  useLook.subscribe(({ language }, before) => {
    if (language !== before.language && isSignedInHere()) void start()
  })
  onlineManager.subscribe((isOnline) => {
    if (isOnline && isBehind && isSignedInHere()) void start()
  })
}

async function start() {
  isBehind = false
  try {
    const { isOnHere, language } = await keepInStep()
    // What Payzo writes to people is in the language that they see here.
    const { language: shown } = useLook.getState()
    if (language !== shown) await chooseMessageLanguage({ language: shown })
    if (!isOnHere) await makeOffer()
  } catch (error) {
    if (error instanceof UnreachableError) isBehind = true
    else if (!(isBusyElsewhere(error) || isRefusal(error))) recordError(error)
  }
}

/** The app is locked or signed out by now, and shows that already. */
const isRefusal = (error: unknown) =>
  error instanceof ServerError && [401, 403].includes(error.status)

/** Lets Home offer them, if they can work here, and nobody has said no. Somebody without an account gets no money yet. */
async function makeOffer() {
  const accounts = queryClient.getQueryData<LinkedAccountResponse[]>(
    getGetLinkedAccountsQueryKey(),
  )
  const can = whatItCan()
  if (accounts?.length === 0 || can === "nothing" || useSeen.getState().seen)
    return
  if (can === "notify" && (await readBrowser()).permission === "denied") return
  useLateOffer.setState({
    show: (howToAdd) => <NotificationsOffer howToAdd={howToAdd} />,
  })
}
