import type { RegisteredRouter } from "@tanstack/react-router"
import { fadeAway } from "@/shared/movement"
import { recordError } from "@/shared/telemetry/record-error"
import { getGetPaymentQueryOptions } from "@/shared/api/generated/payments"
import { queryClient } from "@/shared/api/query-client"
import { sentenceAbout } from "./arrival-words"
import {
  followBalances,
  forgetPages,
  isOnPage,
  lightUp,
  refreshPayments,
} from "./arrivals-on-screen"
import { isReplaced, type News } from "./news"

/** What the phone would show, in the form that the service worker got it. */
export type PushedNotification = Record<string, unknown>

/**
 * Somebody types a PIN, pays or answers a question. Nothing may lie over what they approve, and a tap must not take them away from
 * what they have typed.
 */
const isBusy = (pathname: string) =>
  pathname.startsWith("/pay/") ||
  pathname === "/scan" ||
  document.querySelector(
    "[data-part=pin], [role=dialog]:not([data-slot=message]), [role=alertdialog]",
  ) !== null

/** What nobody can see, the app doesn't say. */
export const isInFront = () => document.visibilityState === "visible"

/** By then a screen reader has said it, also if it had something else to finish first. */
const SAID_AFTER_MS = 20_000

/** My code is still there for a moment when its page has gone, and the money falls on it (`arrived-movement.ts`). */
function leaveCode() {
  const code = document.querySelector("[data-part=code]")
  if (!code) return
  const { x, y, width, height } = code.getBoundingClientRect()
  const copy = code.cloneNode(true) as HTMLElement
  copy.dataset.part = "code-before"
  copy.ariaHidden = "true"
  copy.style.cssText = `position: fixed; top: ${y}px; left: ${x}px; width: ${width}px; height: ${height}px`
  document.body.append(copy)
  fadeAway(copy, 1, 1_200)
}

/**
 * Tells the person what has arrived or gone back: on Home in the list, on the page of the payment itself, beside my own code with the page
 * of a payment that has arrived, and with a small message on every other screen, or if the list or the page doesn't have it.
 */
export function tellIn(router: RegisteredRouter) {
  /** What nobody has said yet, the newest first. */
  let waiting: News[] = []
  /** There can be more than these. */
  let isMore = false
  /** What the phone hasn't shown, because the app has promised to say it, each under its tag. */
  const promised = new Map<unknown, PushedNotification>()
  /** Home has looked for these, and its list doesn't have them. So the small message says them there too. */
  const withoutRow = new WeakSet<News>()
  /** The same for the page of the payment, if it got no answer. */
  const withoutPage = new WeakSet<News>()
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
  const say = (news: News[]) => {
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
      if (pathname === "/" && waiting.some(canLand)) void landOnHome()
      else if (pathname === "/receive" && waiting.some(isHere)) void openPage()
      else if (waiting.some(canPageSay)) void letPageSay()
      else if (message) showMessage(message, pathname)
      else fetchMessage()
    }
    if (waiting.length === 0 && !message?.isShown()) watcher.disconnect()
  }
  const watcher = new MutationObserver(goOn)

  /** Somebody has been told of these, or nobody will be. */
  const tickOff = (news: News[]) => {
    for (const { tag } of news) promised.delete(tag)
    waiting = waiting.filter((one) => !news.includes(one))
    if (waiting.length === 0) isMore = false
  }

  const canLand = (one: News) => !withoutRow.has(one)
  let isLanding = false
  /** Asks for the list, and lets each payment light up there. What has no row waits for the message. */
  const landOnHome = async () => {
    if (isLanding) return
    isLanding = true
    const landing = waiting.filter(canLand)
    await refreshPayments()
    await new Promise((drawn) => setTimeout(drawn)) // TanStack Query tells the screen in the same way, just before
    isLanding = false
    if (isOver) return
    const { pathname } = router.state.location
    if (pathname === "/" && !isBusy(pathname) && isInFront()) {
      const news = waiting.filter((one) => landing.includes(one))
      say(news)
      balances.askSoon(news)
      for (const one of news)
        if (lightUp(one)) tickOff([one])
        else withoutRow.add(one)
    }
    goOn()
  }

  const isItsPage = ({ payment }: News) =>
    router.state.location.pathname === `/activity/${payment}`
  const canPageSay = (one: News) => isItsPage(one) && !withoutPage.has(one)
  let isAsking = false
  /** The page of the payment changes, and that says it. If its answer gets lost, it waits for the message. */
  const letPageSay = async () => {
    if (isAsking) return
    isAsking = true
    const asked = waiting.filter(canPageSay)
    await refreshPayments()
    isAsking = false
    if (isOver) return
    for (const one of waiting)
      if (asked.includes(one) && isItsPage(one))
        if (isOnPage(one)) tickOff([one])
        else withoutPage.add(one)
    goOn()
  }

  /** It is in their account, and not only on its way. */
  const isHere = ({ kind }: News) => kind === "received"
  let isOpening = false
  /**
   * Somebody has shown their code, and here is the money: its page takes the place of the code. If more than one has come, the others wait
   * for the message there.
   */
  const openPage = async () => {
    if (isOpening) return
    isOpening = true
    const { payment } = waiting.find(isHere)!
    const to = { to: "/activity/$payment", params: { payment } } as const
    // First everything that the page needs, so that nothing stands between the code and the money. If it fails, the page says so.
    await Promise.allSettled([
      queryClient.query(getGetPaymentQueryOptions(payment)),
      router.preloadRoute(to),
    ])
    isOpening = false
    if (isOver) return
    const { pathname } = router.state.location
    // None, if Home or the phone has said it meanwhile, or if a part of it has gone back already.
    const news = waiting.filter((one) => isHere(one) && one.payment === payment)
    if (
      news.length > 0 &&
      pathname === "/receive" &&
      !isBusy(pathname) &&
      isInFront()
    ) {
      say(news)
      tickOff(news)
      leaveCode()
      await router.navigate({
        ...to,
        state: { arrives: true, from: "receive" },
      })
    }
    goOn()
  }

  const showMessage = (
    { show }: typeof import("./arrival-message"),
    pathname: string,
  ) => {
    if (pathname !== "/") void refreshPayments()
    show(waiting, isMore, router)
    say(waiting.filter(canLand)) // Home has said the others
    tickOff(waiting)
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
        tickOff(waiting)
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
    tickOff(waiting.filter(({ tag }) => promised.has(tag)))
  }
  const onLookAway = () => {
    if (isInFront()) goOn()
    else giveBack()
  }
  document.addEventListener("visibilitychange", onLookAway)

  return {
    /** What was there already when the app began to ask. */
    catchUp: balances.catchUp,
    /** `canBeMore` if all payments that the server has named are new, or all parts. */
    tell(news: News[], canBeMore: boolean) {
      forgetPages(news)
      waiting = [...news, ...waiting.filter((one) => !isReplaced(one, news))]
      for (const tag of promised.keys())
        if (!waiting.some((one) => one.tag === tag)) promised.delete(tag)
      isMore ||= canBeMore
      // What lies over the screen now can be the receipt, which goes on saying that the money has arrived.
      if (
        news.some(({ isPart }) => isPart) &&
        isBusy(router.state.location.pathname)
      )
        void refreshPayments()
      watcher.observe(document.body, { childList: true, subtree: true })
      goOn()
    },
    /** For as long as it waits, the app has to say it, or give this back. */
    keep(tag: unknown, notification: PushedNotification) {
      if (waiting.some((one) => one.tag === tag))
        promised.set(tag, notification)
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
