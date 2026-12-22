import { expect, type Page } from "@playwright/test"
import {
  expectAccessible,
  expectFits,
  expectFocusInSight,
  expectOneSignal,
  LOOKS,
} from "../accessibility.ts"
import { linkOnScreen, refuse, tapPin, test } from "../customer.ts"
import { addFaceId } from "../passkeys.ts"

const JASMINE = "بنك الياسمين التجريبي"
const CLOUD = "بنك الغيمة التجريبي"
const RECEIVES = "لاستلام المال"

const ACCOUNTS = "**/api/v1/linked-accounts"
const REMOVALS = "**/api/v1/account-removals"

const title = (page: Page) => page.getByRole("heading", { level: 1 })
const rows = (page: Page) => page.getByRole("main").getByRole("listitem")
const link = (page: Page, name: string) => page.getByRole("link", { name })
const button = (page: Page, name: string) => page.getByRole("button", { name })
const PIN_WANTED = "اكتب رقمك السري"

/** From Me, the screen of one account. */
async function openAccount(page: Page, bank: string) {
  await page.goto("/me")
  await link(page, bank).tap()
  await expect(title(page)).toHaveText(bank)
}

test("whoever removes the last account can link one again", async ({
  page,
}) => {
  await page.goto("/")
  await linkOnScreen(page)
  await openAccount(page, JASMINE)
  await expect(page.getByText("لا حساب آخر لك هنا")).toBeVisible()
  await expect(button(page, "استلم المال هنا")).toBeHidden()

  await expect(button(page, "إزالة الحساب")).toHaveAccessibleDescription(
    /^بعد ذلك لا يستطيع بايزو أن يرى هذا الحساب/,
  )
  await button(page, "إزالة الحساب").tap()
  await expect(title(page)).toHaveText(PIN_WANTED)
  await expect(page.getByText(`لإزالة ${JASMINE}`)).toBeVisible()
  await tapPin(page)

  await expect(title(page)).toHaveText("أُزيل الحساب")
  await expect(page.getByRole("main")).toBeFocused()
  await link(page, "العودة إلى ملفي").tap()
  await expect(link(page, "اربط حسابي")).toBeVisible()
  await expect(link(page, JASMINE)).toBeHidden()
  await page.goto("/pay")
  await expect(title(page)).toBeVisible()
  await expect(link(page, "اربط حسابي")).toBeVisible()
})

test("a wrong PIN changes nothing, and Face ID works too", async ({ page }) => {
  const phone = await addFaceId(page)
  await page.goto("/")
  await linkOnScreen(page)
  await linkOnScreen(page, CLOUD)
  await openAccount(page, CLOUD)
  await expect(
    page.getByText(`يصل ما يُرسل إليك إلى ${JASMINE}، حساب ينتهي بـ `),
  ).toBeVisible()
  await button(page, "استلم المال هنا").tap()
  await tapPin(page, "135790")
  await expect(page.getByRole("alert")).toHaveText(
    "الرقم السري غير صحيح. حاول مرة أخرى.",
  )
  await page.goto("/me")
  await expect(link(page, JASMINE)).toContainText(RECEIVES)

  await page.goto("/me/face-id")
  await button(page, "تفعيل").tap()
  await tapPin(page)
  await link(page, CLOUD).tap()
  await button(page, "استلم المال هنا").tap()
  await expect(title(page)).toHaveText(/^لاستلام المال في بنك الغيمة/)
  await phone.seesOwner(false)
  await button(page, "استخدم بصمة الوجه أو الإصبع").tap()
  await expect(page.getByRole("alert")).toBeVisible()
  await phone.seesOwner(true)
  await button(page, "استخدم بصمة الوجه أو الإصبع").tap()

  await expect(title(page)).toHaveText("تغيّر حساب استلام المال")
  await link(page, "العودة إلى ملفي").tap()
  await expect(link(page, CLOUD)).toContainText(RECEIVES)
  await expect(link(page, JASMINE)).not.toContainText(RECEIVES)

  // The same for removing the account in which money arrives now, with another one in its place.
  await link(page, CLOUD).tap()
  await button(page, "إزالة الحساب").tap()
  await expect(title(page)).toHaveText("أين تستلم المال بعد ذلك؟")
  await button(page, JASMINE).tap()
  await button(page, "استخدم بصمة الوجه أو الإصبع").tap()
  await expect(title(page)).toHaveText("أُزيل الحساب")
})

