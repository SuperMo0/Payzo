import { expect, type Page } from "@playwright/test"
import type { PaymentDetails } from "../../apps/payzo/src/shared/api/generated/model"
import {
  expectAccessible,
  expectFits,
  expectFocusInSight,
  expectOneSignal,
  LOOKS,
} from "../accessibility.ts"
import { refuse, signUp, tapPin } from "../customer.ts"
import {
  balanceOf,
  button,
  choosePerson,
  CLOUD,
  endsWith,
  JASMINE,
  paymentsOf,
  payQuietly,
  pinIsWanted,
  prepare,
  somebodyElse,
  tapKeys,
  tellBankOf,
  test,
  title,
  upToPin,
  withBank,
} from "../paying.ts"
import {
  dayOf,
  drawnOn,
  idOf,
  intentOf,
  LONG_NAME,
  noteDrawn,
  payment,
  rightAfter,
  STATES,
  withPayments,
} from "../payments.ts"
import { closeNextQuestion } from "../passkeys.ts"
import { sendBack } from "../test-bank.ts"

// How payments look and what their pages say. paying.spec.ts has the way there.

const sheet = (page: Page) => page.getByRole("dialog")
const receiptOf = (page: Page) => sheet(page).getByRole("img")

const choose = (page: Page, look: object) =>
  page.addInitScript((settings) => {
    localStorage.setItem("payzo.preferences", settings)
  }, JSON.stringify(look))

/** Gives a page's own functions something to share with, and notes what they share. */
const withShare = (page: Page) =>
  page.addInitScript(() => {
    const shared: File[] = []
    Object.assign(window, { shared })
    for (const [name, value] of Object.entries({
      canShare: () => true,
      share: ({ files = [] }: ShareData) => {
        shared.push(...files)
        return Promise.resolve()
      },
    }))
      Object.defineProperty(navigator, name, { value, configurable: true })
  })

