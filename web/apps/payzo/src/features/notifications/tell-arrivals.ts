import type { RegisteredRouter } from "@tanstack/react-router"
import type { ArrivalResponse } from "@/shared/api/generated/model"
import { recordError } from "@/shared/telemetry/record-error"
import { landOnHome, refreshPayments } from "./arrivals-on-screen"

/** What the phone would show, in the form that the service worker got it. */
export type Notification = Record<string, unknown>

/**
 * Somebody types a PIN, pays or answers a question. Nothing may lie over what they approve, and a tap must not take them away from
 * what they have typed.
 */
const isBusy = (pathname: string) =>
  pathname.startsWith("/pay/") ||
  document.querySelector(
    "[data-part=pin], [role=dialog]:not([data-slot=message]), [role=alertdialog]",
  ) !== null

/** Tells the person what has arrived: on Home in the list, and on every other screen with a small message. */
export function tellIn(router: RegisteredRouter) {
  /** What nobody has said yet, the newest first, and each payment once. */
  let waiting: ArrivalResponse[] = []
  /** There can be more than the server has named. */
  let isMore = false
  /** What the phone hasn't shown, because the app has promised to say it. */
  const promised = new Map<string, Notification>()
  let message: typeof import("./arrival-message") | undefined
  let isOver = false
  const home = landOnHome()

  const goOn = () => {
    const { pathname } = router.state.location
    if (isBusy(pathname)) message?.close()
    else if (waiting.length > 0) {
      if (pathname === "/") {
        home.land(waiting)
        done()
      } else if (message) {
        void refreshPayments()
        // Its own page shows it already.
        const elsewhere = waiting.filter(
          ({ id }) => pathname !== `/activity/${id}`,
        )
        if (elsewhere.length > 0) message.show(elsewhere, isMore, router)
        done()
      } else fetchMessage()
    }
    if (waiting.length === 0 && !message?.isShown()) watcher.disconnect()
  }
  const done = () => {
    waiting = []
    isMore = false
    promised.clear()
  }
  /** Whatever changes on the screen can be the end of a PIN, or the beginning of one. */
  const watcher = new MutationObserver(goOn)

  let isComing = false
  const fetchMessage = () => {
    if (isComing) return
    isComing = true
    import("./arrival-message")
      .then(async (file) => {
        await file.begin()
        if (isOver) {
          file.remove()
          return
        }
        message = file
        goOn()
      })
      .catch((error: unknown) => {
        // The list has it all the same.
        recordError(error)
        void refreshPayments()
        giveBack()
        done()
      })
      .finally(() => {
        isComing = false
      })
  }

  /** The app won't say it after all. So the phone does, as if the app hadn't been there. */
  const giveBack = () => {
    for (const notification of promised.values())
      navigator.serviceWorker.controller?.postMessage({
        type: "SHOW",
        notification,
      })
    waiting = waiting.filter(({ id }) => !promised.has(id))
    promised.clear()
  }
  const onLeave = () => {
    if (document.visibilityState === "hidden") giveBack()
  }
  document.addEventListener("visibilitychange", onLeave)

  return {
    tell(news: ArrivalResponse[], isAll: boolean) {
      const ids = new Set(news.map(({ id }) => id))
      waiting = [...news, ...waiting.filter(({ id }) => !ids.has(id))]
      isMore ||= isAll
      watcher.observe(document.body, { childList: true, subtree: true })
      goOn()
    },
    /** For as long as it waits, the app has to say it, or give this back. */
    keep(payment: string, notification: Notification) {
      if (waiting.some(({ id }) => id === payment))
        promised.set(payment, notification)
    },
    stop({ isLocked }: { isLocked: boolean }) {
      isOver = true
      if (isLocked) giveBack() // whoever was signed out has no notifications here any more
      watcher.disconnect()
      document.removeEventListener("visibilitychange", onLeave)
      home.stop()
      message?.remove()
    },
  }
}
