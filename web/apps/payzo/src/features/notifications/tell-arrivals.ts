import type { RegisteredRouter } from "@tanstack/react-router"
import type { ArrivalResponse } from "@/shared/api/generated/model"
import { recordError } from "@/shared/telemetry/record-error"
import { sentenceAbout } from "./arrival-words"
import { followBalances, lightUp, refreshPayments } from "./arrivals-on-screen"

/** What the phone would show, in the form that the service worker got it. */
export type PushedNotification = Record<string, unknown>

/**
 * Somebody types a PIN, pays or answers a question. Nothing may lie over what they approve, and a tap must not take them away from
 * what they have typed.
 */
const isBusy = (pathname: string) =>
  pathname.startsWith("/pay/") ||
  document.querySelector(
    "[data-part=pin], [role=dialog]:not([data-slot=message]), [role=alertdialog]",
  ) !== null

/** What nobody can see, the app doesn't say. */
export const isInFront = () => document.visibilityState === "visible"

/** By then a screen reader has said it, also if it had something else to finish first. */
const SAID_AFTER_MS = 20_000

/** Tells the person what has arrived: on Home in the list, and with a small message on every other screen, or if the list doesn't have it. */
export function tellIn(router: RegisteredRouter) {
  /** What nobody has said yet, the newest first, and each payment once. */
  let waiting: ArrivalResponse[] = []
  /** There can be more than the server has named. */
  let isMore = false
  /** What the phone hasn't shown, because the app has promised to say it. */
  const promised = new Map<string, PushedNotification>()
  /** Home has none that says it. */
  const withoutRow = new WeakSet<ArrivalResponse>()
  let message: typeof import("./arrival-message") | undefined
  let isOver = false
  const balances = followBalances()

  // For whoever listens, on every screen. It is in the page from the start, because screen readers only say what appears in a place that
  // they know already.
  const heard = document.createElement("p")
  heard.setAttribute("role", "status")
  heard.className = "sr-only"
  document.body.append(heard)
  let silence: ReturnType<typeof setTimeout> | undefined
  const say = (news: ArrivalResponse[]) => {
    if (news.length === 0) return
    heard.textContent = news.map(sentenceAbout).join(" ")
    clearTimeout(silence)
    silence = setTimeout(() => {
      heard.textContent = "" // so that nobody who reads on to the end of the page finds old news there
    }, SAID_AFTER_MS)
  }

  /** Whatever changes on the screen, in front or in the address can be the moment to say what waits, or the end of it. */
  const goOn = () => {
    const { pathname } = router.state.location
    if (isBusy(pathname)) message?.close()
    else if (waiting.length > 0 && isInFront()) {
      if (pathname === "/" && !waiting.every((one) => withoutRow.has(one)))
        void landOnHome()
      else if (message) showMessage(message, pathname)
      else fetchMessage()
    }
    if (waiting.length === 0 && !message?.isShown()) watcher.disconnect()
  }
  const watcher = new MutationObserver(goOn)

  const isTold = (news: ArrivalResponse[]) => {
    for (const { id } of news) promised.delete(id)
    waiting = waiting.filter((one) => !news.includes(one))
    if (waiting.length === 0) isMore = false
  }

  let isLanding = false
  /** Asks for the list, and lets each payment light up there. What has no row waits for the message. */
  const landOnHome = async () => {
    if (isLanding) return
    isLanding = true
    const asked = waiting
    await refreshPayments()
    await new Promise((drawn) => setTimeout(drawn)) // TanStack Query tells the screen in the same way, just before
    isLanding = false
    if (isOver) return
    const { pathname } = router.state.location
    if (pathname === "/" && !isBusy(pathname) && isInFront()) {
      const news = waiting.filter((one) => asked.includes(one))
      say(news)
      balances.askSoon(news)
      const landed = news.filter(lightUp)
      isTold(landed)
      for (const one of news) if (!landed.includes(one)) withoutRow.add(one)
    }
    goOn()
  }

  const showMessage = (
    { show }: typeof import("./arrival-message"),
    pathname: string,
  ) => {
    if (pathname !== "/") void refreshPayments()
    // Its own page shows it already.
    const news = waiting.filter(({ id }) => pathname !== `/activity/${id}`)
    if (news.length > 0) show(news, isMore, router)
    say(news.filter((one) => !withoutRow.has(one))) // Home has said it
    isTold(waiting)
  }

  let isComing = false
  const fetchMessage = () => {
    if (isComing) return
    isComing = true
    import("./arrival-message")
      .then((file) => {
        if (isOver) return
        file.begin()
        message = file
        goOn()
      })
      .catch((error: unknown) => {
        // The list has it all the same.
        recordError(error)
        void refreshPayments()
        giveBack()
        isTold(waiting)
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
    isTold(waiting.filter(({ id }) => promised.has(id)))
  }
  const onLookAway = () => {
    if (isInFront()) goOn()
    else giveBack()
  }
  document.addEventListener("visibilitychange", onLookAway)

  return {
    /** What was there already when the app began to ask. */
    catchUp: balances.catchUp,
    tell(news: ArrivalResponse[], isAllThatWasNamed: boolean) {
      const ids = new Set(news.map(({ id }) => id))
      waiting = [...news, ...waiting.filter(({ id }) => !ids.has(id))]
      isMore ||= isAllThatWasNamed
      watcher.observe(document.body, { childList: true, subtree: true })
      goOn()
    },
    /** For as long as it waits, the app has to say it, or give this back. */
    keep(payment: string, notification: PushedNotification) {
      if (waiting.some(({ id }) => id === payment))
        promised.set(payment, notification)
    },
    stop({ isLocked }: { isLocked: boolean }) {
      isOver = true
      if (isLocked) giveBack() // whoever was signed out has no notifications here any more
      watcher.disconnect()
      document.removeEventListener("visibilitychange", onLookAway)
      balances.stop()
      clearTimeout(silence)
      heard.remove()
      message?.remove()
    },
  }
}
