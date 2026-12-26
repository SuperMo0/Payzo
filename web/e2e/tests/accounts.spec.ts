import { expect, type Page } from "@playwright/test"
import {
  expectAccessible,
  expectFits,
  expectFocusInSight,
  expectOneSignal,
  LOOKS,
} from "../accessibility.ts"
import { linkOnScreen, PIN, refuse, tapPin, test } from "../customer.ts"
import { addFaceId } from "../passkeys.ts"

const JASMINE = "بنك الياسمين التجريبي"
const CLOUD = "بنك الغيمة التجريبي"
const RECEIVES = "لاستلام المال"

const ACCOUNTS = "**/api/v1/linked-accounts"
const REMOVALS = "**/api/v1/account-removals"
const RECEIVING = "**/api/v1/receiving-account"
const NOWHERE = "لا يستطيع أحد إرسال المال إليك الآن"
const CANNOT = "لا يستطيع بايزو إرسال المال إلى هذا البنك الآن"
const FACE = "استخدم بصمة الوجه أو الإصبع"

const title = (page: Page) => page.getByRole("heading", { level: 1 })
const rows = (page: Page) => page.getByRole("main").getByRole("listitem")
const link = (page: Page, name: string) => page.getByRole("link", { name })
const button = (page: Page, name: string) => page.getByRole("button", { name })
const PIN_WANTED = "اكتب رقمك السري"

type Account = {
  id: string
  bank: string
  ending: string
  name: string
  receives: boolean
  canReceive: boolean
  isChosen: boolean
}

/** What the server says, the oldest first. */
async function accountsOf(page: Page) {
  const answer = await page.request.get("/api/v1/linked-accounts")
  return (await answer.json()) as Account[]
}