test.describe("on a small, cheap phone", () => {
  test.use({
    viewport: { width: 360, height: 640 },
    contextOptions: { reducedMotion: "reduce" },
  })

  // Together, these two have every word in both languages, and every colour in both themes. All four would take five minutes.
  for (const look of [LOOKS[0], LOOKS[3]]) {
    const name = `${look.language}, ${look.theme}`

    test(`every way in which a payment can stand is accessible and fits: ${name}`, async ({
      page,
    }) => {
      test.slow() // there are many
      await withBank(page)
      await choose(page, look)
      const person = LONG_NAME
      const states = Object.entries(STATES)
      await withPayments(
        page,
        ...states.map(([, change]) => ({ person, ...change })),
      )
      for (const [place, [state]] of states.entries())
        await test.step(state, async () => {
          await page.goto(`/activity/${idOf(place)}`)
          await expect(title(page)).toBeVisible()
          await expect(page.getByRole("main")).toContainText(person)
          await expectOneSignal(page)
          await expectAccessible(page)
          await expectFits(page)
        })
      for (const path of ["/activity", "/"])
        await test.step(path, async () => {
          await page.goto(path)
          await expect(page.getByText(person).first()).toBeVisible()
          await expectOneSignal(page)
          await expectAccessible(page)
          await expectFits(page)
        })
      // High enough for all of the sheet: nobody can judge the colours of words that lie below its edge.
      await page.setViewportSize({ width: 360, height: 900 })
      for (const of of ["settled", "partly back"])
        await test.step(`the receipt of one that is ${of}`, async () => {
          const place = states.findIndex(([state]) => state === of)
          await page.goto(`/activity/${idOf(place)}`)
          await page.getByRole("button").last().tap()
          await expect(receiptOf(page)).toBeVisible()
          await expect(sheet(page).getByRole("button").last()).toBeEnabled()
          await expectAccessible(page)
          await expectFits(page)
        })
    })

    /** Looks at one step as everybody has to be able to use it. */
    const lookAt = async (page: Page, step: string, isOver = false) =>
      test.step(step, async () => {
        if (!isOver) await expect(title(page)).toBeAttached()
        await expectOneSignal(page)
        await expectAccessible(page)
        await expectFits(page)
        if (!isOver) await expectFocusInSight(page)
      })

    test(`the page that asks the phone is accessible and fits: ${name}`, async ({
      page,
    }) => {
      await signUp(page)
      await choose(page, look)
      await page.route("**/api/v1/session", async (route) => {
        const response = await route.fetch()
        const session = (await response.json()) as object
        await route.fulfill({ json: { ...session, hasPasskey: true } })
      })
      await page.route("**/payments/options", (route) =>
        route.fulfill({
          json: { options: { challenge: "AAAA", rpId: "localhost" } },
        }),
      )
      const intent = intentOf({ recipient: LONG_NAME, note: "حصتي من العشاء" })
      await page.route("**/payment-intents/*", (route) =>
        route.fulfill({ json: intent }),
      )
      await page.goto(`/pay/approve/${idOf(0)}`)
      const askPhone = page.getByRole("main").getByRole("button").first()
      await expect(askPhone).toHaveText(/بصمة|Face ID/)
      await lookAt(page, "the button that asks the phone")

      await closeNextQuestion(page, "get")
      await askPhone.tap()
      await expect(page.getByRole("alert")).toBeVisible()
      await lookAt(page, "somebody closed the phone's question")

      await withPayments(page, { state: "sending", person: LONG_NAME })
      intent.paymentId = idOf(0)
      await page.reload()
      await expect(page.locator("[data-slot=waiting]")).toBeVisible()
      await lookAt(page, "the bank is asked", true) // nothing is left to tap
    })

    test(`every step of a payment is accessible and fits: ${name}`, async ({
      page,
      other,
    }) => {
      test.slow()
      await withBank(page, [JASMINE, CLOUD])
      await payQuietly(page, other.number, 100_000)
      const again = await prepare(page, other.number, 100_000)
      await choose(page, look)
      const check = (step: string, isOver?: boolean) =>
        lookAt(page, step, isOver)
      const next = () => page.getByRole("main").getByRole("button").last().tap()
      const digits = async (keys: string) => {
        for (const key of keys)
          await page.getByRole("button", { name: key, exact: true }).tap()
      }

      await page.goto("/pay")
      await expect(
        page.getByRole("listitem").getByText(other.name),
      ).toBeVisible()
      await check("whom")
      await page.getByRole("main").getByRole("link").first().tap()
      const field = page.getByRole("textbox")
      await expect(field).toBeAttached()
      await check("the phone number, empty")
      await field.fill("+9639441234567")
      await expect(field).toHaveAttribute("aria-invalid", "true")
      await check("a digit too many")
      for (const [step, status, problem, wait] of [
        ["nobody", 404, "not-on-payzo", undefined],
        ["my own number", 409, "own-number", undefined],
        ["too many people", 429, "too-many-people", 18_000],
        ["no answer", 500, "x", undefined],
      ] as const) {
        await page.route("**/recipients/search", (route) =>
          refuse(route, status, problem, wait),
        )
        await field.fill("0944123456")
        await expect(page.locator("main p.text-xl")).toBeVisible()
        await check(step)
        await page.unroute("**/recipients/search")
        await page.reload()
      }
      await page.route("**/recipients/search", (route) =>
        route.fulfill({ json: { name: LONG_NAME } }),
      )
      await field.fill("0944123456")
      await expect(page.getByText(LONG_NAME)).toBeVisible()
      await check("somebody with a long name")
      await next()
      await expect(page.getByRole("main").locator("output")).toBeVisible()
      await check("no amount yet")
      await digits("9999999")
      await expect(page.getByRole("alert")).toBeVisible()
      await check("more than there is")
      await page.getByRole("main").getByRole("link").last().tap()
      await expect(field).toBeFocused()
      await field.fill("و".repeat(80))
      await check("a long note")
      await next()
      await expect(page.getByRole("alert")).toBeVisible()
      await check("an amount with a note")
      await page.getByRole("button", { name: /الياسمين|Jasmine/ }).tap()
      await expect(sheet(page)).toBeVisible()
      await check("which account", true)

      await page.goto(`/pay/approve/${again}`)
      await expect(sheet(page)).toBeVisible()
      await check("the same amount again", true)
      await sheet(page).getByRole("button").last().tap()
      await expect(sheet(page)).toBeHidden()
      await check("the PIN")
      await digits("135790")
      await expect(page.getByRole("alert")).toBeVisible()
      await check("a wrong PIN")

      await page.route("**/api/v1/payments", (route) => route.abort())
      await page.route("**/payment-intents/*", (route) => route.abort())
      await digits("481516")
      await expect(page.locator("[data-rail]")).toBeVisible()
      await check("no answer to an approval")
      await page.unrouteAll()
      await expect(page.getByRole("alert")).toBeVisible({ timeout: 20_000 })
      await digits("481516")
      await expect(page.locator("[data-seated=sent]")).toBeVisible()
      await check("it has arrived")

      await page.route("**/api/v1/me", async (route) => {
        const response = await route.fetch()
        const me = (await response.json()) as object
        await route.fulfill({ json: { ...me, paymentLock: "newPin" } })
      })
      await page.goto("/pay")
      await expect(page.getByRole("listitem")).toHaveCount(5) // only the tabs
      await check("payments are locked")
      await page.goto("/pay/approve/01938f00-0000-7000-8000-000000000001")
      await expect(title(page)).toBeVisible()
      await check("a payment that isn't there")
    })
  }

  test("everything about a payment follows the digits that somebody chose", async ({
    page,
  }) => {
    await withBank(page)
    await choose(page, { language: "ar", digits: "arabic" })
    await withPayments(page, { amount: 1_234_550, at: "2025-02-03T21:30:00Z" })

    await page.goto("/activity")
    // Half past midnight in Damascus, on the next day.
    await expect(
      page.getByRole("heading", { name: "٤ شباط ٢٠٢٥" }),
    ).toBeVisible()
    const row = page.getByRole("main").getByRole("link")
    await expect(row).toContainText("٠٠:٣٠")
    await expect(row).toContainText("١٢٬٣٤٥٫٥٠")
    await row.tap()
    await expect(page.getByRole("main")).toContainText("٤ شباط ٢٠٢٥ ٠٠:٣٠")
    // The number is for the bank, and stays as it is.
    await expect(page.locator("[data-slot=payment-number]")).toHaveText(
      "0193 8F00 0000 7000 8000 0000 0000 0001",
    )
  })
})

