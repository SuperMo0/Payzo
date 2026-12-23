import { expect, type Page } from "@playwright/test"
import { expectOneSignal } from "../accessibility.ts"
import { test } from "../customer.ts"

const BALANCE = "**/api/v1/linked-accounts/*/balance"
const JASMINE = "بنك الياسمين"
const ORANGE = "بنك النارنج"

const link = (page: Page, name: string) => page.getByRole("link", { name })
const button = (page: Page, name: string) => page.getByRole("button", { name })
const amounts = (page: Page) => page.locator("[data-slot=amount]")
const scan = (page: Page) => page.getByRole("navigation").locator("[data-ring]")
/** A panel by its title. */
const panel = (page: Page, name: string) =>
  page
    .locator("[data-slot=card]")
    .filter({ has: page.getByRole("heading", { name }) })

/** Answers for the server: these banks, with a balance in hundredths each, or none that the bank shows. */
async function withAccounts(page: Page, ...banks: [string, number?][]) {
  const idOf = (i: number) => `01938f00-0000-7000-8000-00000000000${i}`
  await page.route("**/api/v1/linked-accounts", (route) =>
    route.fulfill({
      json: banks.map(([bank, balance], i) => ({
        id: idOf(i),
        bank,
        ending: `073${i}`,
        showsBalance: balance !== undefined,
        receives: i === 0,
      })),
    }),
  )
  await page.route(BALANCE, (route) => {
    const i = banks.findIndex((_, i) => route.request().url().includes(idOf(i)))
    return route.fulfill({ json: { amount: banks[i]![1], currency: "SYP" } })
  })
  await page.route("**/api/v1/me", (route) =>
    route.fulfill({ json: { phone: "+963••••••858", name: "رامي الخطيب" } }),
  )
}

test("Home greets by name, shows what is in the bank, and leads to sending and receiving", async ({
  page,
}) => {
  await withAccounts(page, [JASMINE, 4_825_000])
  await page.goto("/")

  await expect(page.getByRole("heading", { level: 1 })).toHaveText(
    "أهلاً رامي الخطيب",
  )
  await expect(amounts(page)).toHaveText(["48,250 ل.س"])
  await expect(page.getByText("رصيدك في بنك الياسمين، الآن")).toBeVisible()
  await expect(panel(page, "آخر الحركات")).toContainText("لا توجد حركات بعد")
  await expect(panel(page, "حساباتك الأخرى")).toBeHidden()
  await expectOneSignal(page)

  await link(page, "إرسال").tap()
  await expect(page).toHaveURL("/pay")
  await link(page, "الرئيسية").tap()
  await link(page, "استلام").tap()
  await expect(page).toHaveURL("/receive")
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("استلام")
})

test("of several accounts one is large, the others are rows, and nothing adds them up", async ({
  page,
}) => {
  await withAccounts(
    page,
    [JASMINE, 4_825_000],
    [ORANGE, 1_240_050],
    ["بنك الغيمة"],
  )
  await page.goto("/")

  const others = panel(page, "حساباتك الأخرى").getByRole("listitem")
  await expect(others).toHaveText([
    /^بنك النارنج.*ينتهي بـ 0731.*12,400\.50 ل\.س$/,
    /^بنك الغيمة.*ينتهي بـ 0732بنكك لا يعرض لنا رصيدك$/,
  ])
  await expect(amounts(page)).toHaveText(["48,250 ل.س", "12,400.50 ل.س"])

  // One tap hides them all.
  await button(page, "أخفِ الرصيد").tap()
  await expect(amounts(page)).toHaveCount(0)
  await expect(page.getByRole("img", { name: "الرصيد مخفي" })).toHaveCount(2)
})

test("a row is as high while its bank is asked as with the answer", async ({
  page,
}) => {
  await withAccounts(page, [JASMINE, 4_825_000], [ORANGE, 1_240_050])
  let answer = () => {}
  const wait = new Promise<void>((resolve) => (answer = resolve))
  await page.route(BALANCE, async (route) => {
    await wait
    await route.fallback()
  })
  await page.emulateMedia({ reducedMotion: "reduce" })
  await page.goto("/")
  const places = () =>
    Promise.all(
      [
        link(page, "إرسال"),
        page.getByText("ينتهي بـ 0731"),
        page.getByRole("heading", { name: "آخر الحركات" }),
      ].map(async (it) => {
        const { y, height } = (await it.boundingBox())!
        return [y, height]
      }),
    )
  await expect(page.getByRole("heading", { name: "آخر الحركات" })).toBeVisible()
  const before = await places()

  answer()

  await expect(amounts(page)).toHaveCount(2)
  expect(await places()).toEqual(before)
})

