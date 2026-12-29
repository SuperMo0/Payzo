import { expect, type Page } from "@playwright/test"
import type { MoneyBackResponse } from "../../apps/payzo/src/shared/api/generated/model"
import { ARRIVALS, signUp, tapPin, waitUntilLocked } from "../customer.ts"
import {
  type Change,
  goesBack,
  idOf,
  messagesOn,
  noteMessages,
  payment,
  withAccounts,
  withArrivals,
  withPayments,
  written,
} from "../payments.ts"
import { message as notification, PhoneBrowser, test } from "../push.ts"
import { openAndKeep, test as release } from "../release-server.ts"

// A notification comes while the app is there. In front, the app says it itself, and otherwise the phone does. Never neither.

// Only the whole Chromium shows notifications.
test.use({ channel: "chromium" })

/** For a server that a test can switch off. */
const withServer = release.extend<{ phone: PhoneBrowser }>({
  phone: async ({ page, server }, use) =>
    use(await PhoneBrowser.of(page, server.url)),
})

const YAZAN = "يزن خوري"
const title = (page: Page) => page.getByRole("heading", { level: 1 })
/** The small message at the top of the app. */
const message = (page: Page) =>
  page.getByRole("region", { name: "الإشعارات" }).getByRole("dialog")
const padIsThere = (page: Page) =>
  expect(page.getByRole("button", { name: "5", exact: true })).toBeVisible()

/** The server gets this question, and its answer doesn't arrive before the test lets it go. */
async function holdBack(page: Page, address: string) {
  const { promise, resolve } = Promise.withResolvers<undefined>()
  const question = {
    isAsked: false,
    letGo: () => {
      resolve(undefined)
    },
  }
  await page.route(address, async (route) => {
    question.isAsked = true
    await promise
    await route.fallback()
  })
  return question
}

/** The app is open on this screen, and then money comes that it hasn't asked about yet. Gives the notification about it. */
async function moneyComes(page: Page, address: string, baseURL: string) {
  await signUp(page)
  const payments = await withPayments(page)
  const asked = await withArrivals(page, payments)
  await openAndKeep(page, `${baseURL}${address}`)
  await expect.poll(() => asked.times).toBeGreaterThan(0)
  const now = new Date().toISOString()
  const one = payment(0, {
    ...{ direction: "in", person: YAZAN, amount: 75_000 },
    ...{ at: now, changedAt: now },
  })
  payments.unshift(one)
  const pushed = notification(`${baseURL}/activity/${one.id}`, {
    title: "أموال تجريبية: وصلتك 750 ليرة",
  })
  return { one, asked, pushed }
}

test.beforeEach(async ({ page, phone }) => {
  await page.clock.install()
  await phone.set("granted")
})

test("in front, the app says at once what the notification would say, and the phone shows none", async ({
  baseURL,
  page,
  phone,
}) => {
  const { one, asked, pushed } = await moneyComes(page, "/me", baseURL!)
  const { times } = asked
  const shown = await phone.countShown()

  await phone.bring(pushed)

  await expect(message(page)).toHaveAccessibleName(YAZAN)
  expect(asked.times).toBe(times + 1) // because of the notification, and not because it was time to ask
  await message(page).tap()
  await expect(page).toHaveURL(`/activity/${one.id}`)
  // Longer than the phone waits for an answer of the app.
  await page.waitForTimeout(3_500)
  expect(await phone.countShown()).toBe(shown)

  // It comes twice, which can happen (ADR 0011). The app has said it, and says nothing more.
  await page.getByRole("link", { name: "رجوع" }).tap()
  await phone.bring(pushed)
  await page.waitForTimeout(3_500)
  expect(await phone.countShown()).toBe(shown)
  await expect(message(page)).toHaveCount(0)
})

test("while somebody types a PIN neither shows, and the app says it afterwards", async ({
  baseURL,
  page,
  phone,
}) => {
  const { pushed } = await moneyComes(page, "/me/pin", baseURL!)
  await padIsThere(page)
  const shown = await phone.countShown()

  await phone.bring(pushed)
  await page.waitForTimeout(3_500)

  expect(await phone.countShown()).toBe(shown)
  await expect(message(page)).toHaveCount(0)
  await page.locator("header").getByRole("link").tap()
  await expect(message(page)).toHaveAccessibleName(YAZAN)
  // From here on the app has said it, so the phone needn't.
  await waitUntilLocked(page)
  await expect(title(page)).toHaveText("اكتب رقمك السري لفتح بايزو")
  await page.waitForTimeout(500)
  expect(await phone.countShown()).toBe(shown)
})