for (const [state, says, without] of [
  ["sending", "نرسلها الآن", "المال عند"],
  ["checking", "لا نعرف بعد إن خرج المال من حسابك.", "خرج المال من بنكك"],
  ["settled", "لم يؤكد أحد وصولها بعد.", "المال عند"],
  [
    "settled for too long",
    "خرج المال من بنكك، ولم يؤكد أحد وصوله.",
    "المال عند",
  ],
  ["returned", "المبلغ كله في حسابك من جديد.", "المال عند"],
  [
    "not sent by Payzo",
    "لم يرسل بايزو هذه الدفعة، ولم يخرج أي مال من حسابك.",
    "حاول مرة أخرى",
  ],
  ["on its way here", "تصلك حين يؤكد بنكك أنها عنده.", "المال في حسابك"],
  ["maybe on its way here", "لا نعرف بعد إن كانت ستصلك", "المال في حسابك"],
  // It can have been there for a moment before it went back. So nothing says that it never was.
  ["didn't come", "المال عند لمى حداد من جديد.", "لم تصلك"],
  // It had arrived, and that isn't the whole truth any more. money-back.spec.ts has every word.
  ["all back", "المبلغ كله في حسابك من جديد.", "المال عند"],
  ["partly gone again", "وهذا جزء منها.", "المال في حسابك"],
  ["all gone again", "وعاد المبلغ كله.", "المال في حسابك"],
] as const)
  test(`a payment that is ${state} never reads as one that has arrived`, async ({
    page,
  }) => {
    await withBank(page)
    await noteDrawn(page)
    await withPayments(page, STATES[state]!)
    await page.goto(`/activity/${idOf(0)}`)

    await expect(page.getByRole("main")).toContainText(says)
    await expect(page.getByRole("main")).not.toContainText(without)
    await expect(title(page)).not.toHaveText(/^وصلت/)
    await expect(page.locator("[data-seated]")).toHaveCount(0)
    // Only what surely left the bank has a receipt, and that one doesn't say more either.
    const receipt = button(page, "مشاركة الإيصال")
    if (state.startsWith("settled")) {
      await receipt.tap()
      const line = "لم يؤكد أحد وصولها بعد."
      await expect(receiptOf(page)).toHaveAccessibleName(
        new RegExp(`خرجت من بنك المرسل\\. ${line}`),
      )
      await expect(receiptOf(page)).not.toHaveAccessibleName(/وصلت/)
      // Whoever gets the picture reads it too, and not only whoever hears it here.
      await expect
        .poll(async () => (await drawnOn(page)).map(({ text }) => text))
        .toContain(line)
    } else await expect(receipt).toHaveCount(0)
  })