/** Answers in the server's place. */
const showAccounts = (page: Page, accounts: () => Partial<Account>[]) =>
  page.route(ACCOUNTS, (route) =>
    route.fulfill({
      json: accounts().map((account, i) => ({
        id: `01938f00-0000-7000-8000-00000000000${i}`,
        bank: `Bank ${i}`,
        ending: `000${i}`,
        name: "Salma",
        showsBalance: false,
        receives: false,
        canReceive: true,
        isChosen: account.receives ?? false,
        ...account,
      })),
    }),
  )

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
    /^إذا أزلته، فلن يراه بايزو/,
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
  const account = (await accountsOf(page))[1]!.id
  const changed = await page.request.put("/api/v1/receiving-account", {
    data: { account, pin: PIN },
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

for (const proof of ["PIN", "Face ID"])
  test(`when another phone chose a different account to take its place, this one says where money really arrives: ${proof}`, async ({
    page,
  }) => {
    if (proof === "Face ID") await addFaceId(page)
    await page.goto("/")
    for (const bank of [JASMINE, CLOUD, JASMINE]) await linkOnScreen(page, bank)
    const [removed, here, there] = await accountsOf(page)
    if (proof === "Face ID") {
      await page.goto("/me/face-id")
      await button(page, "تفعيل").tap()
      await tapPin(page)
      await link(page, CLOUD).waitFor()
    }
    await page.goto(`/me/account/${removed!.id}`)
    await button(page, "إزالة الحساب").tap()
    await button(page, here!.bank).tap()
    await page.getByRole("button", { name: "1", exact: true }).waitFor()
    const faster = await page.request.post("/api/v1/account-removals", {
      data: { account: removed!.id, receiveAt: there!.id, pin: PIN },
    })
    expect(faster.status()).toBe(204)

    if (proof === "PIN") await tapPin(page)
    else await button(page, FACE).tap()

    await expect(title(page)).toHaveText("أُزيل الحساب")
    await expect(page.getByRole("main")).toContainText(there!.ending)
    await expect(page.getByRole("main")).not.toContainText(here!.ending)
  })

test("Face ID for an account that another phone has removed says that it is gone", async ({
  page,
}) => {
  await addFaceId(page)
  await page.goto("/")
  await linkOnScreen(page)
  await linkOnScreen(page, CLOUD)
  await page.goto("/me/face-id")
  await button(page, "تفعيل").tap()
  await tapPin(page)
  await link(page, CLOUD).tap()
  await button(page, "استلم المال هنا").tap()
  const account = (await accountsOf(page))[1]!.id
  const removed = await page.request.post("/api/v1/account-removals", {
    data: { account, pin: PIN },
  })
  expect(removed.status()).toBe(204)

  await button(page, FACE).tap()

  await expect(title(page)).toHaveText("هذا الحساب غير مربوط")
})

test("whoever can't be paid reads why, and chooses where money arrives", async ({
  page,
}) => {
  // The account where it arrived is one that Payzo can't use any more, so it isn't in the list.
  let receives = false
  await showAccounts(page, () => [{ receives }])
  await page.route(RECEIVING, (route) => {
    receives = true
    return route.fulfill({ status: 204 })
  })
  await page.goto("/")
  await expect(page.getByText(NOWHERE)).toBeVisible()

  await link(page, "اختر الحساب").tap()
  await expect(title(page)).toHaveText("ملفي")
  await expect(page.getByText(NOWHERE)).toBeVisible()
  await link(page, "Bank 0").tap()
  await expect(
    page.getByText("لا يصل ما يُرسل إليك إلى أي حساب الآن."),
  ).toBeVisible()
  await button(page, "استلم المال هنا").tap()
  await tapPin(page)

  await expect(title(page)).toHaveText("تغيّر حساب استلام المال")
  await link(page, "العودة إلى ملفي").tap()
  await expect(link(page, "Bank 0")).toBeVisible()
  await expect(page.getByText(NOWHERE)).toBeHidden()
  await link(page, "الرئيسية").tap()
  await expect(page.getByText("لا توجد حركات بعد")).toBeVisible()
  await expect(page.getByText(NOWHERE)).toBeHidden()
})

test("an account that can't receive money says so, and nobody can choose it", async ({
  page,
}) => {
  // Payzo has stopped payments at this bank, or never began them.
  await showAccounts(page, () => [{ canReceive: false }])
  await page.goto("/")
  await expect(page.getByText(NOWHERE)).toBeVisible()
  await expect(page.getByText("أو اربط حساباً في بنك آخر")).toBeVisible()

  await openAccount(page, "Bank 0")
  await expect(page.getByText(CANNOT)).toBeVisible()
  await expect(button(page, "إزالة الحساب")).toBeVisible()
  await expect(button(page, "استلم المال هنا")).toBeHidden()
  // With no other account to choose, it goes like any last one.
  await button(page, "إزالة الحساب").tap()
  await expect(title(page)).toHaveText(PIN_WANTED)
})

test("whoever removes an account that can't receive money chooses where it arrives", async ({
  page,
}) => {
  await showAccounts(page, () => [
    { isChosen: true, canReceive: false },
    {},
    { canReceive: false },
  ])
  let sent: unknown
  await page.route(REMOVALS, (route) => {
    sent = route.request().postDataJSON()
    return route.fulfill({ status: 204 })
  })
  await openAccount(page, "Bank 0")
  await button(page, "إزالة الحساب").tap()

  await expect(title(page)).toHaveText("أين تستلم المال بعد ذلك؟")
  await expect(page.getByText(NOWHERE)).toBeVisible()
  await expect(rows(page)).toHaveText([/^Bank 1/])
  await button(page, "Bank 1").tap()
  await tapPin(page)

  await expect(title(page)).toHaveText("أُزيل الحساب")
  expect(sent).toMatchObject({
    account: "01938f00-0000-7000-8000-000000000000",
    receiveAt: "01938f00-0000-7000-8000-000000000001",
  })
})

test("whoever removes an account that they didn't choose isn't asked where money arrives", async ({
  page,
}) => {
  // It arrives nowhere now, because the bank of the chosen one was stopped. When that is back, it arrives there again.
  await showAccounts(page, () => [
    { isChosen: true, canReceive: false },
    {},
    {},
  ])
  let sent: unknown
  await page.route(REMOVALS, (route) => {
    sent = route.request().postDataJSON()
    return route.fulfill({ status: 204 })
  })
  await openAccount(page, "Bank 1")
  await button(page, "إزالة الحساب").tap()

  await expect(title(page)).toHaveText(PIN_WANTED)
  await tapPin(page)
  await expect(title(page)).toHaveText("أُزيل الحساب")
  expect(sent).not.toHaveProperty("receiveAt")
})

test("when a bank is stopped while somebody chooses its account, they read what is true now", async ({
  page,
}) => {
  let canReceive = true
  await showAccounts(page, () => [{ receives: true }, { canReceive }])
  await page.route(RECEIVING, (route) => {
    canReceive = false
    return refuse(route, 409, "account-cannot-receive")
  })
  await openAccount(page, "Bank 1")
  await button(page, "استلم المال هنا").tap()
  await tapPin(page)

  await expect(page.getByRole("alert")).toHaveText(
    "تغيّرت حساباتك في هذه الأثناء. ابدأ من جديد.",
  )
  await expect(page.getByText(CANNOT)).toBeVisible()
  // Where it does arrive is still true.
  await expect(
    page.getByText("يصل ما يُرسل إليك إلى Bank 0، حساب ينتهي بـ "),
  ).toBeVisible()
  await expect(button(page, "استلم المال هنا")).toBeHidden()
})

test("each account says which name others see, also before somebody chooses it", async ({
  page,
}) => {
  const names = ["سامر البيت الأول", "سلمى البيت الأول"]
  let chosen = 0
  await showAccounts(page, () =>
    names.map((name, i) => ({ name, receives: i === chosen })),
  )
  let isThere = true
  await page.route("**/api/v1/me", (route) =>
    isThere
      ? route.fulfill({
          json: {
            phone: "+963••••••456",
            name: names[chosen],
            paymentLock: null,
          },
        })
      : route.abort(),
  )
  await page.route(RECEIVING, (route) => {
    chosen = 1
    isThere = false
    return route.fulfill({ status: 204 })
  })
  const seen = page.getByText(/^الاسم الذي يراه من يرسل إليك: /)
  const then = page.getByText(
    /^إذا استلمت المال هنا، فسيرى من يرسل إليك الاسم: /,
  )
  await page.goto("/")
  await expect(page.getByText(names[0]!)).toBeVisible()
  await link(page, "ملفي").tap()
  await expect(link(page, "Bank 0")).toContainText(names[0]!)
  await expect(link(page, "Bank 1")).toContainText(names[1]!)

  await link(page, "Bank 0").tap()
  await expect(seen).toContainText(names[0]!)
  await button(page, "إزالة الحساب").tap()
  await expect(
    page.getByText("وبعدها يرى من يرسل إليك الاسم المكتوب عند الحساب"),
  ).toBeVisible()
  await expect(button(page, "Bank 1")).toContainText(names[1]!)
  await page.goto("/me")
  await link(page, "Bank 1").tap()
  await expect(then).toContainText(names[1]!)
  await button(page, "استلم المال هنا").tap()
  await tapPin(page)
  await link(page, "العودة إلى ملفي").tap()

  // Nobody reads the name from before, also if the new one can't be fetched.
  await link(page, "الرئيسية").tap()
  // Its account is still there, and says whose it is.
  await expect(rows(page).filter({ hasText: "Bank 0" })).toContainText(
    names[0]!,
  )
  await expect(title(page)).toHaveText("أهلاً بك في بايزو")
  await link(page, "ملفي").tap()
  await link(page, "Bank 1").tap()
  await expect(seen).toContainText(names[1]!)
})

test("accounts with the same name have nothing to say about it", async ({
  page,
}) => {
  await showAccounts(page, () => [{ receives: true }, {}])
  await page.goto("/me")
  await link(page, "Bank 1").tap()
  await expect(page.getByText("اسمك في هذا البنك: Salma")).toBeVisible()
  await page.goto("/me")
  await link(page, "Bank 0").tap()
  await button(page, "إزالة الحساب").tap()
  await expect(button(page, "Bank 1")).toBeVisible()
  await expect(page.getByText("وبعدها يرى من يرسل إليك")).toBeHidden()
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
  await expect(page.getByText(`رصيدك في ${JASMINE}`)).toBeVisible()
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
  let held = ""
  await page.route(`${ACCOUNTS}/*/balance`, async (route) => {
    held ||= route.request().url()
    if (route.request().url() === held) await wait
    await route.continue()
  })
  await page.reload()

  await expect(page.getByText("250,000 ل.س")).toHaveCount(1)
  await expect(page.getByText(`رصيدك في ${JASMINE}`)).toBeVisible()
  await expect(rows(page).filter({ hasText: JASMINE })).toHaveCount(1)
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
    let receiving = 1
    let canReceive = true
    await showAccounts(page, () =>
      [0, 1, 2].map((i) => ({
        bank: i === 1 ? "بنك له اسم طويل جداً لا يتسع له السطر" : "Bank",
        ending: "0739",
        name: i === 1 ? "Salma" : "سلمى عبد الرحمن بنت محمد البيت الأول",
        receives: i === receiving,
        canReceive: canReceive || i === 2,
        isChosen: i === (canReceive ? receiving : 0),
      })),
    )
    const check = async () => {
      await expectOneSignal(page)
      await expectAccessible(page)
      await expectFits(page)
    }
    const actions = page.getByRole("main").getByRole("button")

    for (const [path, last] of [
      ["/", 1], // the large one is no row
      ["/me", 2],
    ] as const) {
      await page.goto(path)
      await expect(rows(page).nth(last)).toBeVisible()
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
      await page.route(RECEIVING, (route) => route.fulfill({ status: 204 }))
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
    await test.step("money arrives in none of them", async () => {
      receiving = -1
      for (const [path, last] of [
        ["/", 1],
        ["/me", 2],
      ] as const) {
        await page.goto(path)
        await rows(page).nth(last).waitFor()
        await expect(page.locator("[data-slot=badge]")).toHaveCount(0)
        await check()
      }
      await page.goto(`/me/account/${idOf(0)}`)
      await actions.first().waitFor()
      await check()
    })
    await test.step("an account that can't receive money", async () => {
      canReceive = false
      await page.goto(`/me/account/${idOf(0)}`)
      await expect(actions).toHaveCount(1)
      await check()
      await actions.tap()
      await expect(rows(page)).toHaveCount(1)
      await check()
    })
    await test.step("no list of accounts", async () => {
      await page.unroute(ACCOUNTS)
      await page.route(ACCOUNTS, (route) => route.abort())
      await page.goto("/me")
      // Only after its second try, the app says so and offers another.
      await page.getByRole("main").locator("[role=status] + button").waitFor()
      await check()
      await page.goto(`/me/account/${idOf(1)}`)
      await page.getByRole("alert").waitFor()
      await check()
    })
  })