test("when the answer to a removal gets lost, another try finds out that it worked", async ({
  page,
}) => {
  await page.goto("/")
  await linkOnScreen(page)
  await openAccount(page, JASMINE)
  await page.route(
    REMOVALS,
    async (route) => {
      await route.fetch()
      await route.abort()
    },
    { times: 1 },
  )
  await button(page, "إزالة الحساب").tap()
  await tapPin(page)
  await expect(page.getByRole("alert")).toContainText(
    "تأكد من اتصالك بالإنترنت",
  )

  await tapPin(page)

  await expect(title(page)).toHaveText("أُزيل الحساب")
})

test("when another phone was faster, the person starts again from what is true now", async ({
  page,
}) => {
  await page.goto("/")
  await linkOnScreen(page)
  await linkOnScreen(page, CLOUD)
  await openAccount(page, CLOUD)
  await button(page, "إزالة الحساب").tap()
  // Meanwhile it became the account in which money arrives. This phone doesn't know that yet.
  const { value: account } = await page.evaluate(async () => {
    const accounts = (await (
      await fetch("/api/v1/linked-accounts")
    ).json()) as { id: string }[]
    return { value: accounts[1]!.id }
  })
  const changed = await page.request.put("/api/v1/receiving-account", {
    data: { account, pin: "481516" },
  })
  expect(changed.status()).toBe(204)
  await tapPin(page)

  await expect(page.getByRole("alert")).toHaveText(
    "تغيّرت حساباتك في هذه الأثناء. ابدأ من جديد.",
  )
  await expect(page.getByText("يصل ما يُرسل إليك إلى هذا الحساب.")).toBeVisible()
  await button(page, "إزالة الحساب").tap()
  await button(page, JASMINE).tap()
  await tapPin(page)
  await expect(title(page)).toHaveText("أُزيل الحساب")
})

test("after removing an account, the list from before is never seen again", async ({
  page,
}) => {
  await page.goto("/")
  await linkOnScreen(page)
  await openAccount(page, JASMINE)
  await button(page, "إزالة الحساب").tap()
  await page.route(ACCOUNTS, (route) => route.abort())
  await tapPin(page)
  await expect(title(page)).toHaveText("أُزيل الحساب")
  await link(page, "العودة إلى ملفي").tap()

  await expect(page.getByText("تعذّر عرض حساباتك في البنك.")).toBeVisible()
  await expect(link(page, JASMINE)).toBeHidden()
  await page.unroute(ACCOUNTS)
  await button(page, "حاول مرة أخرى").tap()
  await expect(link(page, "اربط حسابي")).toBeVisible()
})

test("when only the accounts can't be fetched, Home says so, and asks again only after a tap", async ({
  page,
}) => {
  await page.clock.install()
  await page.goto("/")
  await linkOnScreen(page)
  let asked = 0
  let isBack = false
  let answer = () => {}
  const wait = new Promise<void>((resolve) => (answer = resolve))
  await page.route(ACCOUNTS, async (route) => {
    asked++
    if (!isBack) return refuse(route, 500, "not-one-we-know")
    await wait
    await route.continue()
  })
  await page.reload()

  const problem = page.getByRole("alert")
  await expect(problem).toContainText("حدث خطأ من جهتنا")
  await page.clock.runFor(20_000)
  await expect(problem).toBeVisible()
  expect(asked).toBe(2) // the app has tried once more by itself

  // The error stays in its place while somebody tries again.
  isBack = true
  await problem.getByRole("button").tap()
  await expect(problem.getByRole("button")).toHaveAttribute("aria-busy", "true")
  expect(asked).toBe(3)
  answer()
  await expect(rows(page)).toHaveText([/^بنك الياسمين/])
  await expect(problem).toBeHidden()
})

test("a bank that lets people wait holds up no other balance", async ({
  page,
}) => {
  await page.goto("/")
  await linkOnScreen(page)
  await linkOnScreen(page)
  let answer = () => {}
  const wait = new Promise<void>((resolve) => (answer = resolve))
  const first = await rows(page)
    .first()
    .getByText("حساب ينتهي بـ")
    .textContent()
  let held = ""
  await page.route(`${ACCOUNTS}/*/balance`, async (route) => {
    held ||= route.request().url()
    if (route.request().url() === held) await wait
    await route.continue()
  })
  await page.reload()

  await expect(page.getByText("250,000 ل.س")).toHaveCount(1)
  await expect(rows(page).first()).toContainText(first!)
  answer()
  await expect(page.getByText("250,000 ل.س")).toHaveCount(2)
})