test("money that nobody confirms is never called sent, and when it comes back, the open page changes and a screen reader hears it", async ({
  page,
  browser,
}) => {
  const me = await withBank(page)
  const friend = await somebodyElse(browser)
  for (const one of [me, friend]) tellBankOf(one, { saysArrived: false })
  await upToPin(page, friend, "1000")
  await tapPin(page)

  await endsWith(page, "خرجت من بنكك")
  await expect(page.getByRole("main")).toContainText("لم يؤكد أحد وصولها بعد.")
  expect(await balanceOf(page)).toBe(24_900_000)
  await page.getByRole("link", { name: "تم", exact: true }).tap()
  await page.getByRole("link", { name: friend.name }).tap()
  await expect(title(page)).toHaveText("خرجت من بنكك")
  const heard = page.getByRole("status").filter({ hasText: "عادت إليك" })
  await expect(heard).toHaveCount(0)

  const [payment] = await paymentsOf(page)
  sendBack(payment!.id, 1000)

  // Payzo asks every two seconds in the first minute, and then once a minute.
  await expect(title(page)).toHaveText("عادت إليك", { timeout: 70_000 })
  await expect(heard).toHaveCount(1)
  await expect(page.getByText("المبلغ كله في حسابك من جديد.")).toBeVisible()
  expect(await balanceOf(page)).toBe(25_000_000)
  await friend.page.goto("/activity")
  await expect(friend.page.getByRole("main")).toContainText("عادت إلى المرسل")
  await friend.page.close()
})

test("Activity has the days as people in Damascus count them, and older ones when somebody asks", async ({
  page,
}) => {
  await withBank(page)
  await page.clock.setFixedTime("2026-12-20T09:00:00Z")
  const first = [
    { at: "2026-12-20T08:41:00Z", person: "هدى" },
    { at: "2026-12-19T21:10:00Z", person: "سامر" }, // ten past midnight there
    { at: "2026-12-19T20:50:00Z", person: "ريم" },
    { at: "2026-12-17T10:00:00Z", person: "كنان" },
  ].map((change, place) => payment(place, change))
  const older = [payment(7, { at: "2025-12-31T10:00:00Z", person: "لمى" })]
  const asked: (string | null)[] = []
  let isBroken = true
  await page.route(/\/api\/v1\/payments(\?.*)?$/, (route) => {
    const before = new URL(route.request().url()).searchParams.get("before")
    asked.push(before)
    if (!before)
      return route.fulfill({ json: { payments: first, older: idOf(3) } })
    if (isBroken) return refuse(route, 500, "x")
    return route.fulfill({ json: { payments: older, older: null } })
  })
  await page.goto("/activity")

  const days = page.getByRole("main").getByRole("heading", { level: 2 })
  await expect(days).toHaveText(["اليوم", "أمس", "الخميس، 17 كانون الأول"])
  await expect(dayOf(page, "اليوم")).toContainText("سامر")
  await expect(dayOf(page, "أمس")).toContainText("23:50")

  await button(page, "أظهر الأقدم").tap()
  await expect(page.getByRole("alert")).toHaveText("تعذّر عرض حركاتك.")
  await expect(days).toHaveCount(3) // what was there stays
  isBroken = false
  await button(page, "أظهر الأقدم").tap()
  await expect(days).toHaveCount(4)
  await expect(days.last()).toHaveText("31 كانون الأول 2025")
  await expect(button(page, "أظهر الأقدم")).toBeHidden()
  await expect(page.getByRole("alert")).toBeHidden()
  expect(asked.at(-1)).toBe(idOf(3))
})