const leave = (page: Page) =>
  page.evaluate(() => {
    Object.defineProperty(document, "visibilityState", { value: "hidden" })
    document.dispatchEvent(new Event("visibilitychange", { bubbles: true }))
  })

for (const [what, happens] of [
  ["the app locks", (page) => waitUntilLocked(page)],
  ["somebody leaves the app", leave],
] as [string, (page: Page) => Promise<void>][])
  test(`if ${what} while the message still waits, the phone shows the notification after all`, async ({
    baseURL,
    page,
    phone,
  }) => {
    const { pushed } = await moneyComes(page, "/me/pin", baseURL!)
    await padIsThere(page)
    const shown = await phone.countShown()
    await phone.bring(pushed)
    await page.waitForTimeout(3_500)
    expect(await phone.countShown()).toBe(shown)

    await happens(page)

    await phone.hasShown(shown + 1)
    expect(await phone.shown()).toMatchObject([
      { title: "أموال تجريبية: وصلتك 750 ليرة", tag: pushed.notification.tag },
    ])
    await expect(message(page)).toHaveCount(0)
  })

test("on Home, the app says it for money that has no row there, and the phone shows none", async ({
  baseURL,
  page,
  phone,
}) => {
  // Without an account there is no list.
  const { pushed } = await moneyComes(page, "/", baseURL!)
  const shown = await phone.countShown()

  await phone.bring(pushed)

  await expect(message(page)).toHaveAccessibleName(YAZAN)
  await page.waitForTimeout(3_500)
  expect(await phone.countShown()).toBe(shown)
})

test("if somebody leaves Home before its list has the money, the phone shows the notification after all", async ({
  baseURL,
  page,
  phone,
}) => {
  await withAccounts(page)
  const { pushed } = await moneyComes(page, "/", baseURL!)
  const shown = await phone.countShown()
  const list = await holdBack(page, "**/api/v1/payments/latest")
  await phone.bring(pushed)
  await expect.poll(() => list.isAsked).toBe(true)
  await page.waitForTimeout(3_500)
  expect(await phone.countShown()).toBe(shown)

  await leave(page)

  await phone.hasShown(shown + 1)
  list.letGo()
  await expect(message(page)).toHaveCount(0)
})

test("if somebody leaves while the app is still asking, the phone shows the notification", async ({
  baseURL,
  page,
  phone,
}) => {
  const { pushed } = await moneyComes(page, "/me", baseURL!)
  const shown = await phone.countShown()
  const answer = await holdBack(page, ARRIVALS)
  await phone.bring(pushed)
  await expect.poll(() => answer.isAsked).toBe(true)

  await leave(page)
  answer.letGo()

  await phone.hasShown(shown + 1)
  await expect(message(page)).toHaveCount(0)
})

withServer(
  "if the app can't load its own message, the phone shows the notification after all",
  async ({ page, phone, server }) => {
    const { pushed } = await moneyComes(page, "/me", server.url)
    server.reachable = false

    await phone.deliver(pushed)

    await expect(message(page)).toHaveCount(0)
  },
)

test("a locked app leaves it to the phone", async ({
  baseURL,
  page,
  phone,
}) => {
  const { pushed } = await moneyComes(page, "/me", baseURL!)
  await waitUntilLocked(page)
  await expect(title(page)).toHaveText("اكتب رقمك السري لفتح بايزو")

  await phone.deliver(pushed)

  await expect(page.locator("body")).not.toContainText(YAZAN)
  await tapPin(page)
  await expect(title(page)).toHaveText("ملفي")
})

test("an app in the background leaves it to the phone", async ({
  baseURL,
  page,
  phone,
}) => {
  const { asked, pushed } = await moneyComes(page, "/me", baseURL!)
  // Every window of a test is in front, so the browser says something else here.
  await phone.countShown()
  await phone.worker.evaluate(() => {
    const { WindowClient } = globalThis as unknown as {
      WindowClient: { prototype: object }
    }
    Object.defineProperty(WindowClient.prototype, "visibilityState", {
      value: "hidden",
    })
  })
  const { times } = asked

  await phone.deliver(pushed)

  expect(asked.times).toBe(times)
})