test("a number from before is never called the one from now", async ({
  page,
}) => {
  await page.clock.install()
  await withAccounts(page, [JASMINE, 4_825_000], [ORANGE, 1_240_050])
  await page.goto("/")
  const now = page.getByText("رصيدك في بنك الياسمين، الآن")
  await expect(now).toBeVisible()

  await page.clock.fastForward("01:01")
  await expect(now).toBeHidden()
  await expect(page.getByText("رصيدك في بنك الياسمين")).toBeVisible()

  // Without internet nobody can say what is there now.
  await page.context().setOffline(true)
  await expect(page.getByText("لا نعرف رصيدك الآن")).toBeVisible()
  await expect(amounts(page)).toHaveCount(0)
  await expect(panel(page, "حساباتك الأخرى")).toContainText("لا نعرف")
  await expect(link(page, "استلام")).toBeVisible()
})

test("on the smallest phone, the first two payments and the messages are clear of Scan", async ({
  page,
}) => {
  await page.setViewportSize({ width: 320, height: 568 })
  await withAccounts(page, [JASMINE, 4_825_000])
  await page.goto("/")
  await expect(amounts(page)).toBeVisible()
  const ball = (await scan(page).boundingBox())!

  // There are no payments yet. Their rows begin where the one stands that says so, and each is this high.
  const row = panel(page, "آخر الحركات").getByRole("listitem").locator("> div")
  const { y } = (await row.boundingBox())!
  const height = await row.evaluate((it) =>
    parseFloat(getComputedStyle(it).minHeight),
  )
  expect(height).toBeGreaterThan(50)
  expect(y + 2 * height).toBeLessThan(ball.y)

  await page.context().setOffline(true)
  const message = page.getByText("أنت غير متصل بالإنترنت").locator("..")
  await expect(message).toBeVisible()
  const { y: top, height: high } = (await message.boundingBox())!
  expect(top + high).toBeLessThan(ball.y - 4)
})

for (const theme of ["light", "dark"] as const)
  for (const pixels of [1.5, 2, 2.625, 3])
    test.describe(`with ${pixels} pixels to one, ${theme}`, () => {
      test.use({ deviceScaleFactor: pixels, colorScheme: theme })

      /** The colour of this narrow strip of the screen, and how much any point in it differs from that, of 255. */
      async function colourOf(
        page: Page,
        clip: { x: number; y: number; height: number },
      ) {
        const picture = await page.screenshot({ clip: { ...clip, width: 2 } })
        return page.evaluate(async (picture) => {
          const image = new Image()
          image.src = `data:image/png;base64,${picture}`
          await image.decode()
          const canvas = new OffscreenCanvas(image.width, image.height)
          const context = canvas.getContext("2d")!
          context.drawImage(image, 0, 0)
          const { data } = context.getImageData(0, 0, image.width, image.height)
          let spread = 0
          for (const [i, value] of data.entries())
            spread = Math.max(spread, Math.abs(value - data[i % 4]!))
          return { colour: [...data.slice(0, 3)], spread }
        }, picture.toString("base64"))
      }

      test("no line crosses the bar, or the place in which Scan sits", async ({
        page,
      }) => {
        await page.goto("/")
        await expect(scan(page)).toBeVisible()
        const { x, y, width, height } = (await scan(page).boundingBox())!

        // Straight down beside the ball, from above the bar to the rim of the place.
        const gap = await colourOf(page, { x: x - 4, y, height: height / 2 })
        // The bar itself, between Scan and the sign beside it, from below its edge to the bottom.
        const bar = await colourOf(page, {
          x: x + width / 2 + 52,
          y: y + height / 2,
          height: 66,
        })

        // Chrome itself lets a plain ground vary by one.
        expect(gap.spread).toBeLessThan(3)
        expect(bar.spread).toBeLessThan(3)
        expect(bar.colour).not.toEqual(gap.colour)
      })
    })