test("lists give a sign only to money that has moved, and say what isn't finished", async ({
  page,
}) => {
  await withBank(page)
  await withPayments(
    page,
    STATES.checking!,
    STATES["not enough money"]!,
    STATES.returned!,
    STATES.settled!,
    { note: "حصتي من العشاء" },
    { direction: "in" },
  )
  await page.goto("/activity")

  const rows = page.getByRole("main").getByRole("listitem")
  await expect(rows).toHaveCount(6)
  const amount = (row: number) =>
    rows.nth(row).locator("[data-slot=amount]").textContent()
  for (const row of [0, 1, 2]) expect(await amount(row)).not.toMatch(/[+−-]/)
  for (const row of [3, 4]) expect(await amount(row)).toMatch(/[−-]/)
  expect(await amount(5)).toMatch(/\+/)
  await expect(rows.nth(0)).toContainText("نسأل البنك")
  await expect(rows.nth(1)).toContainText("لم تُرسل")
  await expect(rows.nth(2)).toContainText("عادت إليك")
  await expect(rows.nth(3)).toContainText("خرجت من بنكك")
  await expect(rows.nth(4)).toContainText("حصتي من العشاء")
  await expect(rows.nth(4)).not.toContainText("وصلت")
})

test("a page opened from a list leads back there, and a payment that isn't there says so", async ({
  page,
}) => {
  await withBank(page)
  await withPayments(page, {})
  for (const from of ["/", "/activity"]) {
    await page.goto(from)
    await page.getByRole("link", { name: "لمى حداد" }).tap()
    await expect(title(page)).toHaveText("وصلت")
    await expect(page.getByRole("navigation")).toBeHidden()
    await page.locator("header").getByRole("link").tap()
    await expect(page).toHaveURL(from)
    await expect(page.getByRole("navigation")).toBeVisible()
  }

  await page.goto("/activity/01938f00-0000-7000-8000-0000000000ff")
  await expect(title(page)).toHaveText("لا نجد هذه الدفعة")
})

test("the receipt is a picture with what happened, and without the note or a bank", async ({
  page,
}) => {
  await withBank(page)
  await withShare(page)
  await withPayments(page, { note: "سرّ بيننا", at: "2026-12-20T07:31:00Z" })
  await page.goto(`/activity/${idOf(0)}`)
  await button(page, "مشاركة الإيصال").tap()

  await expect(receiptOf(page)).toHaveAccessibleName(
    /^أموال تجريبية\. وصلت\. 1,500 ل\.س\. إلى: لمى حداد\. من: رامي الخطيب\. متى: 20 كانون الأول 2026، 10:31\. رقم العملية: 0193 8F00 0000 7000 8000 0000 0000 0001$/,
  )
  await expect(sheet(page)).not.toContainText("سرّ بيننا")
  await expect(sheet(page)).toContainText(
    "لا تظهر فيه ملاحظتك ولا أي حساب في بنك.",
  )
  await button(page, "مشاركة").tap()

  const shared = await page.evaluate(async () => {
    const { shared } = window as unknown as { shared: File[] }
    const [file] = shared
    const picture = await createImageBitmap(file!)
    const { width, height } = picture
    const canvas = new OffscreenCanvas(width, height).getContext("2d")!
    canvas.drawImage(picture, 0, 0)
    const { data } = canvas.getImageData(0, 0, width, height)
    const colours = new Set<string>()
    for (let i = 0; i < data.length; i += 4)
      colours.add([data[i], data[i + 1], data[i + 2]].join())
    const { name, type } = file!
    return {
      ...{ files: shared.length, name, type, width, height },
      hasInk: colours.has("20,27,77"),
      hasOrange: colours.has("242,106,33"),
      hasPaper: colours.has("255,255,255"),
    }
  })
  expect(shared).toMatchObject({
    ...{ files: 1, name: "payzo.png", type: "image/png", width: 1080 },
    ...{ hasInk: true, hasOrange: true, hasPaper: true },
  })
  expect(shared.height).toBeGreaterThan(900)
})

