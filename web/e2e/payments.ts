import type { Page } from "@playwright/test"
import { ARRIVALS, signUp } from "./customer.ts"
import type {
  IntentResponse,
  MoneyBackResponse,
  PaymentDetails,
} from "../apps/payzo/src/shared/api/generated/model"

// Payments in the place of the server's answers, for tests about how they look.

export type Change = Partial<PaymentDetails>

/** Words with numbers in them, as the app writes them: invisible signs keep each number from left to right. */
export const written = (words: string) =>
  words.replace(/\d[\d,]*(\.\d+)?/g, "\u2066$&\u2069")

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
  returned: {
    ...{ state: "returned", reason: "other", amountBack: 150_000 },
    ...{ leftAt: ago(18), backAt: ago(15) },
  },
  "returned because of an account": {
    ...{ state: "returned", reason: "accountNotUsable", amountBack: 150_000 },
    ...{ leftAt: ago(18), backAt: ago(15) },
  },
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
  // These four had arrived, and money went back later. The server goes on calling them completed.
  "partly back": {
    ...{ amount: 75_000, amountBack: 30_000, reason: "accountNotUsable" },
    ...{ leftAt: ago(4_300), backAt: ago(3), changedAt: ago(1) },
  },
  "all back": {
    ...{ amount: 75_000, amountBack: 75_000, reason: "other" },
    ...{ leftAt: ago(4_300), backAt: ago(3), changedAt: ago(1) },
  },
  "partly gone again": {
    ...{ direction: "in", amount: 123_456_789, amountBack: 23_456_750 },
    ...{ leftAt: ago(4_300), backAt: ago(3), changedAt: ago(1) },
  },
  "all gone again": {
    ...{ direction: "in", amount: 75_000, amountBack: 75_000 },
    ...{ leftAt: ago(4_300), backAt: ago(3), changedAt: ago(1) },
  },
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
 * Money of a completed payment goes back, as the server would say it: the payment stays completed and has the sum, and each part is
 * news of its own. The last part stands first in the list.
 */
export function goesBack(
  one: PaymentDetails,
  amount: number,
  parts: MoneyBackResponse[] = [],
) {
  // Later than whatever changed before, also if that was in this very millisecond.
  const now = new Date(
    Math.max(Date.now(), Date.parse(one.changedAt) + 1),
  ).toISOString()
  one.amountBack = (one.amountBack ?? 0) + amount
  one.backAt = one.changedAt = now
  one.reason = one.direction === "out" ? "accountNotUsable" : null
  const {
    id: payment,
    direction,
    person,
    currency,
    amount: paymentAmount,
  } = one
  const part = {
    id: `01938f00-0000-7000-9000-${String(parts.length + 1).padStart(12, "0")}`,
    ...{ payment, direction, person, amount, paymentAmount, currency },
    changedAt: now,
  }
  parts.unshift(part)
  return part
}

/**
 * The app asks every few seconds what has arrived. From now on it hears it from this list, as the server would say it, and from the other
 * one what went back after its payment was completed. Counts how often it has asked.
 */
export async function withArrivals(
  page: Page,
  payments: PaymentDetails[],
  parts: MoneyBackResponse[] = [],
) {
  const asked = { times: 0 }
  await page.route(ARRIVALS, async (route) => {
    const { searchParams } = new URL(route.request().url())
    const limit = Number(searchParams.get("limit"))
    const arrivals = payments
      .filter(
        ({ direction, state, amountBack }) =>
          state === "returned" ||
          (amountBack === null &&
            direction === "in" &&
            ["settled", "completed"].includes(state)),
      )
      .sort((a, b) => b.changedAt.localeCompare(a.changedAt))
      .slice(0, limit)
      .map(({ id, state, direction, person, amount, currency, changedAt }) => ({
        ...{ id, state, direction, person, amount, currency, changedAt },
      }))
    await route.fulfill({ json: { arrivals, back: parts.slice(0, limit) } })
    asked.times++
  })
  return asked
}

/** Notes what each small message says, also of those that are gone by the time somebody looks. */
export const noteMessages = (page: Page) =>
  page.addInitScript(() => {
    const said: string[] = []
    Object.assign(window, { said })
    new MutationObserver(() => {
      const text = document.querySelector("[data-slot=message]")?.textContent
      if (text && text !== said.at(-1)) said.push(text)
    }).observe(document, { subtree: true, childList: true })
  })
export const messagesOn = (page: Page) =>
  page.evaluate(() => (window as unknown as { said: string[] }).said)

/** Notes every line that is drawn in a picture, and whether all of it is on it. A receipt has one stroke: its check mark. */
export const noteDrawn = (page: Page) =>
  page.addInitScript(() => {
    const drawn: { text: string; fits: boolean }[] = []
    Object.assign(window, { drawn })
    const canvas = CanvasRenderingContext2D.prototype
    // eslint-disable-next-line @typescript-eslint/unbound-method -- it is called with its context below
    const { fillText, stroke } = canvas
    canvas.stroke = function () {
      drawn.push({ text: "✓", fits: true })
      ;(stroke as () => void).call(this)
    }
    canvas.fillText = function (text, x, y) {
      const { width } = this.measureText(text)
      const left = { left: x, right: x - width, center: x - width / 2 }[
        this.textAlign as "left"
      ]
      const { a: scale } = this.getTransform()
      drawn.push({
        text,
        fits: left >= 0 && (left + width) * scale <= this.canvas.width,
      })
      fillText.call(this, text, x, y)
    }
  })
export const drawnOn = (page: Page) =>
  page.evaluate(
    () =>
      (window as unknown as { drawn: { text: string; fits: boolean }[] }).drawn,
  )

/** Opens the page of an approval whose payment stands like this, as right after sending. */
export async function rightAfter(page: Page, change: Change) {
  await signUp(page)
  const intent = intentOf({ paymentId: idOf(0) })
  await page.route("**/payment-intents/*", (route) =>
    route.fulfill({ json: intent }),
  )
  await withPayments(page, change)
  await page.goto(`/pay/approve/${intent.id}`)
}