for (const look of LOOKS)
  test(`every step with several accounts is accessible and fits: ${look.language}, ${look.theme}`, async ({
    page,
  }) => {
    test.slow() // there are many
    // A small, cheap phone.
    await page.setViewportSize({ width: 360, height: 640 })
    await page.emulateMedia({ reducedMotion: "reduce" })
    await page.addInitScript((settings) => {
      localStorage.setItem("payzo.preferences", settings)
    }, JSON.stringify(look))
    const idOf = (i: number) => `01938f00-0000-7000-8000-00000000000${i}`
    await page.route(ACCOUNTS, (route) =>
      route.fulfill({
        json: [0, 1, 2].map((i) => ({
          id: idOf(i),
          bank: i === 1 ? "بنك له اسم طويل جداً لا يتسع له السطر" : "Bank",
          ending: "0739",
          showsBalance: false,
          receives: i === 1,
        })),
      }),
    )
    const check = async () => {
      await expectOneSignal(page)
      await expectAccessible(page)
      await expectFits(page)
    }
    const actions = page.getByRole("main").getByRole("button")

    for (const path of ["/", "/me"]) {
      await page.goto(path)
      await expect(rows(page).nth(2)).toBeVisible()
      await expect(page.locator("[data-slot=badge]")).toHaveCount(1)
      await check()
      await expectFocusInSight(page)
    }
    await test.step("on a very narrow phone, each row stays in one piece", async () => {
      await page.setViewportSize({ width: 320, height: 640 })
      const places = await rows(page).evaluateAll((rows) =>
        rows.map((row) => {
          const [icon, arrow] = Array.from(row.querySelectorAll("svg"), (it) =>
            it.getBoundingClientRect(),
          )
          return Math.abs(arrow!.x - icon!.x) > row.clientWidth / 2
        }),
      )
      expect(places.length).toBeGreaterThan(3) // the others are below, such as the PIN
      expect(places).not.toContain(false)

      // Also with large text, the digits tell two accounts at one bank apart.
      const whole = await page.getByText("0739").evaluateAll((endings) => {
        document.documentElement.style.fontSize = "200%"
        const fits = endings.map((it) => it.scrollWidth <= it.clientWidth + 1)
        document.documentElement.style.fontSize = ""
        return fits
      })
      expect(whole).toEqual([true, true, true])
      await page.setViewportSize({ width: 360, height: 640 })
    })
    await test.step("an account in which money doesn't arrive", async () => {
      await page.goto(`/me/account/${idOf(0)}`)
      await expect(actions).toHaveCount(2)
      await check()
      await actions.first().tap()
      await page.getByRole("button", { name: "1", exact: true }).waitFor()
      await check()
      await page.route("**/api/v1/receiving-account", (route) =>
        route.fulfill({ status: 204 }),
      )
      await tapPin(page)
      await page.getByRole("main").getByRole("link").waitFor()
      await expect(actions).toHaveCount(0)
      await check()
    })
    await test.step("the account in which money arrives", async () => {
      await page.goto(`/me/account/${idOf(1)}`)
      await expect(actions).toHaveCount(1)
      await check()
      await actions.tap()
      await expect(rows(page)).toHaveCount(2)
      await check()
      await expectFocusInSight(page)
      await rows(page).first().getByRole("button").tap()
      await page.getByRole("button", { name: "1", exact: true }).waitFor()
      await check()
      await page.route(REMOVALS, (route) =>
        refuse(route, 409, "choose-receiving-account"),
      )
      await tapPin(page)
      await page.getByRole("alert").waitFor()
      await expect(actions).toHaveCount(1)
      await check()
    })
    await test.step("no list of accounts", async () => {
      await page.unroute(ACCOUNTS)
      await page.route(ACCOUNTS, (route) => route.abort())
      await page.goto("/me")
      await actions.first().waitFor()
      await check()
      await page.goto(`/me/account/${idOf(1)}`)
      await page.getByRole("alert").waitFor()
      await check()
    })
  })