test("a browser that can't share saves the receipt", async ({ page }) => {
  await withBank(page)
  await page.addInitScript(() => {
    Object.defineProperty(navigator, "canShare", { value: undefined })
  })
  await withPayments(page, {})
  await page.goto(`/activity/${idOf(0)}`)
  await button(page, "مشاركة الإيصال").tap()

  const saved = page.waitForEvent("download")
  await button(page, "حفظ الصورة").tap()

  expect((await saved).suggestedFilename()).toBe("payzo.png")
})

test("a name without a space, however long, stays on the receipt with all its letters", async ({
  page,
}) => {
  const name = "عبدالرحمنمحمدنورالدينالحسينيالهاشميالدمشقي".repeat(2)
  await signUp(page)
  await noteDrawn(page)
  await withPayments(page, { person: name })
  await page.goto(`/activity/${idOf(0)}`)
  await button(page, "مشاركة الإيصال").tap()
  await expect(receiptOf(page)).toBeVisible()

  await expect.poll(() => drawnOn(page)).not.toHaveLength(0)
  const drawn = await drawnOn(page)
  expect(drawn.filter(({ fits }) => !fits)).toEqual([])
  expect(drawn.map(({ text }) => text).join("")).toContain(name)
})

for (const state of ["settled for too long", "stopped"])
  test(`right after sending, a payment that is ${state} has a way out`, async ({
    page,
  }) => {
    await rightAfter(page, STATES[state]!)
    await expect(button(page, "انسخ رقم العملية")).toBeVisible()
    await page.getByRole("link", { name: "تم", exact: true }).tap()
    await expect(page).toHaveURL("/")
  })

test("when the page of an approval breaks, it says that nobody knows, and never to try again", async ({
  page,
}) => {
  await signUp(page)
  // No payment is below zero, so whoever has to write this one gives up.
  const same = {
    ...{ payment: payment(1, { amount: -1 }), mayPayAgain: true },
    wasPaidSince: false,
  }
  await page.route("**/payment-intents/*", (route) =>
    route.fulfill({ json: intentOf({ samePayment: same }) }),
  )
  await page.goto(`/pay/approve/${idOf(0)}`)

  await expect(title(page)).toHaveText("لا نعرف إن أُرسلت الدفعة")
  await expect(page.getByRole("main")).toContainText("لا تدفع مرة أخرى")
  await expect(page.getByRole("main")).not.toContainText("حاول مرة أخرى")
  await page.getByRole("link", { name: "الحركات" }).tap()
  await expect(page).toHaveURL("/activity")
})

test("after 'yes', the page with the PIN doesn't say any more that somebody should wait for the first payment", async ({
  page,
}) => {
  await signUp(page)
  await page.clock.install()
  // The first one left the bank, the person was asked about it, and then the bank wasn't sure any more.
  const answer = (state: PaymentDetails["state"], mayPayAgain: boolean) =>
    intentOf({
      samePayment: {
        ...{ payment: payment(1, { state }), mayPayAgain, wasPaidSince: false },
      },
    })
  let intent = intentOf()
  await page.route("**/payment-intents/*", (route) =>
    route.fulfill({ json: intent }),
  )
  await page.route("**/api/v1/payments", (route) =>
    refuse(route, 409, "same-payment-underway"),
  )
  await page.goto(`/pay/approve/${idOf(0)}`)
  await pinIsWanted(page)
  intent = answer("checking", false)
  await tapPin(page)
  await expect(sheet(page)).toHaveAccessibleName("انتظر الدفعة الأولى")

  intent = answer("completed", true)
  await page.clock.fastForward(10_000)
  await button(page, "نعم، ادفع مرة أخرى").tap()

  await pinIsWanted(page)
  await expect(page.getByRole("alert")).toHaveCount(0)
  await expect(page.getByRole("main")).not.toContainText("انتظر الدفعة الأولى")

  // "Yes" was about that one. Then the same is on its way from another window, and the server would refuse this one.
  intent = answer("sending", false)
  await page.clock.fastForward(10_000)
  await expect(sheet(page)).toHaveAccessibleName("انتظر الدفعة الأولى")
  await expect(
    page.getByRole("group", { name: "اكتب رقمك السري" }),
  ).toHaveCount(0)
})

