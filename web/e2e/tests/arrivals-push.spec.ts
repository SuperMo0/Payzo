import { expect, type Page } from "@playwright/test"
import { signUp, tapPin, waitUntilLocked } from "../customer.ts"
import { payment, withArrivals, withPayments } from "../payments.ts"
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
  page.getByRole("region", { name: "التنبيهات" }).getByRole("dialog")
const padIsThere = (page: Page) =>
  expect(page.getByRole("button", { name: "5", exact: true })).toBeVisible()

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

for (const [what, happens] of [
  ["the app locks", (page) => waitUntilLocked(page)],
  [
    "somebody leaves the app",
    (page) =>
      page.evaluate(() => {
        Object.defineProperty(document, "visibilityState", { value: "hidden" })
        document.dispatchEvent(new Event("visibilitychange", { bubbles: true }))
      }),
  ],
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