test("a closed app leaves it to the phone", async ({
  baseURL,
  page,
  phone,
}) => {
  const { pushed } = await moneyComes(page, "/me", baseURL!)
  await phone.countShown()
  await page.goto("about:blank")

  await phone.deliver(pushed)
})

test("an app that doesn't answer in time leaves it to the phone", async ({
  baseURL,
  page,
  phone,
}) => {
  await page.addInitScript(() => {
    navigator.serviceWorker.addEventListener("message", (event) => {
      event.stopImmediatePropagation()
    })
  })
  const { pushed } = await moneyComes(page, "/me", baseURL!)

  await phone.deliver(pushed)
})

test("a browser that wants to see every notification gets it, also while the app is in front", async ({
  baseURL,
  page,
  phone,
}) => {
  const { pushed } = await moneyComes(page, "/me", baseURL!)
  await phone.countShown()
  // Firefox and older versions of Safari don't have this.
  await phone.worker.evaluate(() => {
    const { WorkerNavigator } = globalThis as unknown as {
      WorkerNavigator: { prototype: object }
    }
    Reflect.deleteProperty(WorkerNavigator.prototype, "userAgentData")
  })

  await phone.deliver(pushed)

  await page.clock.fastForward(15_000)
  await expect(message(page)).toHaveAccessibleName(YAZAN)
})

test("whoever taps a notification sees the money come, also after unlocking the app for it", async ({
  baseURL,
  page,
  phone,
}) => {
  await page.addInitScript(() => {
    const moved: (string | null)[] = []
    Object.assign(window, { moved })
    // eslint-disable-next-line @typescript-eslint/unbound-method -- it is called with its element below
    const { animate } = Element.prototype
    Element.prototype.animate = function (this: Element, ...how) {
      moved.push(this.getAttribute("data-part"))
      return animate.apply(this, how)
    }
  })
  const moved = () =>
    page.evaluate(() => (window as unknown as { moved: string[] }).moved)
  const { pushed } = await moneyComes(page, "/me", baseURL!)
  await waitUntilLocked(page)
  await phone.deliver(pushed)

  await phone.tapNotification()
  await tapPin(page)

  await expect(title(page)).toContainText("وصلتك من")
  await expect.poll(moved).toContain("money")
})

/**
 * The app is open on this screen, for somebody who has sent Yazan 750 lira, which arrived long ago. Each part that comes back gives the
 * notification about it, which has a tag of its own.
 */
async function partsComeBack(
  page: Page,
  address: string,
  baseURL: string,
  change: Change = {},
) {
  await signUp(page)
  const [one] = await withPayments(page, {
    ...{ person: YAZAN, amount: 75_000 },
    ...change,
  })
  const parts: MoneyBackResponse[] = []
  const asked = await withArrivals(page, [one!], parts)
  await openAndKeep(page, `${baseURL}${address}`)
  await expect.poll(() => asked.times).toBeGreaterThan(0)
  const pushed = (part: string, lira: string) =>
    notification(`${baseURL}/activity/${one!.id}`, {
      title: `أموال تجريبية: عادت إليك ${lira} ليرة`,
      body: "كنت قد أرسلت 750 ليرة إلى يزن خوري. هذا جزء منها، وهو في حسابك من جديد.",
      tag: `back-${part}`,
    })
  return {
    one: one!,
    asked,
    pushed,
    comesBack: (lira: number) =>
      pushed(goesBack(one!, lira * 100, parts).id, String(lira)),
  }
}

test("in front, the app says what came back of a payment, each part once, and the phone shows none", async ({
  baseURL,
  page,
  phone,
}) => {
  const { comesBack } = await partsComeBack(page, "/me", baseURL!)
  const shown = await phone.countShown()

  const first = comesBack(300)
  await phone.bring(first)
  await expect(message(page)).toContainText(
    written("عادت إليك، من أصل 750 ليرة"),
  )
  await expect(message(page)).toContainText("300 ل.س")

  // The second one is about the same payment, and news all the same.
  await phone.bring(comesBack(100))
  await expect(message(page)).toContainText("100 ل.س")
  await expect(message(page)).toContainText("وحركة أخرى")

  await message(page).getByRole("button", { name: "إغلاق" }).tap()
  await phone.bring(first) // it comes twice (ADR 0011)
  // Longer than the phone waits for an answer of the app.
  await page.waitForTimeout(3_500)
  expect(await phone.countShown()).toBe(shown)
  await expect(message(page)).toHaveCount(0)
})