test("while the same payment from another window is on its way, the page says to wait, and only then that this one is over", async ({
  page,
}) => {
  await signUp(page)
  await page.clock.install()
  const answer = (state: PaymentDetails["state"], mayPayAgain: boolean) =>
    intentOf({
      samePayment: {
        ...{ payment: payment(1, { state }), mayPayAgain, wasPaidSince: true },
      },
    })
  let intent = answer("checking", false)
  await page.route("**/payment-intents/*", (route) =>
    route.fulfill({ json: intent }),
  )
  await page.goto(`/pay/approve/${idOf(0)}`)
  await expect(sheet(page)).toHaveAccessibleName("انتظر الدفعة الأولى")

  intent = answer("completed", true)
  await page.clock.fastForward(10_000)

  await expect(sheet(page)).toBeHidden()
  await expect(title(page)).toHaveText("لم تعد هذه الدفعة هنا")
  await expect(page.getByRole("link", { name: "لمن ترسل؟" })).toBeVisible()
})

test("a time that makes no sense is left out, and everything else is there", async ({
  page,
}) => {
  const bad = { at: "soon", leftAt: "2026-13-41", usuallyBy: "never" }
  await withBank(page)
  await withPayments(page, { ...bad, state: "settled" }, { at: "soon" })
  await page.goto("/")
  await expect(page.getByRole("link", { name: "لمى حداد" })).toHaveCount(2)
  await page.goto("/activity")
  await expect(page.getByRole("link", { name: "لمى حداد" })).toHaveCount(2)
  await page.goto(`/activity/${idOf(0)}`)
  await expect(title(page)).toHaveText("خرجت من بنكك")
  await expect(page.getByRole("main")).toContainText("البنك الآخر يضيفها الآن.")
  await expect(page.getByRole("main")).not.toContainText(/Invalid|NaN|متى/)
  await button(page, "مشاركة الإيصال").tap()
  await expect(receiptOf(page)).toHaveAccessibleName(/رقم العملية/)
  await expect(receiptOf(page)).not.toHaveAccessibleName(/Invalid|NaN|متى/)
})

test.describe("while a part of the app doesn't come", () => {
  test.use({ serviceWorkers: "block" }) // it would answer in place of `page.route`

  test("the page of an approval says that nobody knows, as when it breaks", async ({
    page,
  }) => {
    await signUp(page)
    await page.route(/\/assets\/pay_\.approve[\w.-]*\.js/, (route) =>
      route.abort(),
    )
    await page.goto(`/pay/approve/${idOf(0)}`)

    await expect(title(page)).toHaveText("لا نعرف إن أُرسلت الدفعة")
    await expect(page.getByRole("main")).toContainText("لا تدفع مرة أخرى")
    await expect(page.getByRole("main")).not.toContainText("حاول مرة أخرى")
    await page.getByRole("link", { name: "الحركات" }).tap()
    await expect(page).toHaveURL("/activity")
  })

  test("the page of a payment stays, and one more tap gets its receipt", async ({
    page,
  }) => {
    const files = /\/assets\/(receipt-sheet|sheet)-[\w-]{8}\.js/
    await signUp(page)
    await page.route(files, (route) => route.abort())
    await withPayments(page, {})
    await page.goto(`/activity/${idOf(0)}`)

    await button(page, "مشاركة الإيصال").tap()
    await expect(page.getByRole("alert")).toContainText("حاول مرة أخرى")
    await expect(title(page)).toHaveText("وصلت")

    await page.unroute(files)
    await button(page, "مشاركة الإيصال").tap()
    await expect(receiptOf(page)).toBeVisible()
    await expect(page.getByRole("alert")).toHaveCount(0)
  })
})

/** Lets time go by in the app, second by second. The answers have to arrive before it goes on. */
async function letPass(page: Page, seconds: number) {
  for (let second = 0; second < seconds; second++) {
    await page.clock.runFor(1_000)
    await page.evaluate(() => new Promise(requestAnimationFrame))
  }
}

