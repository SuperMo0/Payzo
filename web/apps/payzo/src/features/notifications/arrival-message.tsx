import { amountText, inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { LookProvider } from "@payzo/ui/look-provider"
import { closeMoney, showMoney, Toaster } from "@payzo/ui/toast"
import type { RegisteredRouter } from "@tanstack/react-router"
import i18next from "i18next"
import { ArrowDownLeft, Clock, Undo2 } from "lucide-react"
import { StrictMode } from "react"
import { flushSync } from "react-dom"
import { createRoot, type Root } from "react-dom/client"
import { useMoney } from "@/shared/money"
import { recordError } from "@/shared/telemetry/record-error"
import "./arrival-words"
import { isReplaced, type News } from "./news"

/*
 * The small message about money that arrives or goes back while somebody looks at something else. Its file comes with the first news. It is
 * a small app beside the real one, so that no first screen has to make room for it.
 */

const signOf = (kind: News["kind"]) =>
  kind === "received" ? ArrowDownLeft : kind === "coming" ? Clock : Undo2

let app: { root: Root; place: HTMLElement } | undefined
/** What the message is about now, the newest first. */
let shown: News[] = []
/** There can be more than these. */
let hasMore = false

/** Puts the place for the message into the page. */
export function begin() {
  const place = document.createElement("div")
  document.body.append(place)
  const root = createRoot(place, {
    onCaughtError: (error) => {
      recordError(error)
    },
    onUncaughtError: (error) => {
      recordError(error)
    },
  })
  app = { root, place }
  // At once, because it only hears of messages that come after it.
  flushSync(() => {
    root.render(
      <StrictMode>
        <LookProvider>
          <Toaster isSaidElsewhere />
        </LookProvider>
      </StrictMode>,
    )
  })
}

/** Says it, together with what still stands there. A tap leads to the page of the payment, or to the list if there are several. */
export function show(news: News[], isMore: boolean, router: RegisteredRouter) {
  // One that was on its way, and is there now, is still one payment.
  shown = [...news, ...shown.filter((one) => !isReplaced(one, news))]
  hasMore ||= isMore
  const { kind, payment, person, amount, paymentAmount } = shown[0]!
  const others = shown.length - 1
  /** Two parts of one payment are two pieces of news, and stand on the same page. */
  const isOnePayment = shown.every((one) => one.payment === payment)
  const look = useLook.getState()
  showMoney({
    icon: signOf(kind),
    isHere: kind === "received",
    person,
    says: i18next.t(`arrival.${kind}`, {
      of: amountText(paymentAmount, look),
    }),
    more: hasMore
      ? i18next.t("arrival.manyOthers")
      : others > 0
        ? i18next.t("arrival.others", {
            count: others,
            number: inDigits(String(others), look),
          })
        : undefined,
    // For as long as it is there, it lies over the one that every screen has.
    note: useMoney.getState().isTest ? i18next.t("arrival.test") : undefined,
    amount,
    flow: kind === "received" || kind === "coming" ? "in" : undefined,
    href: isOnePayment ? `/activity/${payment}` : "/activity",
    onOpen: () =>
      void (isOnePayment
        ? router.navigate({
            to: "/activity/$payment",
            params: { payment },
            state: { arrives: true },
          })
        : router.navigate({ to: "/activity" })),
    onClose: forget,
  })
}

function forget() {
  shown = []
  hasMore = false
}

export const isShown = () => shown.length > 0

export const close = () => {
  if (isShown()) closeMoney()
}

/** At once, and with everything that it said. */
export function remove() {
  app?.root.unmount()
  app?.place.remove()
  app = undefined
  forget()
}