test("a notification that all of it has arrived isn't shown any more once a part has gone back", async ({
  baseURL,
  page,
  phone,
}) => {
  const { one, comesBack } = await partsComeBack(page, "/me", baseURL!, {
    direction: "in",
  })
  const shown = await phone.countShown()
  comesBack(300)

  // It was on its way for long. The server had sent it before the part went back.
  await phone.bring(
    notification(`${baseURL}/activity/${one.id}`, {
      title: "أموال تجريبية: وصلتك 750 ليرة",
    }),
  )

  await expect(message(page)).toContainText("300 ل.س") // the newer news of the same payment
  // Longer than the phone waits for an answer of the app.
  await page.waitForTimeout(3_500)
  expect(await phone.countShown()).toBe(shown)
})

test("a part that the app doesn't find in the server's answer is left to the phone, also if the payment is there", async ({
  baseURL,
  page,
  phone,
}) => {
  const { pushed } = await partsComeBack(page, "/me", baseURL!, {
    direction: "in",
  })

  await phone.deliver(pushed("01938f00-0000-7000-9000-000000000099", "300"))

  expect(await phone.shown()).toMatchObject([
    { title: "أموال تجريبية: عادت إليك 300 ليرة" },
  ])
  await expect(message(page)).toHaveCount(0)
})

test("if the app locks while two parts of one payment still wait, the phone shows both after all", async ({
  baseURL,
  page,
  phone,
}) => {
  const { asked, comesBack } = await partsComeBack(page, "/me/pin", baseURL!)
  await padIsThere(page)
  const shown = await phone.countShown()
  const parts: ReturnType<typeof comesBack>[] = []
  for (const lira of [300, 100]) {
    // One after the other: the app knows of the first one when the second comes.
    const { times } = asked
    parts.push(comesBack(lira))
    await phone.bring(parts.at(-1))
    await expect.poll(() => asked.times).toBeGreaterThan(times)
  }
  await page.waitForTimeout(3_500)
  expect(await phone.countShown()).toBe(shown)
  await expect(message(page)).toHaveCount(0)

  await waitUntilLocked(page)

  await phone.hasShown(shown + 2)
  const tags = (await phone.shown()).map(({ tag }) => tag)
  expect(tags.toSorted()).toEqual(
    parts.map(({ notification }) => notification.tag).toSorted(),
  )
})

test("two parts that come back while the app is closed are told by the phone, and not once more by the app when it opens", async ({
  baseURL,
  page,
  phone,
}) => {
  const { asked, comesBack } = await partsComeBack(
    page,
    "/me/notifications",
    baseURL!,
  )
  // While they are off on this phone, the app takes away what it still shows.
  const here = page.getByRole("switch", { name: "إشعارات بايزو" })
  await here.tap()
  await expect(here).toBeChecked()
  await phone.countShown()
  await page.goto("about:blank")

  for (const lira of [300, 100]) await phone.deliver(comesBack(lira))

  const { times } = asked
  await noteMessages(page)
  await page.goto(`${baseURL!}/me`)
  await expect.poll(() => asked.times).toBe(times + 1) // and this answer has both
  expect(await phone.shown()).toHaveLength(2) // none has taken the place of the other
  // The first thing that the app says is the next part.
  comesBack(50)
  await page.clock.fastForward(15_000)
  await expect(message(page)).toContainText("50 ل.س")
  await expect(message(page)).not.toContainText("أخرى")
  expect((await messagesOn(page)).join()).not.toMatch(/[13]00/)
  expect(await phone.shown()).toHaveLength(2)

  // A tap leads to the page, which has the sum.
  await phone.tapNotification()
  await expect(page).toHaveURL(`/activity/${idOf(0)}`)
  await expect(title(page)).toHaveText(written("عادت إليك 450 ليرة"))
})
