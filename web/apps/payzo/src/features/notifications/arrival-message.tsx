import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { LookProvider } from "@payzo/ui/look-provider"
import { closeMoney, showMoney, Toaster } from "@payzo/ui/toast"
import type { RegisteredRouter } from "@tanstack/react-router"
import i18next from "i18next"
import { ArrowDownLeft, Clock, Undo2 } from "lucide-react"
import { StrictMode } from "react"
import { createRoot, type Root } from "react-dom/client"
import type { ArrivalResponse } from "@/shared/api/generated/model"
import { useMoney } from "@/shared/money"
import { recordError } from "@/shared/telemetry/record-error"
import { kindOfArrival } from "./arrival-words"

/*
 * The small message about money that arrives while somebody looks at something else. Its file comes with the first such payment. It is
 * a small app beside the real one, so that no first screen has to make room for it.
 */

const signOf = (kind: ReturnType<typeof kindOfArrival>) =>
  kind === "received" ? ArrowDownLeft : kind === "coming" ? Clock : Undo2

let app: { root: Root; place: HTMLElement } | undefined
/** What the message is about now, the newest first. */
let shown: ArrivalResponse[] = []

/** Screen readers only say what appears in a place that they have known for a moment. */
const KNOWN_AFTER_MS = 200

/** Puts the place for the message into the page. Wait for it before the first one. */
export async function begin() {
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
  root.render(
    <StrictMode>
      <LookProvider>
        <Toaster />
      </LookProvider>
    </StrictMode>,
  )
  await new Promise((known) => setTimeout(known, KNOWN_AFTER_MS))
}

/** Says it, together with what still stands there. A tap leads to the page of the payment, or to the list if there are several. */
export function show(
  news: ArrivalResponse[],
  isMore: boolean,
  router: RegisteredRouter,
) {
  shown = [...news, ...shown]
  const newest = shown[0]!
  const kind = kindOfArrival(newest)
  const { id, person, amount } = newest
  const others = shown.length - 1
  showMoney({
    icon: signOf(kind),
    isHere: kind === "received",
    person,
    says: i18next.t(`arrival.${kind}`),
    more: isMore
      ? i18next.t("arrival.manyOthers")
      : others > 0
        ? i18next.t("arrival.others", {
            count: others,
            number: inDigits(String(others), useLook.getState()),
          })
        : undefined,
    // For as long as it is there, it lies over the one that every screen has.
    note: useMoney.getState().isTest ? i18next.t("arrival.test") : undefined,
    amount,
    flow: kind === "received" || kind === "coming" ? "in" : undefined,
    href: others > 0 ? "/activity" : `/activity/${id}`,
    onOpen: () =>
      void (others > 0
        ? router.navigate({ to: "/activity" })
        : router.navigate({
            to: "/activity/$payment",
            params: { payment: id },
            state: { arrives: true },
          })),
    onClose: () => {
      shown = []
    },
  })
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
  shown = []
}