test("while our server is down, the app asks how a payment stands less and less often", async ({
  page,
}) => {
  await signUp(page)
  await page.clock.install()
  await withPayments(page, STATES.checking!)
  await page.goto(`/activity/${idOf(0)}`)
  await expect(title(page)).toHaveText("ما زلنا نسأل البنك")
  let asked = 0
  await page.route(`**/api/v1/payments/${idOf(0)}`, (route) => {
    asked++
    return refuse(route, 500, "x")
  })

  await letPass(page, 100)

  // Every second for 20 seconds, and every five after that: 36. With a second try each time it would be nearly twice as many.
  expect(asked).toBeGreaterThan(25)
  expect(asked).toBeLessThan(45)
  await expect(title(page)).toHaveText("ما زلنا نسأل البنك") // what was known stays
})

test("while our server is down, it isn't asked every moment what became of an approval either", async ({
  page,
}) => {
  await signUp(page)
  await page.clock.install()
  let asked = 0
  let isDown = false
  await page.route("**/api/v1/payment-intents/*", (route) => {
    if (!isDown) return route.fulfill({ json: intentOf() })
    asked++
    return refuse(route, 500, "x")
  })
  await page.route("**/api/v1/payments", (route) => refuse(route, 500, "x"))
  await page.goto(`/pay/approve/${idOf(0)}`)
  await pinIsWanted(page)
  isDown = true
  await tapPin(page)
  await expect(title(page)).toHaveText("لم يصلنا جواب بعد")

  await letPass(page, 60)

  // Five times within ten seconds, and every ten seconds after that.
  expect(asked).toBeGreaterThan(6)
  expect(asked).toBeLessThan(15)
  await expect(title(page)).toHaveText("لم يصلنا جواب بعد")
})

test("without a name for the payer there is no receipt", async ({ page }) => {
  await withBank(page)
  await withPayments(page, { payer: null })
  await page.goto(`/activity/${idOf(0)}`)

  await expect(title(page)).toHaveText("وصلت")
  await expect(button(page, "مشاركة الإيصال")).toHaveCount(0)
})

test("money that takes too long comes with its number for the bank, one tap away", async ({
  page,
}) => {
  await withBank(page)
  await page.context().grantPermissions(["clipboard-read", "clipboard-write"])
  await withPayments(page, STATES["settled for too long"]!)
  await page.goto(`/activity/${idOf(0)}`)

  await button(page, "انسخ رقم العملية").tap()

  await expect(
    page.getByRole("status").filter({ hasText: "نُسخ رقم العملية." }),
  ).toBeVisible()
  expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(
    "01938F00000070008000000000000001",
  )
})

/** What moves because of `move` in shared/movement.ts, and not because of the styles. */
const movements = (page: Page) =>
  page.evaluate(
    () =>
      document
        .getAnimations()
        .filter(
          (it) =>
            it.constructor === Animation &&
            it.effect!.getTiming().iterations === 1 &&
            it.playState === "running",
        ).length,
  )

test("the money's way to somebody can be ended by a tap or a key, and everything is there from the start", async ({
  page,
  other,
}) => {
  await withBank(page)
  for (const [amount, end] of [
    ["100", () => page.touchscreen.tap(8, 8)],
    ["200", () => page.keyboard.press("Shift")],
  ] as const) {
    await page.goto("/")
    await upToPin(page, other, amount)
    await tapPin(page)
    await page.locator("[data-seated=sent]").waitFor()
    // Already now, for whoever doesn't wait.
    await endsWith(page, "وصلت!")
    await expect(
      page.getByRole("link", { name: "تم", exact: true }),
    ).toBeAttached()
    await expect.poll(() => movements(page)).toBeGreaterThan(3)
    await end()
    // At once, and not when they would have ended by themselves.
    expect(await movements(page)).toBe(0)
    await expect(page.locator("[data-flying]")).toHaveCount(0)
  }
})

test("whoever wants no motion gets the pages without any", async ({
  page,
  other,
}) => {
  await withBank(page)
  await page.emulateMedia({ reducedMotion: "reduce" })
  await page.goto("/")
  await choosePerson(page, other)
  expect(await movements(page)).toBe(0)
  await tapKeys(page, "100")
  await button(page, "متابعة").tap()
  await pinIsWanted(page)
  await tapPin(page, "135790")
  await expect(page.getByRole("alert")).toBeVisible()
  await expect(page.locator("[data-flying]")).toHaveCount(0)
  await tapPin(page)
  await page.locator("[data-seated=sent]").waitFor()
  expect(await movements(page)).toBe(0)
})
