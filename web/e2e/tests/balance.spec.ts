import { expect, type Page } from "@playwright/test"
import {
  expectAccessible,
  expectFits,
  expectOneSignal,
  LOOKS,
} from "../accessibility.ts"
import { linkOnScreen, test } from "../customer.ts"

const BALANCE = "**/api/v1/linked-accounts/*/balance"

const shown = (page: Page) => page.getByText("250,000 ل.س")
const button = (page: Page, name: string) => page.getByRole("button", { name })

/** Answers in the place of the server. */
const refuse = (page: Page, status: number, type: string, headers = {}) =>
  page.route(BALANCE, (route) =>
    route.fulfill({
      status,
      headers,
      contentType: "application/problem+json",
      json: { type: `/problems/${type}`, title: "No", status },
    }),
  )

/** As if the person had looked at something else for a moment. */
const comeBack = (page: Page) =>
  page.evaluate(() => window.dispatchEvent(new Event("visibilitychange")))

test("the balance comes from the bank, and stays hidden for whoever hides it", async ({
  page,
}) => {
  let asked = 0
  page.on("request", (request) => {
    if (request.url().endsWith("/balance")) asked++
  })
  await page.goto("/")
  await linkOnScreen(page)
  await expect(shown(page)).toBeVisible()

  await button(page, "أخفِ الرصيد").tap()
  await expect(page.getByRole("img", { name: "الرصيد مخفي" })).toBeVisible()
  await expect(shown(page)).toBeHidden()

  // Still so the next time the app opens. And while nobody sees it, the bank isn't asked.
  asked = 0
  await page.reload()
  await expect(page.getByRole("img", { name: "الرصيد مخفي" })).toBeVisible()
  await comeBack(page)
  await page.getByRole("link", { name: "ملفي" }).tap()
  await page.getByRole("link", { name: "الرئيسية" }).tap()
  await expect(button(page, "أظهر الرصيد")).toBeVisible()
  expect(asked).toBe(0)

  await button(page, "أظهر الرصيد").tap()
  await expect(shown(page)).toBeVisible()
  expect(asked).toBe(1)

  const kept = await page.evaluate(async () => {
    const answers = []
    for (const name of await caches.keys()) {
      const cache = await caches.open(name)
      for (const request of await cache.keys()) answers.push(request.url)
    }
    return JSON.stringify([
      answers,
      Object.entries(localStorage),
      Object.entries(sessionStorage),
      document.cookie,
    ])
  })
  expect(kept).toContain("payzo.preferences") // so this looks in the right places
  expect(kept).toContain("/assets/")
  expect(kept).not.toMatch(/250,?000|\/api\//)
})

test("a bank that doesn't answer is said so, and no older number stays", async ({
  page,
}) => {
  await page.goto("/")
  await linkOnScreen(page)
  await expect(shown(page)).toBeVisible()

  await refuse(page, 424, "bank-silent")
  await comeBack(page)
  const problem = page.getByRole("alert")
  await expect(problem).toContainText("البنك لا يجيب الآن")
  await expect(shown(page)).toBeHidden()

  await problem.getByRole("button", { name: "حاول مرة أخرى" }).tap()
  await expect(problem).toContainText("البنك لا يجيب الآن")
  await page.unroute(BALANCE)
  await problem.getByRole("button", { name: "حاول مرة أخرى" }).tap()
  await expect(shown(page)).toBeVisible()
  await expect(problem).toBeHidden()
})

test("a balance from more than a minute ago is gone while the bank is asked again", async ({
  page,
}) => {
  await page.clock.install()
  await page.goto("/")
  await linkOnScreen(page)
  await expect(shown(page)).toBeVisible()
  const answers: (() => void)[] = []
  await page.route(BALANCE, async (route) => {
    await new Promise<void>((resolve) => answers.push(resolve))
    await route.continue()
  })

  await comeBack(page)
  await expect.poll(() => answers.length).toBe(1)
  await expect(shown(page)).toBeVisible() // that was only a moment
  const answered = page.waitForResponse(BALANCE)
  answers[0]?.()
  await answered

  await page.clock.fastForward("01:01")
  await comeBack(page)
  await expect.poll(() => answers.length).toBe(2)
  await expect(shown(page)).toBeHidden()
  answers[1]?.()
  await expect(shown(page)).toBeVisible()
})

test("whoever asks too often reads when it works again", async ({ page }) => {
  await page.goto("/")
  await linkOnScreen(page)
  await refuse(page, 429, "too-many-balances", { "Retry-After": "100" })
  await page.reload()

  await expect(page.getByRole("alert")).toContainText(
    "حاول مرة أخرى بعد دقيقتين.",
  )
})

test("when the bank's permission has ended, the way back is one tap", async ({
  page,
}) => {
  await page.goto("/")
  await linkOnScreen(page)
  await refuse(page, 409, "link-ended")
  await page.reload()

  const problem = page.getByRole("alert")
  await expect(problem).toContainText("انتهت موافقتك في البنك")
  await problem.getByRole("link", { name: "اربط حسابي من جديد" }).tap()

  await expect(
    page.getByRole("heading", { name: "اختر بنكك", level: 1 }),
  ).toBeVisible()
})

test("a bank that shows no balances is said so, and isn't asked", async ({
  page,
}) => {
  const asked: string[] = []
  page.on("request", (request) => asked.push(request.url()))
  await page.goto("/")

  await linkOnScreen(page, "بنك الغيمة التجريبي")

  await expect(page.getByText("بنكك لا يعرض لنا رصيدك")).toBeVisible()
  await expect(button(page, "أخفِ الرصيد")).toBeHidden() // there is nothing to hide
  expect(asked.filter((url) => url.endsWith("/balance"))).toEqual([])
})

test("without a bank, paying and scanning lead to linking one", async ({
  page,
}) => {
  for (const [path, later] of [
    ["/pay", "دفعت لهم من قبل"],
    ["/pay/phone", "رقم سوري يبدأ بـ 09"],
    ["/scan", "وجّه الكاميرا إلى رمز بايزو."],
  ] as const) {
    await page.goto(path)
    await expect(
      page.getByRole("heading", { name: "اربط حسابك أولاً" }),
    ).toBeVisible()
    await expect(page.getByText(later)).toBeHidden()
  }
  await page.getByRole("link", { name: "اربط حسابي" }).tap()
  await expect(page).toHaveURL("/link")

  await page.goto("/")
  await linkOnScreen(page)
  await page.getByRole("link", { name: "الدفع" }).tap()
  await expect(page.getByText("دفعت لهم من قبل")).toBeVisible()
})

for (const look of LOOKS)
  test(`every state of a balance is accessible and fits: ${look.language}, ${look.theme}`, async ({
    page,
  }) => {
    // A small, cheap phone.
    await page.setViewportSize({ width: 360, height: 640 })
    await page.addInitScript((settings) => {
      localStorage.setItem("payzo.preferences", settings)
    }, JSON.stringify(look))
    const accounts = (...shows: boolean[]) =>
      page.route("**/api/v1/linked-accounts", (route) =>
        route.fulfill({
          json: shows.map((showsBalance, i) => ({
            id: `01938f00-0000-7000-8000-00000000000${i}`,
            bank: "بنك له اسم طويل جداً لا يتسع له السطر في هاتف صغير",
            ending: "0739",
            name: "Salma",
            showsBalance,
            receives: i === 0,
            canReceive: true,
            isChosen: i === 0,
          })),
        }),
      )
    const states = [
      () =>
        page.route(BALANCE, (route) =>
          route.fulfill({
            json: { amount: -123_456_789_012, currency: "SYP" },
          }),
        ),
      () => refuse(page, 424, "bank-silent"),
      () => refuse(page, 409, "link-ended"),
      () => refuse(page, 429, "too-many-balances"),
    ]
    for (const shows of [
      [true, true],
      [true, false],
    ])
      for (const state of states) {
        await page.unrouteAll()
        await accounts(...shows)
        await state()
        await page.goto("/")
        await expect(
          page.locator("[data-slot=amount], [role=alert]"),
        ).toHaveCount(shows.filter(Boolean).length)
        await expectOneSignal(page)
        await expectAccessible(page)
        await expectFits(page)
      }
  })
