import type { Page } from "@playwright/test"
import { ARRIVALS } from "./customer.ts"
import type {
  IntentResponse,
  PaymentDetails,
} from "../apps/payzo/src/shared/api/generated/model"

// Payments in the place of the server's answers, for tests about how they look.

export type Change = Partial<PaymentDetails>

const MINUTE = 60_000
/** Such as `ago(20)`, for twenty minutes ago. */
export const ago = (minutes: number) =>
  new Date(Date.now() - minutes * MINUTE).toISOString()

/** The id of the payment at this place in the list. */
export const idOf = (place: number) =>
  `01938f00-0000-7000-8000-${String(place + 1).padStart(12, "0")}`

/** As many letters as people have in their names at most, more or less. */
export const LONG_NAME = "عبد الرحمن محمد نور الدين الحسيني الهاشمي"

export const payment = (place: number, change: Change = {}): PaymentDetails => {
  const id = idOf(place)
  return {
    id,
    number: id.replaceAll("-", "").toUpperCase(),
    direction: "out",
    state: "completed",
    reason: null,
    person: "لمى حداد",
    amount: 150_000,
    currency: "SYP",
    fee: 0,
    note: null,
    account: { bank: "بنك الياسمين التجريبي", ending: "4417" },
    at: ago(20),
    changedAt: ago(20),
    leftAt: null,
    backAt: null,
    amountBack: null,
    usuallyBy: null,
    isOverdue: false,
    isReported: false,
    payer: "رامي الخطيب",
    ...change,
  }
}

/** The same payment before anybody has approved it, or right after. */
export const intentOf = (
  change: Partial<IntentResponse> = {},
): IntentResponse => {
  const { id, amount, currency, person, account, note } = payment(0)
  const period = { most: 5_000_000, left: 5_000_000, renewsAt: ago(-60) }
  return {
    ...{ id, amount, currency, fee: 0, recipient: person, from: account, note },
    ...{ expiresAt: ago(-2), paymentId: null, samePayment: null },
    sendingLimit: {
      ...{ ...period, currency, kind: "day" },
      ...{ today: period, thisMonth: period },
    },
    ...change,
  }
}

/** From now on they have accounts at so many banks. Others send money to the first one. */
export const withAccounts = (page: Page, howMany = 1) =>
  page.route("**/api/v1/linked-accounts", (route) =>
    route.fulfill({
      json: ["بنك الياسمين", "بنك الغيمة"]
        .slice(0, howMany)
        .map((bank, place) => ({
          ...{ id: idOf(place), bank, ending: "4417", name: "رامي الخطيب" },
          ...{ showsBalance: true, receives: place === 0, canReceive: true },
          isChosen: place === 0,
        })),
    }),
  )

/** The payments of one day in Activity. */
export const dayOf = (page: Page, day: string) =>
  page
    .locator("section")
    .filter({ has: page.getByRole("heading", { name: day, exact: true }) })

const refused = (reason: PaymentDetails["reason"]): Change => ({
  state: "refused",
  reason,
})

/** Every way in which a payment can stand, for the person who sees it. */
export const STATES: Record<string, Change> = {
  sending: { state: "sending" },
  checking: { state: "checking" },
  "checking for long": { state: "checking", isReported: true },
  "not enough money": refused("notEnoughMoney"),
  "over the bank's limit": refused("overBankLimit"),
  "an ended permission": refused("linkEnded"),
  "an account that takes no payments": refused("accountNotUsable"),
  "a bank that wasn't reached": refused("bankNotReached"),
  "refused without a reason": refused("other"),
  "not sent by Payzo": refused("notSentByPayzo"),
  returned: { state: "returned", leftAt: ago(18), backAt: ago(15) },
  settled: { state: "settled", leftAt: ago(18), usuallyBy: ago(-60) },
  "settled for too long": {
    state: "settled",
    at: ago(1501),
    leftAt: ago(1500),
    isOverdue: true,
    amount: 123_456_789,
  },
  completed: { note: "هدية ماما", amount: 1_234_567_890 },
  stopped: { state: "stopped" },
  received: { direction: "in", note: "شكراً", amount: 123_456_789 },
  "on its way here": { direction: "in", state: "settled" },
  "maybe on its way here": { direction: "in", state: "checking" },
  "didn't come": { direction: "in", state: "returned", backAt: ago(1) },
}

/**
 * From now on the server has these payments, the newest first, on each page and in each list. Whatever the test changes in them later
 * counts for the next question.
 */
export async function withPayments(page: Page, ...changes: Change[]) {
  const payments = changes.map((change, place) => payment(place, change))
  await page.route(/\/api\/v1\/payments(\/|\?|$)/, async (route) => {
    const request = route.request()
    if (request.method() !== "GET") return route.fallback()
    const last = new URL(request.url()).pathname.split("/").at(-1)!
    if (last === "payments")
      return route.fulfill({ json: { payments, older: null } })
    if (last === "latest")
      return route.fulfill({ json: { payments: payments.slice(0, 5) } })
    const found = payments.find(({ id }) => id === last)
    return found ? route.fulfill({ json: found }) : route.fallback()
  })
  return payments
}

/**
 * The app asks every few seconds what has arrived. From now on it hears it from this list, as the server would say it. Counts how often it
 * has asked.
 */
export async function withArrivals(page: Page, payments: PaymentDetails[]) {
  const asked = { times: 0 }
  await page.route(ARRIVALS, async (route) => {
    const { searchParams } = new URL(route.request().url())
    const arrivals = payments
      .filter(
        ({ direction, state }) =>
          state === "returned" ||
          (direction === "in" && ["settled", "completed"].includes(state)),
      )
      .sort((a, b) => b.changedAt.localeCompare(a.changedAt))
      .slice(0, Number(searchParams.get("limit")))
      .map(({ id, state, direction, person, amount, currency, changedAt }) => ({
        ...{ id, state, direction, person, amount, currency, changedAt },
      }))
    await route.fulfill({ json: { arrivals, back: [] } })
    asked.times++
  })
  return asked
}
